// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using ManagedShell.Interop;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.Infrastructure.Services;

namespace PlanBDesktop.MenuBar;

public partial class ForegroundAppInfoWindow : Window
{
    public ForegroundAppInfoWindow() => InitializeComponent();

    /// <summary>Shows a local snapshot of one window, even while the user switches applications.</summary>
    internal async Task ShowSnapshotAsync(WindowMetadataService metadata, IntPtr window, uint process, string caption,
        AppNameResult resolved, string preferenceKey)
    {
        using var lifetime = new CancellationTokenSource();
        void Cancel(object sender, EventArgs e) => lifetime.Cancel();
        Closed += Cancel;
        try
        {
            bool IsCurrent() => NativeMethods.GetWindowThreadProcessId(window, out uint pid) != 0 && pid == process;
            var title = new StringBuilder(4096);
            var windowClass = new StringBuilder(256);
            if (IsCurrent())
            {
                NativeMethods.GetWindowText(window, title, title.Capacity);
                NativeMethods.GetClassName(window, windowClass, windowClass.Capacity);
            }

            Details.Text = DisplayString.sMenus_Loading;
            Show();
            if (!IsCurrent())
            {
                Details.Text = DisplayString.sForegroundApplicationInfoUnavailable;
                return;
            }

            using var metadataTimeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            metadataTimeout.CancelAfter(TimeSpan.FromSeconds(3));
            WindowIdentityDetails identity = null;
            try
            {
                identity = await metadata.ReadIdentityDetailsAsync(window, CultureInfo.CurrentUICulture, metadataTimeout.Token);
            }
            catch (OperationCanceledException) when (!lifetime.IsCancellationRequested && metadataTimeout.IsCancellationRequested) { }

            void Render(BrowserProfileCaption profile) => Details.Text =
                IsCurrent() && (identity == null || identity.ProcessId == process)
                    ? FormatDetails(window, process, title.ToString(), windowClass.ToString(), caption, resolved,
                        preferenceKey, identity, profile)
                    : DisplayString.sForegroundApplicationInfoUnavailable;

            lifetime.Token.ThrowIfCancellationRequested();
            Render(null);
            if (identity?.ProcessId == process && IsCurrent())
            {
                try
                {
                    var profile = await BrowserProfileLookup.ReadAsync(window, process, identity.Name.ExecutableLeaf)
                        .WaitAsync(TimeSpan.FromSeconds(2), lifetime.Token);
                    if (profile != null) Render(profile);
                }
                catch (TimeoutException) { }
            }
        }
        catch (OperationCanceledException)
        {
            if (!lifetime.IsCancellationRequested)
                Details.Text = DisplayString.sForegroundApplicationInfoUnavailable;
        }
        finally
        {
            Closed -= Cancel;
        }
    }

    /// <summary>Formats the observed keys without interpreting labels as stable application IDs.</summary>
    internal static string FormatDetails(IntPtr window, uint process, string title, string windowClass, string caption,
        AppNameResult resolved, string preferenceKey, WindowIdentityDetails identity, BrowserProfileCaption profile)
    {
        var image = identity?.ImageRevision;
        var input = identity?.Name;
        (string Key, object Value)[] fields =
        [
            ("window.title", title), ("window.class", windowClass), ("window.handle", $"0x{window:X}"),
            ("process.id", process), ("process.creationFileTime", identity?.ProcessStarted is > 0 ? identity.ProcessStarted : null),
            ("process.executable", input?.ExecutableLeaf), ("process.imagePath", identity?.ImagePath),
            ("window.appUserModelId", identity?.WindowAumid), ("process.appUserModelId", identity?.ProcessAumid),
            ("app.effectiveAppUserModelId", input?.ExactAumid), ("app.idLookupUnavailable", identity?.AumidUnavailable),
            ("app.packageDisplayName", input?.PackagedName), ("app.packageRevision", identity?.PackageRevision),
            ("image.productName", input?.ProductName), ("image.fileDescription", input?.FileDescription),
            ("image.volume", image?.Volume), ("image.fileId", image?.FileId),
            ("image.length", image?.Length), ("image.lastWriteFileTime", image?.LastWrite),
            ("planb.caption", caption), ("planb.resolvedName", resolved?.Label), ("planb.nameSource", resolved?.Source),
            ("planb.preferenceKey", preferenceKey),
            ("browser.profileName", profile?.Name),
            ("browser.mode", profile?.Private == true ? "Private" : profile?.Guest == true ? "Guest" : null),
            ("browser.profileButton.name", profile?.AccessibilityName),
            ("browser.profileButton.automationId", profile?.AutomationId),
            ("browser.profileButton.class", profile?.ControlClass)
        ];
        var report = new StringBuilder();
        foreach (var (key, value) in fields)
        {
            string text = Convert.ToString(value, CultureInfo.InvariantCulture);
            report.Append(key).Append(" = ").AppendLine(string.IsNullOrEmpty(text) ? "—"
                : text.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t"));
        }
        return report.ToString();
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private void DragHeader(object sender, MouseButtonEventArgs e) => DragMove();
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
