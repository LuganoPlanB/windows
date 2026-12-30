// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.MenuBar;
using PlanBDesktop.MenuBarExtensions;
using PlanBDesktop.Taskbar;
using PlanBDesktop.MenuBarExtensions.Commands;
using PlanBDesktop.Tests.Fixtures;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;

namespace PlanBDesktop.Testing
{
    // Reusable Search/retirement fixture; admitted exclusively by the reviewed
    // physical channel. No profiles, real inventories or installed app execution.
    internal static class SearchScenario
    {
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern IntPtr GetFocus();
        internal static int Run(Dictionary<string, string> options)
        {
            if (!PhysicalDesktopAuthorization.IsPhysical) throw new InvalidOperationException("physical-search-authorization");
            string output = options["output-directory"], scale = options["resolution"] == "1366x768" ? "Low" : "High";
            Directory.CreateDirectory(output);
            string inputRoot = Path.Combine(output, "input"); Directory.CreateDirectory(inputRoot);
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "Search" };
            var checks = new List<string>(); var observations = new List<object>(); var cleanup = new List<string>();
            string stage = "setup";
            string lastInputReason = null;
            void Require(bool good, string id) { stage = id; if (!good) throw new InvalidOperationException(id); checks.Add(id); }
            System.Windows.Application app = null;
            Window window = null; AppearanceRuntime appearance = null; SearchMenuBarExtension extension = null; ApplicationSearchSession session = null;
            ToggleSearchCommand command = null; Search view = null, secondView = null;
            NavigationBarPresentation navigation = null; HorizontalRegionHost navigationHost = null;
            IntPtr awareness = IntPtr.Zero;
            var initialHarvest = new TaskCompletionSource<IReadOnlyList<ApplicationInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var lifetime = new SearchScenarioCleanup();
            void CleanupFailure(string id, Exception error)
            {
                cleanup.Add(id);
                if (observations.Count < 32) observations.Add(SearchScenarioProtocol.Failure(id, error));
            }
            void CloseOwnedUi() => lifetime.Run(new (string, Action)[] {
                ("search-popup-close", () => { view?.CloseSearch(); secondView?.CloseSearch(); }),
                ("search-stop", () => extension?.Dispose()), ("search-command-dispose", () => command?.Dispose()),
                ("retirement-navigation-dispose", () => navigation?.Dispose()), ("retirement-host-dispose", () => navigationHost?.Dispose()),
                ("search-session-dispose", () => session?.Dispose()), ("search-appearance-dispose", () => appearance?.Dispose()),
                ("search-alias-restore", () => CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty))
            }, () => { if (window?.IsVisible == true) window.Close(); },
                () => { if (app != null && !app.Dispatcher.HasShutdownStarted) app.Shutdown(); }, CleanupFailure);
            try
            {
                awareness = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
                Require(awareness != IntPtr.Zero, "physical-search-pmv2");
                app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Require(!Directory.Exists(ApplicationIdentity.Profile.LocalDirectory) && !Directory.Exists(ApplicationIdentity.Profile.RoamingDirectory), "physical-search-fresh-profile");
                var settings = new Settings { Language = "en_US", EnableMenuExtraSearch = true, EnableMenuBarMultiMon = false };
                SyntheticSettings.Publish(settings);
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                var catalog = DispatchProxy.Create<IAppGrabber, SearchScenarioCatalog>(); var proxy = (SearchScenarioCatalog)(object)catalog;
                var pins = proxy.Categories.GetSpecialCategory(AppCategoryType.QuickLaunch);
                var first = new ApplicationInfo { Path = @"C:\Synthetic\User\profile-one.lnk", Target = "Code.exe", Name = "Budget-private-2026.xlsx" };
                var second = new ApplicationInfo { Path = @"C:\Synthetic\Common\profile-two.lnk", Target = "Code.exe", Name = "title-CANARY-L1" };
                var packaged = new ApplicationInfo { Path = "appx:Example.Suite_abc!Draw", Target = "Example.Suite_abc!Draw", Name = "tab-CANARY", AllowRunAsAdmin = true };
                pins.Add(first); pins.Add(second);
                var inventory = new[] { first, second, packaged, new ApplicationInfo { Path = first.Path.ToUpperInvariant(), Target = first.Target, Name = "private-copy" } };
                int scans = 0; bool fail = false;
                session = new ApplicationSearchSession(catalog, app.Dispatcher, _ => { scans++; if (scans == 1) return initialHarvest.Task; return fail ? Task.FromException<IReadOnlyList<ApplicationInfo>>(new IOException("synthetic failure")) : Task.FromResult<IReadOnlyList<ApplicationInfo>>(inventory); });
                CatalogApplicationNames.ReloadAliases(new AppNameAliases(aumids: new Dictionary<string, string> { [packaged.Target] = "制作" }));
                for (int i = 0; i < 45; i++) File.WriteAllText(Path.Combine(inputRoot, $"oracle-{i:D2}.txt"), "not-searchable-content");
                var files = new List<string>();
                DesktopSearchIndex index = null; // Non-owning observation; extension retains disposal ownership.
                extension = new SearchMenuBarExtension(settings, catalog, session, () => index = new DesktopSearchIndex(inputRoot), path => { files.Add(path); return true; }, () => throw new InvalidOperationException("synthetic-file-launch-failed"));
                var barHost = DispatchProxy.Create<IMenuBar, SearchScenarioHost>();
                ((SearchScenarioHost)(object)barHost).Handle = () => window == null ? IntPtr.Zero : new WindowInteropHelper(window).Handle;
                view = (Search)extension.StartControl(barHost);
                secondView = (Search)extension.StartControl(barHost);
                var shell = new MenuBarExtensionsShellExtension(null, null, settings); shell.MenuExtras.Add(extension);
                command = new ToggleSearchCommand(new IShellExtension[] { shell }, settings);
                var heading = new TextBlock { Text = "Synthetic Search", Foreground = Brushes.White };
                var views = new StackPanel { Orientation = Orientation.Horizontal }; views.Children.Add(view); views.Children.Add(secondView);
                var panel = new StackPanel(); panel.Children.Add(heading); panel.Children.Add(views);
                var surface = new Border { Background = Brushes.DimGray, Padding = new Thickness(8, 8, 8, 0), Child = panel };
                var area = SystemParameters.WorkArea;
                window = new Window { Title = "Owned Search fixture", Content = surface, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize, Width = 580, SizeToContent = SizeToContent.Height, Left = area.Left + 20, Top = area.Top + 20 };
                appearance = new AppearanceRuntime(app.Resources, app.Dispatcher, () => window.InvalidateMeasure()); appearance.Refresh();
                Require(Math.Abs((double)appearance.Overlay["AppearanceTextScale"] - (scale == "Low" ? 1 : 1.25)) < .001, "physical-search-effective-text-scale");
                window.Loaded += async (_, _) =>
                {
                    try
                    {
                        await ComponentScenario.Present(window); await PhysicalInputFixture.Acquire(window, checks, observations);
                        Require(view.IsLoaded && view.IsVisible && secondView.IsLoaded && secondView.IsVisible, "search-both-synthetic-controls-loaded-visible");
                        heading.Text = AppNamePrivacyFixtures.Canaries[0].UnsafeProjection;
                        stage = "search-uia-negative-control-present"; await ComponentScenario.Present(window); checks.Add(stage);
                        Require(AppNamePrivacyFixtures.FindLeaks((await MenuCompositionScenario.Uia(window)).Select(value => value.Name)).Count > 0, "search-uia-negative-control");
                        heading.Text = "Synthetic Search";
                        var root = (MenuItem)view.FindName("PlanBSearchMenu"); var mode = (ComboBox)view.FindName("searchMode");
                        var text = (TextBox)view.FindName("searchStr"); var results = (ListView)view.FindName("lstSearchResults");
                        var productionPopup = MenuCompositionScenario.Popup(root);
                        var popupChild = (FrameworkElement)productionPopup.Child;
                        report["popupTemplate"] = new { productionPopup.AllowsTransparency, productionPopup.Placement, productionPopup.PopupAnimation,
                            margin = new[] { popupChild.Margin.Left, popupChild.Margin.Top, popupChild.Margin.Right, popupChild.Margin.Bottom },
                            effectPresent = popupChild.Effect != null, fixtureBackdrop = false };
                        bool Toggle()
                        {
                            var secondary = (MenuItem)secondView.FindName("PlanBSearchMenu");
                            Require(!secondView.IsOpen && !secondary.IsSubmenuOpen, "search-secondary-inactive-before-toggle");
                            bool accepted = command.Execute();
                            Require(!secondView.IsOpen && !secondary.IsSubmenuOpen, "search-toggle-activates-only-assigned-view");
                            return accepted;
                        }
                        Require(Toggle(), "production-toggle-search-command"); await Until(() => root.IsSubmenuOpen, "search-opens-from-command");
                        Require(mode.SelectedIndex == 0 && !text.IsEnabled && scans == 0, "file-mode-default-no-app-scan");
                        stage = "search-initial-popup-present"; await ComponentScenario.Present(window); checks.Add(stage);
                        await Key(mode, 0x28, true);
                        await Until(() => view.IsAppMode && text.IsKeyboardFocused && session.IsRefreshing, "app-input-focus-before-pending-harvest-completes");
                        await Key(mode, 0x24, true);
                        var buildButton = (Button)view.FindName("btnBuildIndex");
                        await Until(() => !view.IsAppMode && buildButton.IsKeyboardFocused, "file-mode-switch-focus-during-app-harvest");
                        await InputReady(mode, "search-owned-selector-focus-readiness");
                        Require(mode.Focus() && mode.IsKeyboardFocusWithin, "owned-selector-focus-before-late-completion");
                        Require(Readiness(mode) == null, "search-owned-selector-readiness-after-focus");
                        initialHarvest.SetResult(inventory);
                        await Until(() => session.HasSnapshot && !session.IsRefreshing, "held-initial-harvest-settles");
                        await ComponentScenario.Present(window);
                        Require(mode.IsKeyboardFocusWithin && !view.IsAppMode, "late-app-completion-cannot-refocus-file-mode");
                        await Key(mode, 0x28);
                        await Until(() => view.IsAppMode && text.IsKeyboardFocused && results.Items.Count == 3, "native-mode-switch-focus-and-unbuilt-file-independence");
                        foreach (byte key in new byte[] { 0x43, 0x4F, 0x44, 0x45 }) await Key(text, key);
                        await Until(() => results.Items.Count == 2, "native-app-query-settles");
                        Require(LauncherSearchOracle.ProfilesMatch(results.Items.Cast<SearchEntry>().Select(item => item.App), first, second, item => session.Caption((ApplicationInfo)item)), "shared-launcher-profile-results");
                        await Capture("search-app", root, "Code (1)", "Code (2)");
                        await Key(text, 0x0D); await Until(() => !root.IsSubmenuOpen, "app-enter-closes-popup");
                        Require(LauncherSearchOracle.DispatchMatches(proxy.Launched, new[] { first }), "app-enter-original-action-reference");
                        Require(Toggle(), "search-command-reopens-cached-mode"); await Until(() => root.IsSubmenuOpen && text.IsKeyboardFocused, "search-reopen-focus");
                        text.Text = "Code (2)"; await Until(() => results.Items.Count == 1, "exact-profile-query");
                        await Key(text, 0x0D); Require(ReferenceEquals(proxy.Launched.Last(), second), "exact-profile-enter-keeps-second-action");
                        Require(LauncherSearchOracle.DispatchMatches(proxy.Launched, new[] { first, second }), "keyboard-actions-dispatch-exactly-once-before-uia");
                        Require(Toggle(), "search-command-reopens-uia-row"); await Until(() => root.IsSubmenuOpen, "search-uia-row-popup-ready");
                        text.Text = "Code"; await Until(() => results.Items.Count == 2, "search-uia-row-results-ready");
                        var rowSurface = (FrameworkElement)MenuCompositionScenario.Popup(root).Child;
                        await Until(() => Descendants<MenuItem>(rowSurface).Any(row => row.IsVisible && row.DataContext is SearchEntry entry && entry.Name == "Code (1)"), "real-app-menuitem-realized");
                        var actualRow = Descendants<MenuItem>(rowSurface).Single(row => row.IsVisible && row.DataContext is SearchEntry entry && entry.Name == "Code (1)");
                        var rowControl = Descendants<SearchResult>(rowSurface).Single(control => ReferenceEquals(control.Content, actualRow));
                        await Until(() => actualRow.CommandParameter is SearchEntry entry && ReferenceEquals(entry, actualRow.DataContext) &&
                            results.Items.Cast<object>().Any(value => ReferenceEquals(value, entry)) && rowControl.Activation != null,
                            "search-real-row-bindings-ready");
                        await InputReady(actualRow, "search-real-row-owned-ready");
                        var rowSource = (HwndSource)PresentationSource.FromVisual(actualRow);
                        var selectedEntry = actualRow.CommandParameter as SearchEntry;
                        var rowStates = new List<object>(); int rowEvents = 0;
                        var previewClick = EventManager.GetRoutedEventsForOwner(typeof(MenuItem)).Single(value => value.Name == "PreviewClick");
                        void RowState(string phase)
                        {
                            rowEvents++;
                            if (rowStates.Count >= 8) { report["rowUiaObservationOverflow"] = true; return; }
                            try
                            {
                                var popup = MenuCompositionScenario.Popup(root);
                                var bound = actualRow.CommandParameter as SearchEntry;
                                rowStates.Add(new { phase, launchCount = proxy.Launched.Count,
                                    appMode = view.IsAppMode, resultCount = results.Items.Count,
                                    generation = (long)typeof(Search).GetField("generation", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(view),
                                    entryGeneration = selectedEntry?.Generation, boundGeneration = bound?.Generation,
                                    appRevision = session.Revision, entryRevision = selectedEntry?.AppRevision,
                                    entryCurrent = results.Items.Cast<object>().Any(value => ReferenceEquals(value, selectedEntry)),
                                    logicalOpen = view.IsOpen, root.IsSubmenuOpen, popup.IsOpen,
                                    popupPresented = popup.Child is Visual visual && PresentationSource.FromVisual(visual) is HwndSource,
                                    rowLoaded = actualRow.IsLoaded, rowVisible = actualRow.IsVisible, actualRow.StaysOpenOnClick,
                                    callbackBound = rowControl.Activation != null, commandMatchesCaptured = ReferenceEquals(actualRow.CommandParameter, selectedEntry) });
                            }
                            catch (Exception error) { rowStates.Add(SearchScenarioProtocol.Failure("search-row-state-observation", error)); }
                        }
                        RoutedEventHandler previewTrace = (_, _) => RowState("preview-click");
                        RoutedEventHandler clickTrace = (_, _) => RowState("routed-click-after-owner");
                        RoutedEventHandler closedTrace = (_, e) => { if (ReferenceEquals(e.OriginalSource, root)) RowState("submenu-closed"); };
                        actualRow.AddHandler(previewClick, previewTrace, true); actualRow.Click += clickTrace; root.SubmenuClosed += closedTrace;
                        try
                        {
                            int expected = proxy.Launched.Count + 1; RowState("before-invoke");
                            await Task.Run(() => {
                                var owner = AutomationElement.FromHandle(rowSource.Handle);
                                var element = owner.FindFirst(TreeScope.Subtree, new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem), new PropertyCondition(AutomationElement.NameProperty, "Code (1)")));
                                if (element?.Current.ProcessId != Environment.ProcessId || element.Current.IsOffscreen) throw new InvalidOperationException("search-owned-row-uia-invoke");
                                ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                            }).WaitAsync(TimeSpan.FromSeconds(15));
                            RowState("invoke-pattern-returned");
                            await Until(() => {
                                if (proxy.Launched.Count > expected) { stage = "search-row-uia-duplicate-dispatch"; throw new InvalidOperationException("search-row-uia-duplicate-dispatch"); }
                                return !root.IsSubmenuOpen && proxy.Launched.Count == expected;
                            }, "real-row-uia-invoke-dispatches-once");
                        }
                        finally
                        {
                            RowState("invoke-finished"); actualRow.RemoveHandler(previewClick, previewTrace);
                            actualRow.Click -= clickTrace; root.SubmenuClosed -= closedTrace;
                            report["rowUia"] = rowStates; report["rowUiaEventCount"] = Math.Min(rowEvents, 1000);
                        }
                        Require(ReferenceEquals(proxy.Launched.Last(), first), "real-row-binding-keeps-original-action");
                        Require(Toggle(), "search-command-reopens-refresh"); await Until(() => root.IsSubmenuOpen, "search-refresh-popup-ready");
                        text.Text = "Code"; await Until(() => results.Items.Count == 2, "search-refresh-results-ready");
                        int before = scans; fail = true; await Invoke("search-refresh-apps");
                        await Until(() => scans == before + 1 && session.RefreshFailed && results.Items.Count == 2, "failed-refresh-keeps-last-good-results");
                        await Capture("search-app-refresh-failed", root, "Code (1)", "Code (2)");
                        fail = false; await Invoke("search-refresh-apps"); await Until(() => !session.RefreshFailed && scans == before + 2, "explicit-refresh-recovers");
                        before = scans;
                        CatalogApplicationNames.ReloadAliases(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" }, aumids: new Dictionary<string, string> { [packaged.Target] = "制作" }));
                        await Until(() => results.Items.Count == 0, "alias-removes-stale-query-results");
                        text.Text = "Editor"; await Until(() => results.Items.Count == 2, "alias-current-results");
                        Require(scans == before, "alias-refresh-zero-shell-scans"); await Capture("search-app-aliased", root, "Editor (1)", "Editor (2)");
                        ((ComboBox)secondView.FindName("searchMode")).SelectedIndex = 1; await secondView.BeginSearchAsync(); await secondView.RefreshResultsAsync();
                        Require(scans == before && ((ListView)secondView.FindName("lstSearchResults")).Items.Count == 3, "second-view-reuses-session-snapshot"); secondView.CloseSearch();
                        object stale = results.Items[0];
                        await Key(mode, 0x24, true); await Until(() => !view.IsAppMode, "native-switch-to-file");
                        int launchedBefore = proxy.Launched.Count; view.ActivateResult(stale); Require(proxy.Launched.Count == launchedBefore, "mode-switch-rejects-stale-app-activation");
                        await Invoke("search-build-index"); await Until(() => text.IsEnabled && !index.IsBuilding && ((Button)view.FindName("btnBuildIndex")).Visibility == Visibility.Collapsed, "explicit-file-index-build");
                        await Until(() => {
                            var focused = System.Windows.Input.Keyboard.FocusedElement;
                            report["fileBuildFocus"] = new { index.IsBuilt, index.IsBuilding, text.IsEnabled, text.IsLoaded, text.IsVisible,
                                text.IsKeyboardFocused, text.IsKeyboardFocusWithin, logicalOpen = view.IsOpen, root.IsSubmenuOpen,
                                focusEpoch = (long)typeof(Search).GetField("focusEpoch", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(view),
                                generation = (long)typeof(Search).GetField("generation", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(view),
                                queryPending = typeof(Search).GetField("request", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(view) != null,
                                focusedControl = focused == null ? "none" : ReferenceEquals(focused, text) ? "input" : ReferenceEquals(focused, mode) ? "mode" :
                                    ReferenceEquals(focused, results) ? "results" : ReferenceEquals(focused, view.FindName("btnBuildIndex")) ? "build" : "other" };
                            return text.IsKeyboardFocused && text.IsEnabled;
                        }, "file-build-production-input-focus-before-edit");
                        text.Clear();
                        foreach (byte key in new byte[] { 0x4F, 0x52, 0x41, 0x43, 0x4C, 0x45 }) await Key(text, key);
                        await Until(() => results.Items.Count == 8, "file-initial-eight");
                        await Key(text, 0x0D); await Until(() => results.Items.Count == 40, "file-enter-expands-by-thirty-two");
                        await Key(text, 0x0D); await Until(() => results.Items.Count == 45, "file-more-exhausts-fixture");
                        await Capture("search-file", root, "oracle-00.txt");
                        var selected = (SearchEntry)results.Items[0]; await Key(text, 0x28); await Key(results, 0x0D);
                        Require(files.SequenceEqual(new[] { selected.File.Path }) && !root.IsSubmenuOpen, "file-native-selection-activates-exact-path");
                        view.ActivateResult(selected); Require(files.Count == 1, "closed-view-rejects-stale-file-activation");
                        Require(Toggle(), "search-command-reopens-escape"); await Until(() => root.IsSubmenuOpen && text.IsKeyboardFocused, "search-file-reopen-focus");
                        await Key(text, 0x1B); await Until(() => text.Text.Length == 0, "escape-clears-query");
                        await Key(text, 0x1B); await Until(() => !root.IsSubmenuOpen, "escape-closes-popup");
                        report["scans"] = scans; report["controlledAppDispatches"] = proxy.Launched.Count; report["controlledFileDispatches"] = files.Count;
                        await CaptureRetainedBar();
                        report["status"] = "passed";

                        async Task CaptureRetainedBar()
                        {
                            var commands = DispatchProxy.Create<ICommandService, SearchNavigationCommands>();
                            navigationHost = new HorizontalRegionHost { Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
                            navigationHost.Configure(new[] { "plan-b", "places" }, Array.Empty<string>(), Array.Empty<string>());
                            var context = new NavigationContext(catalog, commands, settings, null, () => navigationHost.ActualWidth);
                            var facade = new SettingsLiveReloadScenario.ApplicationFacade(app.Dispatcher);
                            navigation = new NavigationBarPresentation(navigationHost, context, facade, null, null, null);
                            panel.Children.Add(navigationHost);
                            var pinPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4) };
                            foreach (var item in pins)
                            {
                                var icon = new DrawingImage(new GeometryDrawing(Brushes.CornflowerBlue, new Pen(Brushes.White, 1),
                                    new RectangleGeometry(new Rect(0, 0, 14, 14), 2, 2)));
                                icon.Freeze();
                                item.Icon = icon;
                                pinPanel.Children.Add(new QuickLaunchButton { Settings = settings, InputCatalog = catalog, DataContext = item, Width = 40, Height = 40 });
                            }
                            panel.Children.Add(pinPanel);
                            await ComponentScenario.Present(window);
                            var roots = Descendants<MenuItem>(navigationHost).Where(item => item.IsVisible).ToArray();
                            Require(roots.Length == 2, "retirement-two-navigation-roots");
                            var placesRoot = roots.Single(item => Equals(item.Header, Common.Localization.DisplayString.sPlacesMenu));
                            var mainRoot = roots.Single(item => !ReferenceEquals(item, placesRoot));
                            Require(navigation.HasRoot(), "retirement-main-root-available");
                            await InputReady(mainRoot, "retirement-navigation-owned-ready");
                            Require(mainRoot.Focus() && mainRoot.IsKeyboardFocused, "retirement-navigation-keyboard-focus");
                            Require(navigation.Open(), "retirement-main-menu-opens");
                            await Until(() => mainRoot.IsSubmenuOpen && MenuCompositionScenario.Popup(mainRoot).IsOpen, "retirement-main-popup-present");
                            Require(navigation.Open(), "retirement-main-menu-closes");
                            await Until(() => !mainRoot.IsSubmenuOpen, "retirement-main-popup-closed");
                            Require(mainRoot.Focus(), "retirement-navigation-focus-restored");
                            await ComponentScenario.Present(window);
                            var navRows = await OwnedSurfaceCapture.Uia(window);
                            Require(navRows.Any(row => row.Name == "Plan B Windows" && !row.Offscreen) &&
                                navRows.Any(row => row.Name == Common.Localization.DisplayString.sPlacesMenu && !row.Offscreen), "retirement-navigation-visible-uia-names");
                            Require(AppNamePrivacyFixtures.FindLeaks(navRows.Select(row => row.Name + " " + row.Help)).Count == 0, "retirement-navigation-safe-uia");
                            Require(roots.All(root => root.IsMeasureValid && root.IsArrangeValid && root.ActualWidth + .5 >= root.DesiredSize.Width &&
                                root.ActualHeight + .5 >= root.DesiredSize.Height), "retirement-navigation-roots-fit");
                            report["retirement-menu"] = OwnedSurfaceCapture.Capture(window, navigationHost, output, "retirement-menu-" + scale + ".png", options);
                            var pinViews = pinPanel.Children.Cast<QuickLaunchButton>().ToArray();
                            Require(pinViews.Select(pin => pin.DataContext).SequenceEqual(new object[] { first, second }, ReferenceEqualityComparer.Instance),
                                "retirement-pin-exact-order");
                            var secondButton = (Button)pinViews[1].FindName("btn");
                            int previous = proxy.Launched.Count;
                            await Key(secondButton, 0x0D, establishFocus: true);
                            await Until(() => proxy.Launched.Count == previous + 1, "retirement-pin-keyboard-dispatch");
                            Require(ReferenceEquals(proxy.Launched.Last(), second), "retirement-pin-launches-exact-shortcut");
                            var pinRows = await OwnedSurfaceCapture.Uia(window);
                            var pinNames = pinViews.Select(pin => ((ApplicationInfo)pin.DataContext).AccessibleName).ToArray();
                            Require(pinNames.Distinct(StringComparer.Ordinal).Count() == pinViews.Length &&
                                pinNames.All(name => pinRows.Any(row => row.Name == name && row.Type == "ControlType.Button" && !row.Offscreen)) &&
                                pinRows.Any(row => row.Name == second.AccessibleName && row.Type == "ControlType.Button" && row.Focused && !row.Offscreen),
                                "retirement-each-pin-named-and-focused");
                            Require(AppNamePrivacyFixtures.FindLeaks(pinRows.Select(row => row.Name + " " + row.Help)).Count == 0, "retirement-pins-safe-uia");
                            Require(pinViews.All(pin => pin.IsMeasureValid && pin.IsArrangeValid && pin.ActualHeight >= pin.DesiredSize.Height &&
                                pin.ActualWidth >= pin.DesiredSize.Width), "retirement-pins-fit");
                            File.WriteAllText(Path.Combine(output, "retirement-menu-" + scale + ".uia.json"), JsonSerializer.Serialize(navRows));
                            File.WriteAllText(Path.Combine(output, "retirement-quick-launch-" + scale + ".uia.json"), JsonSerializer.Serialize(pinRows));
                            report["retirement-quick-launch"] = OwnedSurfaceCapture.Capture(window, pinPanel, output, "retirement-quick-launch-" + scale + ".png", options);
                        }

                        async Task Invoke(string id)
                        {
                            var button = (Button)view.FindName(id == "search-build-index" ? "btnBuildIndex" : "btnRefreshApps");
                            await InputReady(button, id + "-owned-ready");
                            var popup = MenuCompositionScenario.Popup(root); var source = (HwndSource)PresentationSource.FromVisual(popup.Child);
                            await Task.Run(() => {
                                var owner = AutomationElement.FromHandle(source.Handle);
                                var element = owner.FindFirst(TreeScope.Subtree, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
                                if (element?.Current.ProcessId != Environment.ProcessId) throw new InvalidOperationException("search-owned-uia-invoke");
                                ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                            }).WaitAsync(TimeSpan.FromSeconds(15));
                        }
                        async Task Capture(string name, MenuItem owner, params string[] labels)
                        {
                            await ComponentScenario.Present(window);
                            var values = await MenuCompositionScenario.Uia(window, owner);
                            Require(AppNamePrivacyFixtures.FindLeaks(values.Select(value => value.Name + " " + value.Help)).Count == 0, name + "-safe-uia");
                            Require(labels.All(label => values.Any(value => value.Name == label && !value.Offscreen)), name + "-current-visible-uia-rows");
                            Require(values.Any(value => value.Focused && !value.Offscreen), name + "-visible-keyboard-focus");
                            var popup = (FrameworkElement)MenuCompositionScenario.Popup(owner).Child;
                            await Until(() => PresentationSource.FromVisual(popup)?.RootVisual is UIElement visual && visual.Opacity >= .999,
                                "search-capture-popup-animation-settled");
                            await ComponentScenario.Present(window);
                            report["captureGeometry"] = SearchSurfaceGeometry.Observe(window, popup, (FrameworkElement)owner.Items[0]);
                            foreach (string label in labels)
                            {
                                var blocks = Descendants<TextBlock>(popup).Where(block => block.IsVisible && block.Text == label).ToArray();
                                Require(blocks.Length > 0 && blocks.All(block => RenderedAppearanceProbe.Text(block, popup).Fits), name + "-unclipped-visible-label-" + Array.IndexOf(labels, label));
                            }
                            File.WriteAllText(Path.Combine(output, name + "-" + scale + ".uia.json"), JsonSerializer.Serialize(values));
                            report[name] = OwnedSurfaceCapture.Capture(window, popup, output, name + "-" + scale + ".png", options);
                        }
                    }
                    catch (Exception error)
                    {
                        report["failure"] = SearchScenarioProtocol.Failure(stage, error, lastInputReason);
                        report["captureFailure"] = OwnedSurfaceCapture.CaptureFailure.PublicEvidence(error);
                        report["dispatchState"] = new { appLaunchCount = proxy.Launched.Count, fileLaunchCount = files.Count,
                            logicalOpen = view.IsOpen, appMode = view.IsAppMode, appRevision = session.Revision };
                    }
                    finally
                    {
                        initialHarvest.TrySetResult(Array.Empty<ApplicationInfo>());
                        if (session.IsRefreshing) { try { await session.EnsureAsync().WaitAsync(TimeSpan.FromSeconds(3)); } catch (Exception error) { CleanupFailure("search-held-harvest-settle", error); } }
                        // Application.Run returns after shutdown. Release dispatcher
                        // resources and subscriptions while the application is alive.
                        CloseOwnedUi();
                    }
                };
                app.Run(window);

                async Task Until(Func<bool> ready, string id)
                { stage = id; var end = DateTime.UtcNow.AddSeconds(15); while (!ready()) { if (DateTime.UtcNow >= end) throw new TimeoutException(id); await Task.Delay(20); } checks.Add(id); }
                string Readiness(FrameworkElement target)
                {
                    string reason = MenuCompositionScenario.InputReadiness(window, target);
                    lastInputReason = SearchScenarioProtocol.ReadinessReason(reason);
                    try
                    {
                        var body = (FrameworkElement)((MenuItem)view.FindName("PlanBSearchMenu")).Items[0];
                        report["inputGeometry"] = SearchSurfaceGeometry.Observe(window, target, body);
                    }
                    catch (Exception error) { report["inputGeometry"] = SearchScenarioProtocol.Failure("search-geometry-observation", error); }
                    // Diagnostics never substitute for admission. Recheck the
                    // unchanged predicate after observing geometry.
                    reason = MenuCompositionScenario.InputReadiness(window, target);
                    lastInputReason = SearchScenarioProtocol.ReadinessReason(reason);
                    report["inputReadiness"] = new { reason = lastInputReason, loaded = target.IsLoaded, visible = target.IsVisible,
                        enabled = target.IsEnabled, hasArea = target.ActualWidth > 0 && target.ActualHeight > 0,
                        presented = PresentationSource.FromVisual(target) is HwndSource, foreground = PhysicalInputFixture.IsForeground(window),
                        keyboardFocused = target.IsKeyboardFocused, keyboardFocusWithin = target.IsKeyboardFocusWithin };
                    return reason;
                }
                async Task InputReady(FrameworkElement target, string id)
                {
                    stage = id;
                    await SearchScenarioProtocol.WaitForInput(() => Readiness(target), _ => { });
                    Require(Readiness(target) == null, id);
                }
                async Task Key(FrameworkElement target, byte key, bool establishFocus = false)
                {
                    await InputReady(target, "search-owned-native-key-readiness");
                    if (establishFocus) Require(target.Focus(), "search-explicit-owned-key-target-focus");
                    Require(target.IsKeyboardFocused || target.IsKeyboardFocusWithin, "search-production-keyboard-focus-present");
                    Require(Readiness(target) == null && PhysicalInputFixture.IsForeground(window), "search-owned-key-readiness-after-focus");
                    IntPtr focus = GetFocus();
                    Require(focus != IntPtr.Zero && HostedDesktopNative.WindowProcessId(focus) == Environment.ProcessId, "search-native-keyboard-owner-confirmed");
                    Require(new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, (int)key }.All(value => (GetAsyncKeyState(value) & 0x8000) == 0), "search-native-keys-up");
                    try { keybd_event(key, 0, 0, UIntPtr.Zero); } finally { keybd_event(key, 0, 2, UIntPtr.Zero); }
                    await Task.Delay(40); Require((GetAsyncKeyState(key) & 0x8000) == 0, "search-native-key-released");
                }
            }
            catch (Exception error) { report["failure"] = SearchScenarioProtocol.Failure(stage, error, lastInputReason); report["captureFailure"] = OwnedSurfaceCapture.CaptureFailure.PublicEvidence(error); }
            finally
            {
                void Clean(string id, Action action) { try { action(); } catch (Exception error) { CleanupFailure(id, error); } }
                initialHarvest.TrySetResult(Array.Empty<ApplicationInfo>());
                CloseOwnedUi();
                Clean("search-input-remove", () => Directory.Delete(inputRoot, true));
                Clean("search-dpi-restore", () => { if (awareness != IntPtr.Zero) HostedDesktopNative.SetThreadDpiAwarenessContext(awareness); });
                if (Directory.Exists(ApplicationIdentity.Profile.LocalDirectory) || Directory.Exists(ApplicationIdentity.Profile.RoamingDirectory)) cleanup.Add("search-profile-created");
                if (cleanup.Count > 0) report["status"] = "failed";
                report["checks"] = checks; report["observations"] = observations; report["cleanupFailures"] = cleanup;
                report["limits"] = "Actual Search command, native keyboard, scoped UIA and physical crops with synthetic inventory/controlled launches; no installed apps, profile import, native app execution or guest-isolation claim.";
                File.WriteAllText(Path.Combine(output, "Search-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }
        private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
        { if (node is T value) yield return value; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(node, i))) yield return child; }
    }
    public class SearchScenarioCatalog : DispatchProxy
    {
        internal CategoryList Categories = new(); internal readonly List<ApplicationInfo> Launched = new();
        protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
        {
            "get_CategoryList" => Categories, "get_QuickLaunch" => Categories.GetSpecialCategory(AppCategoryType.QuickLaunch), "LaunchProgram" => Launch((ApplicationInfo)args[0]),
            _ => throw new InvalidOperationException("Unexpected synthetic Search catalog operation")
        };
        private object Launch(ApplicationInfo app) { Launched.Add(app); return null; }
    }
    public class SearchNavigationCommands : DispatchProxy
    {
        protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
        {
            "get_Commands" => new[] { new PlanBDesktop.Commands.AboutPlanBCommandInfo() },
            _ => throw new InvalidOperationException("Unexpected synthetic navigation command")
        };
    }
    public class SearchScenarioHost : DispatchProxy
    {
        internal Func<IntPtr> Handle;
        protected override object Invoke(MethodInfo method, object[] args) => method.Name == "GetHandle" ? Handle() :
            throw new InvalidOperationException("Unexpected synthetic Search bar operation");
    }
}
