// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace PlanBDesktop.Infrastructure.Services
{
    internal sealed record WindowsUpdate(Version Version, DateTimeOffset Published, Uri Url, long Size, string Signature)
    {
        internal const long MaximumSize = 512 * 1024 * 1024;
        private static readonly XNamespace Sparkle = "http://www.andymatuschak.org/xml-namespaces/sparkle";

        internal static WindowsUpdate Read(XDocument feed, Version installed)
        {
            var channel = feed.Root?.Name == "rss" ? feed.Root.Element("channel") : null;
            if (channel == null)
                throw new InvalidDataException("Invalid Windows update feed.");

            WindowsUpdate latest = null;
            foreach (var item in channel.Elements("item"))
            {
                if (!Version.TryParse((string)item.Element(Sparkle + "version"), out var version) ||
                    version.Build < 0 || version.Revision >= 0 || version <= installed ||
                    latest != null && version <= latest.Version)
                    continue;

                var file = item.Element("enclosure");
                string tag = "v" + version;
                var url = new Uri($"https://github.com/LuganoPlanB/windows/releases/download/{tag}/plan-b-windows-{version}-x64.exe");
                string signature = (string)file?.Attribute(Sparkle + "edSignature");
                if ((string)file?.Attribute("url") != url.AbsoluteUri ||
                    (string)file.Attribute(Sparkle + "os") != "windows-x64" ||
                    !long.TryParse((string)file.Attribute("length"), out long length) || length <= 0 || length > MaximumSize ||
                    !DateTimeOffset.TryParseExact((string)item.Element("pubDate"), "r", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal, out var published) ||
                    !IsBase64(signature, 64))
                    throw new InvalidDataException("Invalid Windows update metadata.");

                latest = new WindowsUpdate(version, published, url, length, signature);
            }
            return latest;
        }

        internal static bool IsBase64(string text, int length) =>
            text != null && Convert.TryFromBase64String(text, new byte[length], out int written) && written == length;
    }

    internal static class ResumableUpdateDownload
    {
        private sealed record Resume(string Url, long Size, string Signature, string EntityTag);

        internal static async Task FetchAsync(HttpClient client, WindowsUpdate update, string partialPath,
            IProgress<int> progress, CancellationToken cancellation)
        {
            string statePath = partialPath + ".json";
            RejectLink(partialPath);
            RejectLink(statePath);
            using var file = new FileStream(partialPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 65536, true);
            Resume previous = ReadState(statePath);
            bool same = previous?.Url == update.Url.AbsoluteUri && previous.Size == update.Size && previous.Signature == update.Signature;
            if (same && file.Length == update.Size)
            {
                progress?.Report(100);
                return;
            }

            EntityTagHeaderValue etag = null;
            long offset = 0;
            if (same && file.Length > 0 && file.Length < update.Size &&
                EntityTagHeaderValue.TryParse(previous.EntityTag, out etag) && !etag.IsWeak)
                offset = file.Length;

            using var request = new HttpRequestMessage(HttpMethod.Get, update.Url);
            if (offset > 0)
            {
                request.Headers.Range = new RangeHeaderValue(offset, null);
                request.Headers.IfRange = new RangeConditionHeaderValue(etag);
            }

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentEncoding.Count != 0)
                throw new InvalidDataException("Unexpected encoding for the update installer.");

            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                var range = response.Content.Headers.ContentRange;
                if (offset == 0 || range?.Unit != "bytes" || range.From != offset || range.To != update.Size - 1 ||
                    range.Length != update.Size || !etag.Equals(response.Headers.ETag))
                    throw new InvalidDataException("The update server returned a mismatched byte range.");
            }
            else if (response.StatusCode == HttpStatusCode.OK)
                offset = 0;
            else
                throw new InvalidDataException("Unexpected installer response.");

            if (response.Content.Headers.ContentLength is long length && length != update.Size - offset)
                throw new InvalidDataException("Unexpected installer length.");

            if (offset == 0) file.SetLength(0);
            file.Position = offset;
            var validator = response.Headers.ETag;
            string savedTag = validator?.IsWeak == false ? validator.ToString() : null;
            // Publish the validator before writing bytes so an interrupted restart cannot
            // attribute a partial file to the previous release or validator.
            string temporary = statePath + ".tmp";
            RejectLink(temporary);
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Resume(update.Url.AbsoluteUri, update.Size, update.Signature, savedTag)));
            File.Move(temporary, statePath, overwrite: true);

            await using var source = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
            var buffer = new byte[65536];
            int percentage = (int)(100 * offset / update.Size);
            progress?.Report(percentage);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            int read;
            while ((read = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) != 0)
            {
                if (file.Position + read > update.Size) throw new InvalidDataException("Update exceeded its advertised length.");
                await file.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                int current = (int)(100 * file.Position / update.Size);
                if (current != percentage) progress?.Report(percentage = current);
            }
            if (file.Position != update.Size) throw new IOException("The update download was interrupted.");
        }

        private static Resume ReadState(string path)
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 4096) return null;
            try { return JsonSerializer.Deserialize<Resume>(File.ReadAllText(path)); }
            catch (JsonException) { return null; }
        }

        internal static void RejectLink(string path)
        {
            if (Path.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Update cache cannot use redirected files or directories.");
        }
    }
}
