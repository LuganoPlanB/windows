// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using ManagedShell.Common.Helpers;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace PlanBDesktop.MenuBarExtensions
{
    internal sealed record SearchEntry(string Name, string Path, long Generation, long AppRevision,
        ApplicationInfo App = null, DesktopSearchMatch File = null);

    public partial class Search : UserControl
    {
        private const int InitialLimit = 8, MoreResults = 32;
        private readonly DesktopSearchIndex index;
        private readonly ApplicationSearchSession apps;
        private readonly Func<string, int, CancellationToken, Task<DesktopSearchPage>> findFiles;
        private readonly Func<string, bool> startFile;
        private readonly Action unavailable;
        private readonly Action<object> activateResult;
        private CancellationTokenSource request;
        private int limit = InitialLimit;
        private long generation;
        private long focusEpoch;
        private bool ready, open, stopped;
        internal IMenuBar Host;
        public Action<object> ActivateResult => activateResult;
        internal bool IsAppMode => searchMode.SelectedIndex == 1;
        internal bool IsOpen => open;

        internal Search(IMenuBar host, DesktopSearchIndex index, ApplicationSearchSession apps,
            Func<string, int, CancellationToken, Task<DesktopSearchPage>> findFiles = null,
            Func<string, bool> startFile = null, Action unavailable = null, ResourceDictionary resources = null)
        {
            Host = host; this.index = index; this.apps = apps;
            this.findFiles = findFiles ?? index.SearchAsync;
            this.startFile = startFile ?? (path => ShellHelper.StartProcess(path));
            this.unavailable = unavailable ?? (() => PlanBMessage.Show(DisplayString.sSearch_Error,
                DisplayString.sError_OhNo, MessageBoxButton.OK, PlanBMessageImage.Error));
            activateResult = Activate;
            if (resources != null) Resources = resources;
            InitializeComponent(); ready = true;
            // The result list lives in a Popup. Bind rows to this local owner
            // rather than asking a visual-ancestor binding to cross that HWND.
            lstSearchResults.Tag = activateResult;
            index.Changed += OnIndexChanged; apps.Changed += OnAppsChanged;
            searchStr.TextChanged += searchStr_TextChanged;
            PlanBSearchMenu.SubmenuClosed += (_, e) => { if (ReferenceEquals(e.OriginalSource, PlanBSearchMenu)) CloseSearch(); };
            ShowState();
        }

        private void ShowState()
        {
            bool enabled = IsAppMode || index.IsBuilt;
            bool fileBecameReady = open && !stopped && !IsAppMode && enabled && !searchStr.IsEnabled;
            btnBuildIndex.Visibility = !IsAppMode && !index.IsBuilt ? Visibility.Visible : Visibility.Collapsed;
            btnBuildIndex.IsEnabled = !index.IsBuilding;
            btnRefreshApps.Visibility = IsAppMode ? Visibility.Visible : Visibility.Collapsed;
            btnRefreshApps.IsEnabled = !apps.IsRefreshing;
            searchStr.IsEnabled = enabled; btnClearSearch.IsEnabled = enabled;
            if (fileBecameReady) FocusInput();
        }
        private void Invalidate()
        {
            generation++; request?.Cancel();
            lstSearchResults.ItemsSource = null; btnViewResults.Visibility = Visibility.Collapsed;
        }
        private void ModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!ready || stopped) return;
            focusEpoch++;
            Invalidate(); limit = InitialLimit; ShowState(); SetStatus("");
            if (open) { _ = RefreshResultsAsync(); FocusInput(); }
        }
        private async void BuildIndex_Click(object sender, RoutedEventArgs e)
        {
            if (IsAppMode || index.IsBuilt || index.IsBuilding || stopped) return;
            long admitted = focusEpoch;
            btnBuildIndex.IsEnabled = false; SetStatus(DisplayString.sDesktopSearch_Building);
            // Index publication may enable input before BuildAsync returns.
            // ShowState owns that focus transition; query completion must never
            // delay it or refocus after the user has started navigating.
            try { await index.BuildAsync(); if (!stopped && !IsAppMode && open && admitted == focusEpoch) { ShowState(); await RefreshResultsAsync(); } }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException or System.IO.IOException or UnauthorizedAccessException)
            { if (!stopped && !IsAppMode && open) { ShowState(); SetStatus(DisplayString.sDesktopSearch_Unavailable); } }
        }
        private async void RefreshApps_Click(object sender, RoutedEventArgs e)
        {
            if (!IsAppMode || !open || stopped) return;
            Invalidate();
            try { await apps.RefreshAsync(); }
            catch (OperationCanceledException) { return; }
            if (!stopped && IsAppMode && open) await RefreshResultsAsync();
        }
        private async void searchStr_TextChanged(object sender, TextChangedEventArgs e)
        { limit = InitialLimit; await RefreshResultsAsync(true); }

        internal async Task RefreshResultsAsync(bool debounce = false)
        {
            Invalidate();
            if (!open || stopped) return;
            var current = new CancellationTokenSource(); request = current;
            long admitted = generation; bool appMode = IsAppMode;
            string term = searchStr.Text.Trim();
            bool Current() => !stopped && open && admitted == generation && !current.IsCancellationRequested && appMode == IsAppMode;
            try
            {
                if (debounce) await Task.Delay(150, current.Token);
                if (!Current()) return;
                ShowState();
                if (appMode)
                {
                    if (!apps.HasSnapshot) SetStatus(DisplayString.sDesktopSearch_AppSearching);
                    await apps.EnsureAsync(current.Token);
                    if (!Current()) return;
                    var matches = apps.Search(term, limit + 1);
                    long revision = apps.Revision;
                    lstSearchResults.ItemsSource = matches.Take(limit).Select(app => new SearchEntry(apps.Caption(app), "", admitted, revision, App: app)).ToArray();
                    btnViewResults.Visibility = matches.Count > limit ? Visibility.Visible : Visibility.Collapsed;
                    SetStatus(apps.RefreshFailed ? (apps.HasSnapshot ? DisplayString.sDesktopSearch_RefreshFailed : DisplayString.sDesktopSearch_AppUnavailable) : matches.Count == 0 ? DisplayString.sDesktopSearch_AppNoMatches : "");
                }
                else
                {
                    if (!index.IsBuilt || term.Length == 0) { SetStatus(""); return; }
                    SetStatus(DisplayString.sDesktopSearch_Searching);
                    var page = await findFiles(term, limit, current.Token);
                    if (!Current()) return;
                    lstSearchResults.ItemsSource = page.Matches.Select(file => new SearchEntry(file.Name, file.Path, admitted, 0, File: file)).ToArray();
                    btnViewResults.Visibility = page.HasMore ? Visibility.Visible : Visibility.Collapsed;
                    SetStatus(page.Matches.Count == 0 ? DisplayString.sDesktopSearch_NoMatches : "");
                }
                ShowState(); lstSearchResults.SelectedIndex = -1;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException)
            { if (Current()) SetStatus(appMode ? DisplayString.sDesktopSearch_AppUnavailable : DisplayString.sDesktopSearch_Unavailable); }
            finally { if (ReferenceEquals(request, current)) request = null; current.Dispose(); }
        }
        private void Activate(object value)
        {
            if (value is not SearchEntry entry || stopped || !open || entry.Generation != generation ||
                !lstSearchResults.Items.Cast<object>().Any(item => ReferenceEquals(item, value))) return;
            bool launched;
            if (IsAppMode) launched = entry.App != null && apps.TryLaunch(entry.App, entry.AppRevision);
            else
            {
                if (entry.File == null) return;
                launched = startFile(entry.File.Path);
                if (!launched) unavailable();
            }
            if (launched) CloseSearch();
        }
        private void SetStatus(string status) { searchStatus.Text = status; searchStatus.Visibility = status.Length == 0 ? Visibility.Collapsed : Visibility.Visible; }
        private async void btnViewResults_Click(object sender, RoutedEventArgs e) => await ShowMoreAsync();
        private async Task ShowMoreAsync() { if (btnViewResults.Visibility != Visibility.Visible) return; limit += MoreResults; await RefreshResultsAsync(); }
        private async void searchStr_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Return)
            {
                e.Handled = true;
                if (IsAppMode) Activate(lstSearchResults.SelectedItem ?? lstSearchResults.Items.Cast<object>().FirstOrDefault());
                else await ShowMoreAsync();
            }
            else if (e.Key == Key.Down && lstSearchResults.Items.Count > 0) { lstSearchResults.SelectedIndex = 0; lstSearchResults.Focus(); e.Handled = true; }
            else if (e.Key == Key.Escape) { if (searchStr.Text.Length > 0) searchStr.Clear(); else CloseSearch(); e.Handled = true; }
        }
        private void Results_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Return) { Activate(lstSearchResults.SelectedItem); e.Handled = true; }
            else if (e.Key == Key.Escape) { if (searchStr.Text.Length > 0) searchStr.Clear(); else CloseSearch(); e.Handled = true; }
        }
        private void searchStr_PreviewLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        { if (e.NewFocus == null && open && PlanBSearchMenu.IsSubmenuOpen) e.Handled = true; }
        private void btnClearSearch_Click(object sender, RoutedEventArgs e) { searchStr.Clear(); FocusInput(); }
        public async void FocusSearchBox(object sender, RoutedEventArgs e)
        { if (ReferenceEquals(e.OriginalSource, PlanBSearchMenu)) await BeginSearchAsync(); }
        internal async Task BeginSearchAsync()
        {
            if (stopped) return;
            open = true; long admitted = ++focusEpoch; Invalidate();
            ShowState(); FocusInput();
            if (!IsAppMode && !index.IsBuilt && !index.IsBuilding)
            {
                try { await index.RestoreAsync(); }
                catch (OperationCanceledException) { return; }
            }
            if (!open || stopped || admitted != focusEpoch) return;
            double availableHeight = Host == null ? SystemParameters.WorkArea.Height :
                System.Windows.Forms.Screen.FromHandle(Host.GetHandle()).WorkingArea.Height / System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleY;
            lstSearchResults.MaxHeight = Math.Max(100, availableHeight - 260);
            ShowState(); FocusInput(); await RefreshResultsAsync();
        }
        private void OnIndexChanged() => _ = Dispatcher.InvokeAsync(async () => { if (open && !stopped && !IsAppMode) { ShowState(); await RefreshResultsAsync(); } });
        private void OnAppsChanged() { if (open && !stopped && IsAppMode) { ShowState(); _ = RefreshResultsAsync(); } }
        private void FocusInput()
        {
            long admitted = focusEpoch; bool mode = IsAppMode;
            _ = Dispatcher.BeginInvoke(new Action(() => {
                if (!open || stopped || !IsLoaded || admitted != focusEpoch || mode != IsAppMode) return;
                if (!mode && !index.IsBuilt) btnBuildIndex.Focus();
                else { searchStr.Focus(); Keyboard.Focus(searchStr); }
            }), DispatcherPriority.Input);
        }
        internal void CloseSearch() { open = false; focusEpoch++; Invalidate(); PlanBSearchMenu.IsSubmenuOpen = false; }
        internal void Stop()
        {
            if (stopped) return; stopped = true; CloseSearch();
            index.Changed -= OnIndexChanged; apps.Changed -= OnAppsChanged; searchStr.TextChanged -= searchStr_TextChanged;
        }
        internal void ToggleSearch() => PlanBSearchMenu.IsSubmenuOpen = !PlanBSearchMenu.IsSubmenuOpen;
    }
}
