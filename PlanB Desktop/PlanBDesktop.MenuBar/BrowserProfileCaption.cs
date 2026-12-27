// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using PlanBDesktop.Common;

namespace PlanBDesktop.MenuBar
{
    internal sealed record BrowserProfileCaption(string Name, bool Private = false, bool Guest = false)
    {
        internal string AccessibilityName { get; init; }
        internal string AutomationId { get; init; }
        internal string ControlClass { get; init; }
        public override string ToString() => nameof(BrowserProfileCaption);
    }

    internal static class BrowserProfileLookup
    {
        private static readonly SemaphoreSlim Scanner = new(1);
        private static readonly object CacheLock = new();
        private static (IntPtr Window, uint Process, string Executable) last;
        private static long lastAt;
        private static Task<BrowserProfileCaption> lastResult;

        internal static Task<BrowserProfileCaption> ReadAsync(IntPtr window, uint process, string executable)
        {
            string browser = executable?.ToLowerInvariant();
            if (browser is not ("chrome.exe" or "msedge.exe" or "brave.exe" or "vivaldi.exe"))
                return Task.FromResult<BrowserProfileCaption>(null);

            lock (CacheLock)
            {
                var request = (window, process, browser);
                long now = Environment.TickCount64;
                if (last == request && now - lastAt < 1000)
                    return lastResult;

                last = request;
                lastAt = now;
                return lastResult = ScanAsync(window, process, browser == "msedge.exe");
            }
        }

        private static async Task<BrowserProfileCaption> ScanAsync(IntPtr window, uint process, bool edge)
        {
            if (!await Scanner.WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false))
                return null;
            try
            {
                return await Task.Run(() => FindProfile(window, process, edge)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or
                ArgumentException or COMException or TimeoutException)
            {
                return null;
            }
            finally
            {
                Scanner.Release();
            }
        }

        private static BrowserProfileCaption FindProfile(IntPtr window, uint process, bool edge)
        {
            var root = AutomationElement.FromHandle(window);
            if (root.Current.ProcessId != process || root.Current.ClassName != "Chrome_WidgetWin_1")
                return null;

            // Limit the search to browser chrome and prune document subtrees.
            var pending = new Queue<(AutomationElement Element, int Depth, bool Toolbar)>();
            pending.Enqueue((root, 0, false));
            var walker = TreeWalker.ControlViewWalker;
            int visited = 0;
            while (pending.TryDequeue(out var item) && ++visited <= 100)
            {
                var current = item.Element.Current;
                if (current.ControlType == ControlType.Document || current.ProcessId != process)
                    continue;

                bool toolbar = item.Toolbar || current.ControlType == ControlType.ToolBar;
                if (toolbar && current.ControlType == ControlType.Button &&
                    (edge ? current.ClassName == "EdgeAvatarToolbarButton" && current.AutomationId == "view_1009"
                        : current.ClassName is "AvatarToolbarButton" or "BraveAvatarToolbarButton"))
                {
                    var accessibilityName = current.Name;
                    return (FromAccessibilityName(accessibilityName, edge) ?? new BrowserProfileCaption(null)) with
                    {
                        AccessibilityName = accessibilityName,
                        AutomationId = current.AutomationId,
                        ControlClass = current.ClassName
                    };
                }

                if (item.Depth >= 9) continue;
                for (var child = walker.GetFirstChild(item.Element); child != null && pending.Count < 100;
                    child = walker.GetNextSibling(child))
                    pending.Enqueue((child, item.Depth + 1, toolbar));
            }
            return null;
        }

        internal static BrowserProfileCaption FromAccessibilityName(string value, bool edge)
        {
            value = value?.Trim();
            if (string.IsNullOrEmpty(value) || value.Length > 256) return null;

            if (value.StartsWith("InPrivate", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "Incognito", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "Navigazione in incognito", StringComparison.OrdinalIgnoreCase))
                return new BrowserProfileCaption(null, Private: true);
            if (string.Equals(value, "Guest", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "Ospite", StringComparison.OrdinalIgnoreCase))
                return new BrowserProfileCaption(null, Guest: true);

            if (edge)
            {
                // Edge's avatar control includes the profile label and a localized sign-in/status hint.
                int marker = value.LastIndexOf(" profile", StringComparison.OrdinalIgnoreCase);
                if (marker < 0) marker = value.LastIndexOf(" profilo", StringComparison.OrdinalIgnoreCase);
                if (marker <= 0) return null;
                char next = value.Length > marker + 8 ? value[marker + 8] : ',';
                if (next != ',' && next != '.') return null;
                value = value[..marker].Trim();
            }
            else if (value is "Profile" or "Google Chrome" or "Sign in" or "Accedi")
                return null;

            value = ForegroundApplicationPreference.CleanAlias(value);
            return value == null ? null : new BrowserProfileCaption(value);
        }
    }
}
