// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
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

        [Fact]
        public async Task HandoffVerifiesAndLaunchesTheSameProtectedFinalFile()
        {
            using var cache = new TemporaryDirectory();
            string partial = Path.Combine(cache.Path, "installer.part");
            string installer = Path.Combine(cache.Path, "setup.exe");
            File.WriteAllBytes(partial, Installer);
            File.WriteAllBytes(installer, [0]);
            var downloaded = ReadIdentity(partial);
            var previous = ReadIdentity(installer);
            Assert.NotEqual(downloaded, previous);

            var events = new List<string>();
            await PlanBUpdateService.VerifyAndLaunchAsync(partial, installer, Installer.Length, async (path, _) =>
            {
                await Task.Yield();
                Assert.Equal(installer, path);
                Assert.False(File.Exists(partial));
                Assert.Equal(downloaded, ReadIdentity(path));
                Assert.Equal(Installer, File.ReadAllBytes(path));
                AssertSharingDenied(path, 0x40000000); // GENERIC_WRITE
                AssertSharingDenied(path, 0x00010000); // DELETE
                events.Add("verify");
                return true;
            }, path =>
            {
                Assert.Equal(installer, path);
                Assert.False(File.Exists(partial));
                Assert.Equal(downloaded, ReadIdentity(path));
                Assert.Equal(Installer, File.ReadAllBytes(path));
                AssertSharingDenied(path, 0x40000000); // GENERIC_WRITE
                AssertSharingDenied(path, 0x00010000); // DELETE
                events.Add("launch");
            }, () => events.Add("exit"), CancellationToken.None);
            Assert.Equal(new[] { "verify", "launch", "exit" }, events);
            using var reopened = File.OpenHandle(installer, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task HandoffRejectsSizeMismatchOrInvalidSignatureAndClearsStagedFiles(bool sizeMatches)
        {
            using var cache = new TemporaryDirectory();
            string partial = Path.Combine(cache.Path, "installer.part");
            string installer = Path.Combine(cache.Path, "setup.exe");
            File.WriteAllBytes(partial, sizeMatches ? Installer : Installer[..4]);
            File.WriteAllText(partial + ".json", "resume fixture");
            int verifications = 0;
            int calls = 0;
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                PlanBUpdateService.VerifyAndLaunchAsync(partial, installer, Installer.Length, (path, _) =>
                {
                    Assert.Equal(installer, path);
                    verifications++;
                    return Task.FromResult(false);
                }, _ => calls++, () => calls++, CancellationToken.None));
            Assert.Equal(sizeMatches ? 1 : 0, verifications);
            Assert.Equal(0, calls);
            Assert.False(File.Exists(partial));
            Assert.False(File.Exists(partial + ".json"));
            Assert.False(File.Exists(installer));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task HandoffCancellationRetainsResumeFilesAndDoesNotLaunch(bool verifierObservesCancellation)
        {
            using var cache = new TemporaryDirectory();
            using var cancellation = new CancellationTokenSource();
            string partial = Path.Combine(cache.Path, "installer.part");
            string installer = Path.Combine(cache.Path, "setup.exe");
            File.WriteAllBytes(partial, Installer);
            File.WriteAllText(partial + ".json", "resume fixture");
            var downloaded = ReadIdentity(partial);
            int calls = 0;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                PlanBUpdateService.VerifyAndLaunchAsync(partial, installer, Installer.Length, async (path, token) =>
                {
                    Assert.Equal(installer, path);
                    Assert.Equal(downloaded, ReadIdentity(path));
                    await Task.Yield();
                    cancellation.Cancel();
                    if (verifierObservesCancellation) token.ThrowIfCancellationRequested();
                    return true;
                }, _ => calls++, () => calls++, cancellation.Token));
            Assert.Equal(0, calls);
            Assert.False(File.Exists(installer));
            Assert.Equal(downloaded, ReadIdentity(partial));
            Assert.Equal("resume fixture", File.ReadAllText(partial + ".json"));
            using var reopened = File.OpenHandle(partial, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }

        [Fact]
        public async Task HandoffResumesInterruptedDownloadAndRetriesLaunchWithoutDownloadingAgain()
        {
            using var cache = new TemporaryDirectory();
            string partial = Path.Combine(cache.Path, "installer.part");
            string installer = Path.Combine(cache.Path, "setup.exe");
            await WriteInterruptedDownload(partial);
            var downloaded = ReadIdentity(partial);
            int verifications = 0;
            int exits = 0;
            int requests = 0;
            using var client = new HttpClient(new Handler(request =>
            {
                requests++;
                Assert.Equal("bytes=4-", request.Headers.Range?.ToString());
                Assert.Equal("\"release\"", request.Headers.IfRange?.ToString());
                return Response(HttpStatusCode.PartialContent, Installer[4..], "\"release\"",
                    new ContentRangeHeaderValue(4, 7, 8));
            }));
            Task<bool> Verify(string path, CancellationToken _)
            {
                Assert.Equal(installer, path);
                Assert.Equal(downloaded, ReadIdentity(path));
                Assert.Equal(Installer, File.ReadAllBytes(path));
                AssertSharingDenied(Path.Combine(cache.Path, "download.lock"), 0x40000000);
                verifications++;
                return Task.FromResult(true);
            }

            await Assert.ThrowsAsync<Win32Exception>(() =>
                PlanBUpdateService.FetchAndInstallAsync(client, Update, cache.Path, null, Verify,
                    _ => throw new Win32Exception(2), () => exits++, CancellationToken.None));
            Assert.Equal(0, exits);
            Assert.False(File.Exists(installer));
            Assert.Equal(downloaded, ReadIdentity(partial));
            Assert.True(File.Exists(partial + ".json"));
            await PlanBUpdateService.FetchAndInstallAsync(client, Update, cache.Path, null, Verify,
                path => Assert.Equal(downloaded, ReadIdentity(path)), () => exits++, CancellationToken.None);
            Assert.Equal(1, requests);
            Assert.Equal(2, verifications);
            Assert.Equal(1, exits);
            Assert.Empty(Directory.GetFiles(cache.Path, ".update-*.tmp"));
            using var reopened = File.OpenHandle(Path.Combine(cache.Path, "download.lock"), FileMode.Open,
                FileAccess.ReadWrite, FileShare.None);
        }

        [Theory]
        [InlineData("occupied")]
        [InlineData("redirected")]
        [InlineData("file")]
        [InlineData("relative")]
        public async Task HandoffRejectsUnavailableCacheBeforeDownloading(string condition)
        {
            using var temporary = new TemporaryDirectory();
            string cache = Path.Combine(temporary.Path, "Updates");
            string target = Path.Combine(temporary.Path, "OwnedTarget");
            FileStream otherDownload = null;
            switch (condition)
            {
                case "occupied":
                    Directory.CreateDirectory(cache);
                    otherDownload = new FileStream(Path.Combine(cache, "download.lock"), FileMode.CreateNew,
                        FileAccess.ReadWrite, FileShare.None);
                    break;
                case "redirected":
                    Directory.CreateDirectory(target);
                    WindowsImageMetadataSampleTests.CreateJunction(cache, target);
                    break;
                case "file":
                    File.WriteAllText(cache, "occupied cache path");
                    break;
                case "relative":
                    cache = "Updates";
                    break;
            }

            try
            {
                int requests = 0, calls = 0;
                using var client = new HttpClient(new Handler(_ =>
                {
                    requests++;
                    return Response(HttpStatusCode.OK, Installer, "\"release\"");
                }));
                await Assert.ThrowsAnyAsync<IOException>(() =>
                    PlanBUpdateService.FetchAndInstallAsync(client, Update, cache, null, (_, _) =>
                    {
                        calls++;
                        return Task.FromResult(true);
                    }, _ => calls++, () => calls++, CancellationToken.None));
                Assert.Equal(0, requests);
                Assert.Equal(0, calls);
                if (condition == "redirected") Assert.Empty(Directory.EnumerateFileSystemEntries(target));
            }
            finally
            {
                otherDownload?.Dispose();
                if (condition == "redirected") Directory.Delete(cache);
            }
        }

        private static (uint Volume, uint High, uint Low) ReadIdentity(string path)
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Assert.True(new WindowsImagePathAccess().GetInformation(handle, out var info));
            return (info.VolumeSerial, info.IndexHigh, info.IndexLow);
        }

        private static void AssertSharingDenied(string path, uint access)
        {
            using var handle = new WindowsImagePathAccess().OpenPath(path, access, (uint)(FileShare.ReadWrite | FileShare.Delete));
            int error = Marshal.GetLastPInvokeError();
            Assert.True(handle.IsInvalid);
            Assert.Equal(32, error); // ERROR_SHARING_VIOLATION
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
