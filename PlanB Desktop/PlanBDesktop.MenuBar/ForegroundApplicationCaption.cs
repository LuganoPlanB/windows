// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.Infrastructure.Services;

namespace PlanBDesktop.MenuBar
{
    internal sealed class ForegroundApplicationCaption : IDisposable
    {
        private readonly TextBlock caption;
        private readonly MenuItem menu;
        private readonly TextBox alias;
        private readonly CheckBox browser;
        private readonly WindowMetadataService metadata;
        private readonly Settings settings;
        private readonly DispatcherTimer saveTimer;
        private readonly DispatcherTimer fallback;
        private readonly WinEvent callback;
        private readonly IntPtr hook;
        private ApplicationNameState name;
        private IntPtr current;
        private uint process;
        private WindowLabelSession session;
        private string key;
        private string editKey;
        private ForegroundApplicationPreference draft;
        private BrowserProfileCaption profile;
        private long probe;
        private bool loading, refreshQueued, disposed, detectionEnabled;

        internal ForegroundApplicationCaption(TextBlock caption, MenuItem menu, TextBox alias, CheckBox browser,
            WindowMetadataService metadata, Settings settings)
        {
            this.caption = caption;
            this.menu = menu;
            this.alias = alias;
            this.browser = browser;
            this.metadata = metadata;
            this.settings = settings;

            saveTimer = new DispatcherTimer(DispatcherPriority.Background, caption.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(350)
            };
            saveTimer.Tick += CommitEdit;
            menu.SubmenuOpened += Opened;
            menu.SubmenuClosed += Closed;
            alias.TextChanged += AliasChanged;
            browser.Checked += BrowserChanged;
            browser.Unchecked += BrowserChanged;
            settings.PropertyChanged += SettingsChanged;

            callback = OnForegroundEvent;
            // EVENT_SYSTEM_FOREGROUND, WINEVENT_OUTOFCONTEXT.
            hook = SetWinEventHook(3, 3, IntPtr.Zero, callback, 0, 0, 0);
            if (hook == IntPtr.Zero)
            {
                fallback = new DispatcherTimer(DispatcherPriority.Background, caption.Dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(200)
                };
                fallback.Tick += ForegroundChanged;
                fallback.Start();
            }
            Refresh();
        }

        private void OnForegroundEvent(IntPtr handle, uint type, IntPtr window, int objectId, int childId, uint thread, uint time)
        {
            if (disposed || refreshQueued) return;
            refreshQueued = true;
            caption.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                refreshQueued = false;
                Refresh();
            }));
        }

        private void ForegroundChanged(object sender, EventArgs e) => Refresh();

        private void Refresh()
        {
            if (disposed) return;
            var window = GetForegroundWindow();
            if (window == current) return;
            GetWindowThreadProcessId(window, out uint nextProcess);
            // Opening the menu temporarily puts the bar in the foreground.
            if (nextProcess == Environment.ProcessId) return;

            menu.IsSubmenuOpen = false;
            EndEdit();
            current = window;
            process = nextProcess;
            ResetSession();
            Render();
            if (nextProcess == 0 || window == GetShellWindow()) return;
            name = new ApplicationNameState();
            name.PropertyChanged += NameChanged;
            session = metadata.CreateSession(name, window, new DispatcherSynchronizationContext(caption.Dispatcher));
            _ = session.RefreshAsync(CultureInfo.CurrentUICulture);
        }

        private void NameChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!ReferenceEquals(sender, name)) return;
            if (e.PropertyName == nameof(ApplicationNameState.IdentityRevision))
            {
                var next = ForegroundApplicationPreference.KeyFor(name.IdentityKeys);
                if (next != key)
                {
                    menu.IsSubmenuOpen = false;
                    EndEdit();
                    key = next;
                    ProbeProfile();
                }
            }
            Render();
        }

        private ForegroundApplicationPreference ReadPreference(string identity) =>
            identity != null && settings.ForegroundApplications.TryGetValue(identity, out var value) ? value : null;

        private ForegroundApplicationPreference Preference => editKey != null && editKey == key ? draft : ReadPreference(key);

        private void Render()
        {
            var resolved = name?.Name;
            string label = ForegroundApplicationPreference.CleanAlias(Preference?.Alias) ??
                (resolved?.Source is null or AppNameSource.Generic ? "" : resolved.Label);
            string suffix = profile?.Private == true ? DisplayString.sForegroundApplicationPrivate :
                profile?.Guest == true ? DisplayString.sForegroundApplicationGuest : profile?.Name;
            string text = string.IsNullOrEmpty(suffix) || string.IsNullOrEmpty(label) ? label : label + " · " + suffix;
            if (caption.Text != text) caption.Text = text;
            menu.Visibility = string.IsNullOrEmpty(label) ? Visibility.Collapsed : Visibility.Visible;
            menu.IsEnabled = key != null;
        }

        private void Opened(object sender, RoutedEventArgs e)
        {
            if (!ReferenceEquals(sender, e.Source) || key == null) return;
            editKey = key;
            draft = ReadPreference(editKey);
            loading = true;
            try
            {
                alias.Text = draft?.Alias ?? "";
                browser.IsChecked = draft?.Browser == true;
            }
            finally
            {
                loading = false;
            }
        }

        private void Closed(object sender, RoutedEventArgs e)
        {
            if (ReferenceEquals(sender, e.Source)) EndEdit();
        }

        private void AliasChanged(object sender, TextChangedEventArgs e) => Edited();
        private void BrowserChanged(object sender, RoutedEventArgs e) => Edited();

        private void Edited()
        {
            if (loading || editKey == null || editKey != key) return;
            string text = ForegroundApplicationPreference.CleanAlias(alias.Text);
            if (text == null && !string.IsNullOrWhiteSpace(alias.Text)) text = draft?.Alias;
            bool enabled = browser.IsChecked == true;
            var next = text != null || enabled ? new ForegroundApplicationPreference(text, enabled) : null;
            if (draft == next) return;

            bool browserChanged = (draft?.Browser == true) != enabled;
            draft = next;
            Render();
            saveTimer.Stop();
            saveTimer.Start();
            if (browserChanged) ProbeProfile();
        }

        private void SettingsChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(Settings.ForegroundApplications) || editKey != null) return;
            if (detectionEnabled != (Preference?.Browser == true)) ProbeProfile();
            else Render();
        }

        private void CommitEdit(object sender, EventArgs e) => CommitEdit();

        private void CommitEdit()
        {
            saveTimer.Stop();
            if (editKey == null || draft == ReadPreference(editKey)) return;
            var preferences = settings.ForegroundApplications;
            settings.ForegroundApplications = draft == null
                ? preferences.Remove(editKey) : preferences.SetItem(editKey, draft);
        }

        private void EndEdit()
        {
            CommitEdit();
            editKey = null;
            draft = null;
        }

        private async void ProbeProfile()
        {
            long request = ++probe;
            profile = null;
            detectionEnabled = Preference?.Browser == true;
            Render();
            if (!detectionEnabled || current == IntPtr.Zero) return;

            IntPtr target = current;
            uint expectedProcess = process;
            var result = await BrowserProfileLookup.ReadAsync(target, expectedProcess, name?.IdentityKeys?.ExecutableLeaf);
            if (disposed || request != probe || current != target) return;
            GetWindowThreadProcessId(target, out uint observedProcess);
            if (observedProcess != expectedProcess) return;
            profile = result;
            Render();
        }

        public void Dispose()
        {
            disposed = true;
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
            if (fallback != null)
            {
                fallback.Stop();
                fallback.Tick -= ForegroundChanged;
            }
            EndEdit();
            saveTimer.Tick -= CommitEdit;
            menu.SubmenuOpened -= Opened;
            menu.SubmenuClosed -= Closed;
            alias.TextChanged -= AliasChanged;
            browser.Checked -= BrowserChanged;
            browser.Unchecked -= BrowserChanged;
            settings.PropertyChanged -= SettingsChanged;
            ResetSession();
            GC.KeepAlive(callback);
        }

        private void ResetSession()
        {
            ++probe;
            detectionEnabled = false;
            profile = null;
            key = null;
            if (name != null) name.PropertyChanged -= NameChanged;
            name = null;
            session?.Dispose();
            session = null;
        }

        private delegate void WinEvent(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time);
        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    }
}
