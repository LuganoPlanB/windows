// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;

namespace PlanBDesktop.Services
{
    internal sealed class PlanBUpdateService : IApplicationUpdateService, IDisposable
    {
        private readonly IPlanBApplication app;
        private readonly Settings settings;
        private readonly ILogger<PlanBUpdateService> logger;
        private readonly string publicKey;
        private readonly Version installed;
        private readonly bool previousAutomaticPreference;
        private readonly string verifier = Path.Combine(AppContext.BaseDirectory, "winsparkle-tool.exe");
        private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(30) };
        private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMinutes(1) };
        private readonly CancellationTokenSource shutdown = new();
        private bool checking;
        private bool disposed;

        internal PlanBUpdateService(IPlanBApplication app, Settings settings,
            ILogger<PlanBUpdateService> logger, string publicKey)
        {
            this.app = app;
            this.settings = settings;
            this.logger = logger;
            this.publicKey = publicKey;
            if (Version.TryParse(app.AppVersion, out var version) && version.Build >= 0)
                installed = new Version(version.Major, version.Minor, version.Build);

            if (IsAvailable && settings.AutomaticUpdateChecks == null)
            {
                try
                {
                    var value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Plan-B foundation\Plan B Windows\WinSparkle",
                        "CheckForUpdates", null);
                    previousAutomaticPreference = Convert.ToString(value, CultureInfo.InvariantCulture) == "1";
                }
                catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
                {
                    logger.LogWarning(ex, "Unable to read the previous automatic update setting.");
                }
            }

            timer.Tick += AutomaticCheck;
        }

        public bool IsAvailable => !disposed && installed != null && RuntimeInformation.ProcessArchitecture == Architecture.X64 &&
            WindowsUpdate.IsBase64(publicKey, 32) && File.Exists(verifier);

        public bool AutomaticUpdatesEnabled
        {
            get => IsAvailable && (settings.AutomaticUpdateChecks ?? previousAutomaticPreference);
            set
            {
                if (!IsAvailable || value == (settings.AutomaticUpdateChecks ?? previousAutomaticPreference))
                    return;

                settings.AutomaticUpdateChecks = value;
                StartAutomaticChecks();
            }
        }

        internal void StartAutomaticChecks()
        {
            timer.Stop();
            if (AutomaticUpdatesEnabled)
            {
                timer.Interval = TimeSpan.FromMinutes(1);
                timer.Start();
            }
        }

        private async void AutomaticCheck(object sender, EventArgs args)
        {
            timer.Interval = TimeSpan.FromDays(1);
            if (AutomaticUpdatesEnabled)
                await RunCheckAsync(manual: false);
        }

        public void CheckForUpdates() => app.Dispatch(ManualCheck);

        private async void ManualCheck() => await RunCheckAsync(manual: true);

        private async Task RunCheckAsync(bool manual)
        {
            if (!IsAvailable || checking || app.IsShuttingDown)
                return;

            checking = true;
            bool accepted = false;
            CancellationToken cancellation = shutdown.Token;
            try
            {
                var update = await GetUpdateAsync(cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (update == null)
                {
                    if (manual) ShowMessage($"Plan B Windows {installed} is up to date.", MessageBoxImage.Information);
                    return;
                }

                accepted = MessageBox.Show(
                    $"Plan B Windows {update.Version} was published on {update.Published.LocalDateTime:d}. Download and install it?",
                    ApplicationIdentity.DisplayName, MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.No) == MessageBoxResult.Yes;
                if (accepted)
                    await DownloadAndInstallAsync(update, cancellation);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or
                XmlException or Win32Exception or InvalidOperationException or OperationCanceledException)
            {
                logger.LogWarning(ex, "Plan B Windows update failed.");
                if ((manual || accepted) && !app.IsShuttingDown)
                {
                    ShowMessage(accepted
                        ? "The update could not be installed. Check for updates again to retry the download."
                        : "Could not check for updates. Please try again later.", MessageBoxImage.Warning);
                }
            }
            finally
            {
                checking = false;
            }
        }

        private async Task<WindowsUpdate> GetUpdateAsync(CancellationToken cancellation)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await http.GetAsync(WinSparkleApplicationUpdateService.AppcastUrl,
                HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(128 * 1024, timeout.Token);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                Async = true,
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 128 * 1024
            });
            var feed = await XDocument.LoadAsync(reader, LoadOptions.None, timeout.Token);
            return WindowsUpdate.Read(feed, installed);
        }

        private async Task DownloadAndInstallAsync(WindowsUpdate update, CancellationToken shutdownToken)
        {
            shutdownToken.ThrowIfCancellationRequested();
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
            CancellationToken token = cancellation.Token;

            var status = new TextBlock { Text = $"Downloading Plan B Windows {update.Version}…", Margin = new Thickness(0, 0, 0, 12) };
            var bar = new ProgressBar { Height = 14, Maximum = 100 };
            var cancel = new Button { Content = "Cancel", MinWidth = 80, Margin = new Thickness(0, 16, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right, IsCancel = true };
            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(status);
            panel.Children.Add(bar);
            panel.Children.Add(cancel);
            var dialog = new Window
            {
                Title = "Plan B Windows update",
                Width = 380,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowInTaskbar = true,
                Content = panel
            };
            bool finished = false;
            dialog.Closed += (_, _) =>
            {
                if (!finished) cancellation.Cancel();
            };
            cancel.Click += (_, _) => dialog.Close();
            dialog.Show();

            try
            {
                var profile = ApplicationIdentity.Profile;
                profile.EnsureDirectories();
                string cache = Path.Combine(profile.LocalDirectory, "Updates");
                ResumableUpdateDownload.RejectLink(cache);
                Directory.CreateDirectory(cache);
                string lockPath = Path.Combine(cache, "download.lock");
                ResumableUpdateDownload.RejectLink(lockPath);
                using var cacheLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                string partial = Path.Combine(cache, "installer.part");
                string installer = Path.Combine(cache, "setup.exe");
                ResumableUpdateDownload.RejectLink(installer);

                await ResumableUpdateDownload.FetchAsync(http, update, partial, new Progress<int>(value => bar.Value = value), token);
                token.ThrowIfCancellationRequested();
                status.Text = "Verifying the installer’s signature…";
                bar.Value = 100;

                // Pin the bytes while the trusted release verifier reads them.
                bool verified;
                using (var readLock = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.Read))
                    verified = await VerifyAsync(update, partial, token);
                if (!verified)
                {
                    File.Delete(partial);
                    File.Delete(partial + ".json");
                    throw new InvalidDataException("WinSparkle rejected the downloaded installer signature.");
                }

                token.ThrowIfCancellationRequested();
                File.Move(partial, installer, overwrite: true);
                try
                {
                    using var process = Process.Start(new ProcessStartInfo { FileName = installer, UseShellExecute = false })
                        ?? throw new InvalidOperationException("The update installer did not start.");
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    File.Move(installer, partial);
                    throw;
                }
                app.ExitPlanB();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            finally
            {
                finished = true;
                if (dialog.IsVisible) dialog.Close();
            }
        }

        private async Task<bool> VerifyAsync(WindowsUpdate update, string path, CancellationToken cancellation)
        {
            var start = new ProcessStartInfo { FileName = verifier, UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in new[] { "verify", "--public-key", publicKey, "--signature", update.Signature, path })
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start) ?? throw new InvalidOperationException("The update verifier did not start.");
            try
            {
                await process.WaitForExitAsync(cancellation);
                return process.ExitCode == 0;
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync();
                throw;
            }
        }

        private static void ShowMessage(string text, MessageBoxImage image) =>
            MessageBox.Show(text, ApplicationIdentity.DisplayName, MessageBoxButton.OK, image);

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            timer.Stop();
            shutdown.Cancel();
            http.Dispose();
            shutdown.Dispose();
        }
    }
}
