// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using PlanBDesktop.Infrastructure.Services;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class ResumableUpdateTests
    {
        private static readonly byte[] Installer = [1, 2, 3, 4, 5, 6, 7, 8];
        private static readonly WindowsUpdate Update = new(new Version(1, 2, 3),
            DateTimeOffset.UtcNow, new Uri("https://example.test/setup.exe"), Installer.Length,
            Convert.ToBase64String(new byte[64]));

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ResumesInterruptedDownloadOrReplacesItWhenRangeIsIgnored(bool rangeSupported)
        {
            using var cache = new TemporaryDirectory();
            string partial = Path.Combine(cache.Path, "test.part");
            await WriteInterruptedDownload(partial);

            using var client = new HttpClient(new Handler(request =>
            {
                Assert.Equal("bytes=4-", request.Headers.Range?.ToString());
                Assert.Equal("\"release\"", request.Headers.IfRange?.ToString());
                return rangeSupported
                    ? Response(HttpStatusCode.PartialContent, Installer[4..], "\"release\"",
                        new ContentRangeHeaderValue(4, 7, 8))
                    : Response(HttpStatusCode.OK, Installer, "\"new-validator\"");
            }));
            await ResumableUpdateDownload.FetchAsync(client, Update, partial, null, CancellationToken.None);
            Assert.Equal(Installer, File.ReadAllBytes(partial));
        }

        [Theory]
        [InlineData(3, "\"release\"")]
        [InlineData(4, "\"changed\"")]
        public async Task RejectsMismatchedRangeWithoutChangingSavedBytes(int start, string tag)
        {
            using var cache = new TemporaryDirectory();
            string partial = Path.Combine(cache.Path, "test.part");
            await WriteInterruptedDownload(partial);

            using var client = new HttpClient(new Handler(_ => Response(HttpStatusCode.PartialContent,
                Installer[start..], tag, new ContentRangeHeaderValue(start, 7, 8))));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                ResumableUpdateDownload.FetchAsync(client, Update, partial, null, CancellationToken.None));
            Assert.Equal(Installer[..4], File.ReadAllBytes(partial));
        }

        [Fact]
        public void ReadsPublishedReleaseAndRejectsADifferentDownloadHost()
        {
            var feed = XDocument.Parse($"""
                <rss xmlns:sparkle="http://www.andymatuschak.org/xml-namespaces/sparkle">
                  <channel><item>
                    <sparkle:version>1.2.3</sparkle:version>
                    <pubDate>Sat, 26 Dec 2026 10:00:00 GMT</pubDate>
                    <enclosure url="https://github.com/LuganoPlanB/windows/releases/download/v1.2.3/plan-b-windows-1.2.3-x64.exe"
                      length="8" sparkle:os="windows-x64" sparkle:edSignature="{Update.Signature}" />
                  </item></channel>
                </rss>
                """);
            var release = WindowsUpdate.Read(feed, new Version(1, 2, 2));
            Assert.Equal(Update.Version, release.Version);
            Assert.Equal(new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero), release.Published);
            Assert.Null(WindowsUpdate.Read(feed, release.Version));
            feed.Root.Element("channel").Element("item").Element("enclosure").SetAttributeValue("url", Update.Url);
            Assert.Throws<InvalidDataException>(() => WindowsUpdate.Read(feed, new Version(1, 2, 2)));
        }

        private static async Task WriteInterruptedDownload(string path)
        {
            using var client = new HttpClient(new Handler(request =>
            {
                Assert.Null(request.Headers.Range);
                var response = Response(HttpStatusCode.OK, Installer[..4], "\"release\"");
                response.Content.Headers.ContentLength = Installer.Length;
                return response;
            }));
            await Assert.ThrowsAsync<IOException>(() =>
                ResumableUpdateDownload.FetchAsync(client, Update, path, null, CancellationToken.None));
            Assert.Equal(Installer[..4], File.ReadAllBytes(path));
        }

        private static HttpResponseMessage Response(HttpStatusCode code, byte[] bytes, string tag,
            ContentRangeHeaderValue range = null)
        {
            var response = new HttpResponseMessage(code) { Content = new ByteArrayContent(bytes) };
            response.Headers.ETag = EntityTagHeaderValue.Parse(tag);
            response.Content.Headers.ContentRange = range;
            return response;
        }

        private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(respond(request));
        }
        private sealed class TemporaryDirectory : IDisposable
        {
            internal string Path { get; } = Directory.CreateTempSubdirectory("planb-update-").FullName;
            public void Dispose() => Directory.Delete(Path, recursive: true);
        }
    }
}
