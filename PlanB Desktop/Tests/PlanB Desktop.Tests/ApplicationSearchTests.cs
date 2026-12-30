// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.MenuBarExtensions;
using PlanBDesktop.Tests.Fixtures;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class ApplicationSearchTests
    {
        private static IAppGrabber Catalog(out SearchCatalog proxy)
        {
            var value = DispatchProxy.Create<IAppGrabber, SearchCatalog>(); proxy = (SearchCatalog)(object)value;
            proxy.Categories = new CategoryList(); return value;
        }
        private static ApplicationInfo App(string path, string target = "Code.exe") => new() { Path = path, Target = target, Name = "Budget-private-2026.xlsx" };
        private static async Task Settle(params ApplicationInfo[] apps)
        {
            foreach (var app in apps) { _ = app.DisplayName; await CatalogApplicationNames.For(app).Pending; }
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        private static ResourceDictionary Resources() => new() { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") };
        [Theory]
        [InlineData(false)] [InlineData(true)]
        public Task InitialFailureSettlesAcrossViewsTypingAndReopenUntilExplicitRecovery(bool asynchronous) => MenuSourcesTests.OnSta(async () =>
        {
            var catalog = Catalog(out var proxy); var app = App("one.lnk"); int scans = 0; bool recover = false;
            var failed = new TaskCompletionSource<IReadOnlyList<ApplicationInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var boundedRetry = new TaskCompletionSource<IReadOnlyList<ApplicationInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher, _ => {
                scans++;
                if (recover) return Task.FromResult<IReadOnlyList<ApplicationInfo>>(new[] { app });
                // A broken implementation may retry once, but cannot recurse or
                // spin indefinitely before the counter assertion detects it.
                if (scans > 1) return boundedRetry.Task;
                if (asynchronous) return failed.Task;
                throw new IOException("synthetic initial failure");
            });
            using var index = new DesktopSearchIndex(Path.Combine(Path.GetTempPath(), "no-index-" + Guid.NewGuid()));
            var one = new Search(null, index, session, resources: Resources());
            var two = new Search(null, index, session, resources: Resources());
            var pending = new List<Task>();
            try
            {
                ((ComboBox)one.FindName("searchMode")).SelectedIndex = 1;
                ((ComboBox)two.FindName("searchMode")).SelectedIndex = 1;
                pending.Add(one.BeginSearchAsync()); pending.Add(two.BeginSearchAsync());
                if (asynchronous)
                {
                    Assert.Equal(DisplayString.sDesktopSearch_AppSearching, ((TextBlock)one.FindName("searchStatus")).Text);
                    failed.SetException(new IOException("synthetic delayed failure"));
                }
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(1, scans);
                await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(3));
                Assert.True(session.RefreshFailed); Assert.False(session.HasSnapshot); Assert.False(session.IsRefreshing);
                foreach (var view in new[] { one, two })
                {
                    ((TextBox)view.FindName("searchStr")).Text = "Code"; await view.RefreshResultsAsync();
                    Assert.Empty(((ListView)view.FindName("lstSearchResults")).Items.Cast<object>());
                    Assert.Equal(DisplayString.sDesktopSearch_AppUnavailable, ((TextBlock)view.FindName("searchStatus")).Text);
                }
                one.CloseSearch(); await one.BeginSearchAsync(); await two.RefreshResultsAsync();
                Assert.Equal(1, scans);
                recover = true; await session.RefreshAsync(); await Settle(app);
                foreach (var view in new[] { one, two })
                {
                    await view.RefreshResultsAsync();
                    Assert.Same(app, Assert.IsType<SearchEntry>(Assert.Single(((ListView)view.FindName("lstSearchResults")).Items.Cast<object>())).App);
                }
                Assert.Equal(2, scans); Assert.False(session.RefreshFailed);
            }
            finally
            {
                one.Stop(); two.Stop(); session.Dispose();
                failed.TrySetResult(Array.Empty<ApplicationInfo>()); boundedRetry.TrySetResult(Array.Empty<ApplicationInfo>());
                await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(3));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
        });
        [Fact]
        public Task LoadingEmptyAndUnavailableMessagesFollowTheSelectedProvider() => MenuSourcesTests.OnSta(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "planb-search-states-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "oracle.txt"), "");
            var catalog = Catalog(out var proxy);
            var appsReady = new TaskCompletionSource<IReadOnlyList<ApplicationInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher, _ => appsReady.Task);
            using var index = new DesktopSearchIndex(root);
            var filesReady = new TaskCompletionSource<DesktopSearchPage>(TaskCreationOptions.RunContinuationsAsynchronously); bool fileUnavailable = false;
            var view = new Search(null, index, session, (_, _, _) => fileUnavailable ? throw new DllNotFoundException("synthetic") : filesReady.Task, resources: Resources());
            Task pending = Task.CompletedTask;
            string Status() => ((TextBlock)view.FindName("searchStatus")).Text;
            try
            {
                ((ComboBox)view.FindName("searchMode")).SelectedIndex = 1; pending = view.BeginSearchAsync();
                Assert.Equal(DisplayString.sDesktopSearch_AppSearching, Status());
                appsReady.SetResult(Array.Empty<ApplicationInfo>()); await pending; await view.RefreshResultsAsync();
                Assert.Equal(DisplayString.sDesktopSearch_AppNoMatches, Status());
                await index.BuildAsync(); ((ComboBox)view.FindName("searchMode")).SelectedIndex = 0;
                ((TextBox)view.FindName("searchStr")).Text = "absent"; pending = view.RefreshResultsAsync();
                Assert.Equal(DisplayString.sDesktopSearch_Searching, Status());
                filesReady.SetResult(new DesktopSearchPage(Array.Empty<DesktopSearchMatch>(), false)); await pending; await view.RefreshResultsAsync();
                Assert.Equal(DisplayString.sDesktopSearch_NoMatches, Status());
                fileUnavailable = true; await view.RefreshResultsAsync(); Assert.Equal(DisplayString.sDesktopSearch_Unavailable, Status());
                ((ComboBox)view.FindName("searchMode")).SelectedIndex = 1; await view.RefreshResultsAsync();
                Assert.Equal(DisplayString.sDesktopSearch_AppNoMatches, Status());
            }
            finally
            {
                view.Stop(); appsReady.TrySetResult(Array.Empty<ApplicationInfo>()); filesReady.TrySetResult(new DesktopSearchPage(Array.Empty<DesktopSearchMatch>(), false));
                await pending; Directory.Delete(root, true);
            }
        });
        [Theory]
        [InlineData("en_US")] [InlineData("it_IT")]
        public void AppStatesHaveDedicatedLocalizedMessages(string locale)
        {
            var language = locale == "it_IT" ? Language.it_IT : Language.en_US;
            foreach (string state in new[] { "AppSearching", "AppNoMatches", "AppUnavailable" }) Assert.False(string.IsNullOrWhiteSpace(language["sDesktopSearch_" + state]));
            Assert.NotEqual(Language.en_US["sDesktopSearch_Searching"], language["sDesktopSearch_AppSearching"]);
            Assert.NotEqual(Language.en_US["sDesktopSearch_NoMatches"], language["sDesktopSearch_AppNoMatches"]);
            Assert.NotEqual(Language.en_US["sDesktopSearch_Unavailable"], language["sDesktopSearch_AppUnavailable"]);
        }
        [Fact]
        public Task RoutingSelectsOnlyOneOfTwoLoadedActiveControls() => MenuSourcesTests.OnSta(async () =>
        {
            var catalog = Catalog(out var proxy);
            using var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher, _ => Task.FromResult<IReadOnlyList<ApplicationInfo>>(Array.Empty<ApplicationInfo>()));
            using var index = new DesktopSearchIndex(Path.Combine(Path.GetTempPath(), "no-index-" + Guid.NewGuid()));
            var one = new Search(null, index, session, resources: Resources()); var two = new Search(null, index, session, resources: Resources());
            var panel = new StackPanel(); panel.Children.Add(one); panel.Children.Add(two);
            using var presentation = new SearchPresentationSource { RootVisual = panel };
            try
            {
                panel.Measure(new Size(580, 100)); panel.Arrange(new Rect(0, 0, 580, 100));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(one.IsLoaded && two.IsLoaded);
                ((ComboBox)one.FindName("searchMode")).SelectedIndex = 1; ((ComboBox)two.FindName("searchMode")).SelectedIndex = 1;
                await one.BeginSearchAsync(); await two.BeginSearchAsync(); Assert.True(one.IsOpen && two.IsOpen);
                var views = new[] { one, two }; int screenQueries = 0;
                Assert.Same(one, SearchMenuBarExtension.SelectSearchView(views, false, _ => { screenQueries++; return true; }));
                Assert.Equal(0, screenQueries);
                Assert.Same(two, SearchMenuBarExtension.SelectSearchView(views, true, view => ReferenceEquals(view, two)));
                Assert.Null(SearchMenuBarExtension.SelectSearchView(views, true, _ => false));
                Assert.Null(SearchMenuBarExtension.SelectSearchView(Array.Empty<Search>(), false, _ => throw new InvalidOperationException()));
                // This covers routing over loaded, logically open controls without
                // opening an unguarded HWND. The physical fixture executes the
                // actual command with both controls loaded and visible.
            }
            finally { one.Stop(); two.Stop(); }
        });
        [Fact]
        public Task PreparationFailureCannotReplaceAcceptedInventoryOrPoisonLaterNameChanges() => MenuSourcesTests.OnSta(async () =>
        {
            var catalog = Catalog(out var proxy); var good = App("good.lnk"); var rejected = App("rejected.lnk", "firefox.exe");
            IReadOnlyList<ApplicationInfo> source = new[] { good };
            using var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher, _ => Task.FromResult(source));
            await session.EnsureAsync(); await Settle(good); long revision = session.Revision;
            System.ComponentModel.PropertyChangedEventHandler refuse = (_, e) => { if (e.PropertyName == nameof(ApplicationInfo.DisplayName)) throw new InvalidOperationException("synthetic preparation failure"); };
            rejected.PropertyChanged += refuse;
            try
            {
                source = new[] { rejected }; await session.RefreshAsync();
                Assert.True(session.RefreshFailed); Assert.Equal(revision, session.Revision);
                Assert.Same(good, Assert.Single(session.Search("Code", 50))); Assert.Empty(session.Search("Firefox", 50));
                // Release the fault before firing a later event: a broken
                // implementation publishes the wrong inventory, without crashing
                // this red regression through a dispatcher exception.
                rejected.PropertyChanged -= refuse;
                CatalogApplicationNames.ReloadAliases(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" }));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Same(good, Assert.Single(session.Search("Editor", 50))); Assert.Empty(session.Search("Firefox", 50));
                Assert.Equal(2, session.HarvestCount); Assert.True(session.RefreshFailed);
            }
            finally { rejected.PropertyChanged -= refuse; CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty); }
        });
        [Fact]
        public Task ProductionHarvesterReadsOnlyInjectedOwnedRootsAndRegisteredDescriptorsOnSta() => MenuSourcesTests.OnSta(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "planb-harvest-owned-" + Guid.NewGuid().ToString("N"));
            string user = Path.Combine(root, "User"), common = Path.Combine(root, "Common"); Directory.CreateDirectory(user); Directory.CreateDirectory(common);
            string first = Path.Combine(user, "one.lnk"), second = Path.Combine(common, "two.lnk");
            SearchBehaviorBaselineTests.Shortcut(first, "--profile=one", Path.Combine(root, "one.ico"));
            SearchBehaviorBaselineTests.Shortcut(second, "--profile=two", Path.Combine(root, "two.ico"));
            var hashes = new[] { first, second }.Select(path => SHA256.HashData(File.ReadAllBytes(path))).ToArray();
            var catalog = Catalog(out var proxy); int owner = Environment.CurrentManagedThreadId, registeredReads = 0;
            var package = App("appx:Example.Suite_abc!Draw", "Example.Suite_abc!Draw"); package.AllowRunAsAdmin = true;
            using var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher, token => ApplicationSearchSession.HarvestOnSta(() =>
                AppGrabberService.HarvestApplications(new[] { user, common }, () => {
                    Assert.NotEqual(owner, Environment.CurrentManagedThreadId); Assert.Equal(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
                    registeredReads++; return new[] { package };
                }, token), token));
            try
            {
                CatalogApplicationNames.ReloadAliases(new AppNameAliases(aumids: new Dictionary<string, string> { [package.Target] = "制作" }));
                await session.EnsureAsync();
                var apps = session.Search("", 50); Assert.Equal(3, apps.Count);
                Assert.Equal(new[] { first, second, package.Path }.OrderBy(path => path), apps.Select(app => app.Path).OrderBy(path => path));
                Assert.All(apps.Where(app => !app.IsStoreApp), app => Assert.Equal(@"C:\Synthetic\Code.exe", app.Target));
                Assert.Same(package, Assert.Single(session.Search("制作", 50))); Assert.Equal(1, registeredReads);
                await Settle(apps.ToArray());
                for (int i = 0; i < 10; i++) Assert.Equal(2, session.Search("Code", 50).Count);
                Assert.Equal(1, registeredReads); Assert.Equal(1, session.HarvestCount);
                for (int i = 0; i < 2; i++) Assert.Equal(hashes[i], SHA256.HashData(File.ReadAllBytes(new[] { first, second }[i])));
            }
            finally { CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty); Directory.Delete(root, true); }
        });
        [Fact]
        public Task ConcurrentRefreshesShareOneHarvestAndCallerCancellationDoesNotCancelAnotherView() => MenuSourcesTests.OnSta(async () =>
        {
            var catalog = Catalog(out var proxy);
            var gate = new TaskCompletionSource<IReadOnlyList<ApplicationInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher, _ => gate.Task);
            using var caller = new CancellationTokenSource();
            var first = session.EnsureAsync(caller.Token); var second = session.EnsureAsync();
            caller.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            Assert.Equal(1, session.HarvestCount);
            var app = App("one.lnk"); gate.SetResult(new[] { app }); await second; await Settle(app);
            Assert.Same(app, Assert.Single(session.Search("Code", 50))); Assert.True(session.HasSnapshot);
            long preparations = session.PreparationCount; int notifications = 0;
            app.PropertyChanged += (_, _) => notifications++;
            for (int i = 0; i < 20; i++) Assert.Same(app, Assert.Single(session.Search("Code", 50)));
            Assert.Equal(preparations, session.PreparationCount); Assert.Equal(1, session.HarvestCount); Assert.Equal(0, notifications);
        });
        [Fact]
        public Task RefreshFailureKeepsLastGoodGenerationAndAliasesRefreshWithoutAnotherHarvest() => MenuSourcesTests.OnSta(async () =>
        {
            var catalog = Catalog(out var proxy); var first = App("one.lnk"); var second = App("two.lnk");
            var pins = proxy.Categories.GetSpecialCategory(AppCategoryType.QuickLaunch); pins.Add(first); pins.Add(second);
            bool fail = false;
            using var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher,
                _ => fail ? Task.FromException<IReadOnlyList<ApplicationInfo>>(new IOException("synthetic failure")) : Task.FromResult<IReadOnlyList<ApplicationInfo>>(new[] { first, second }));
            await session.EnsureAsync(); await Settle(first, second);
            Assert.True(LauncherSearchOracle.ProfilesMatch(session.Search("Code", 50), first, second, item => session.Caption((ApplicationInfo)item)));
            long good = session.Revision; fail = true; await session.RefreshAsync();
            Assert.True(session.RefreshFailed); Assert.Equal(good, session.Revision); Assert.Equal(2, session.HarvestCount);
            Assert.True(session.TryLaunch(second, good)); Assert.Same(second, Assert.Single(proxy.Launched));
            try
            {
                CatalogApplicationNames.ReloadAliases(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" }));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Empty(session.Search("Code", 50)); Assert.Same(second, Assert.Single(session.Search("Editor (2)", 1)));
                Assert.Equal(2, session.HarvestCount); Assert.False(session.TryLaunch(second, good));
                long aliasRevision = session.Revision; second.Target = "firefox.exe";
                Assert.False(session.TryLaunch(second, aliasRevision));
                second.Target = "Code.exe"; fail = false; await session.RefreshAsync();
                Assert.False(session.RefreshFailed); Assert.Equal(3, session.HarvestCount);
                Assert.Same(second, Assert.Single(session.Search("Editor (2)", 1)));
            }
            finally { CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty); }
        });
        [Fact]
        public Task DisposedSessionRejectsLateHarvestPublicationAndActivation() => MenuSourcesTests.OnSta(async () =>
        {
            var catalog = Catalog(out var proxy); var app = App("one.lnk");
            var gate = new TaskCompletionSource<IReadOnlyList<ApplicationInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher, _ => gate.Task);
            var pending = session.EnsureAsync(); session.Dispose(); gate.SetResult(new[] { app });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.False(session.HasSnapshot); Assert.Empty(session.Search("", 50)); Assert.False(session.TryLaunch(app, session.Revision)); Assert.Empty(proxy.Launched);
            long preparations = session.PreparationCount;
            CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(preparations, session.PreparationCount); Assert.False(session.HasSnapshot);
        });
        [Fact]
        public Task HarvestAdapterUsesDedicatedStaAndPropagatesFailureAndCancellation() => MenuSourcesTests.OnSta(async () =>
        {
            int owner = Environment.CurrentManagedThreadId;
            var result = await ApplicationSearchSession.HarvestOnSta(() => {
                Assert.NotEqual(owner, Environment.CurrentManagedThreadId); Assert.Equal(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
                return Array.Empty<ApplicationInfo>();
            }, CancellationToken.None);
            Assert.Empty(result);
            await Assert.ThrowsAsync<IOException>(() => ApplicationSearchSession.HarvestOnSta(() => throw new IOException("synthetic"), CancellationToken.None));
            using var canceled = new CancellationTokenSource(); canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ApplicationSearchSession.HarvestOnSta(() => throw new InvalidOperationException("must not scan"), canceled.Token));
        });
        [Fact]
        public Task AppViewsShareSnapshotWithUnbuiltFileIndexAndRejectRowsAfterModeSwitchOrClose() => MenuSourcesTests.OnSta(async () =>
        {
            var catalog = Catalog(out var proxy); var first = App("one.lnk"); var second = App("two.lnk");
            var pins = proxy.Categories.GetSpecialCategory(AppCategoryType.QuickLaunch); pins.Add(first); pins.Add(second);
            using var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher,
                _ => Task.FromResult<IReadOnlyList<ApplicationInfo>>(new[] { first, second }));
            using var index = new DesktopSearchIndex(Path.Combine(Path.GetTempPath(), "no-file-index-" + Guid.NewGuid()));
            Search View() => new Search(null, index, session,
                (_, _, _) => throw new DllNotFoundException("synthetic missing libffssw"),
                _ => throw new InvalidOperationException("must not launch files"), resources: new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
            var one = View(); var two = View();
            try
            {
                Assert.False(one.IsAppMode); await one.BeginSearchAsync();
                Assert.False(((TextBox)one.FindName("searchStr")).IsEnabled);
                ((ComboBox)one.FindName("searchMode")).SelectedIndex = 1;
                ((ComboBox)two.FindName("searchMode")).SelectedIndex = 1; await two.BeginSearchAsync();
                await Settle(first, second); await one.RefreshResultsAsync(); await two.RefreshResultsAsync();
                Assert.Equal(1, session.HarvestCount); Assert.False(index.IsBuilt);
                var listOne = (ListView)one.FindName("lstSearchResults"); var listTwo = (ListView)two.FindName("lstSearchResults");
                Assert.Equal(new[] { "Code (1)", "Code (2)" }, listOne.Items.Cast<SearchEntry>().Select(item => item.Name));
                object staleNameOne = listOne.Items[0], staleNameTwo = listTwo.Items[1];
                try
                {
                    CatalogApplicationNames.ReloadAliases(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" }));
                    await Settle(first, second); await one.RefreshResultsAsync(); await two.RefreshResultsAsync();
                    Assert.Equal(new[] { "Editor (1)", "Editor (2)" }, listOne.Items.Cast<SearchEntry>().Select(item => item.Name));
                    one.ActivateResult(staleNameOne); two.ActivateResult(staleNameTwo); Assert.Empty(proxy.Launched);
                }
                finally { CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty); }
                await Settle(first, second); await one.RefreshResultsAsync(); await two.RefreshResultsAsync();
                object staleMode = listOne.Items[0], staleClosed = listTwo.Items[1];
                ((ComboBox)one.FindName("searchMode")).SelectedIndex = 0; one.ActivateResult(staleMode);
                two.CloseSearch(); two.ActivateResult(staleClosed); Assert.Empty(proxy.Launched);
                await two.BeginSearchAsync(); await two.RefreshResultsAsync();
                two.ActivateResult(((ListView)two.FindName("lstSearchResults")).Items[1]);
                Assert.Same(second, Assert.Single(proxy.Launched));
                one.ActivateResult(staleMode); two.ActivateResult(staleClosed); Assert.Single(proxy.Launched);
            }
            finally { one.Stop(); two.Stop(); }
        });
        [Fact]
        public Task LateFileQueryCannotReplaceAppResultsAndClosedFileRowsCannotActivate() => MenuSourcesTests.OnSta(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "planb-search-stale-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            string path = Path.Combine(root, "oracle.txt"); File.WriteAllText(path, "");
            var catalog = Catalog(out var proxy); var app = App("one.lnk");
            using var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher, _ => Task.FromResult<IReadOnlyList<ApplicationInfo>>(new[] { app }));
            using var index = new DesktopSearchIndex(root);
            var held = new TaskCompletionSource<DesktopSearchPage>(TaskCreationOptions.RunContinuationsAsynchronously);
            var page = new DesktopSearchPage(new[] { new DesktopSearchMatch("oracle.txt", path) }, false);
            bool hold = true; var launched = new List<string>();
            var view = new Search(null, index, session, (_, _, _) => hold ? held.Task : Task.FromResult(page),
                p => { launched.Add(p); return true; }, resources: new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
            try
            {
                await index.BuildAsync(); await view.BeginSearchAsync();
                ((TextBox)view.FindName("searchStr")).Text = "oracle";
                Task pending = view.RefreshResultsAsync();
                ((ComboBox)view.FindName("searchMode")).SelectedIndex = 1;
                ((TextBox)view.FindName("searchStr")).Text = "Code"; await view.RefreshResultsAsync();
                held.SetResult(page); await pending; await Settle(app); await view.RefreshResultsAsync();
                var list = (ListView)view.FindName("lstSearchResults"); Assert.Same(app, Assert.IsType<SearchEntry>(Assert.Single(list.Items.Cast<object>())).App);
                hold = false; ((ComboBox)view.FindName("searchMode")).SelectedIndex = 0;
                await view.RefreshResultsAsync(); object stale = Assert.Single(list.Items.Cast<object>());
                view.CloseSearch(); view.ActivateResult(stale); Assert.Empty(launched);
                await view.BeginSearchAsync(); view.ActivateResult(Assert.Single(list.Items.Cast<object>())); Assert.Equal(new[] { path }, launched);
            }
            finally { held.TrySetResult(page); view.Stop(); Directory.Delete(root, true); }
        });
    }
    internal sealed class SearchPresentationSource : PresentationSource, IDisposable
    {
        private Visual root; private bool disposed;
        internal SearchPresentationSource() => AddSource();
        public override Visual RootVisual { get => root; set { if (ReferenceEquals(root, value)) return; var old = root; root = value; RootChanged(old, value); } }
        public override bool IsDisposed => disposed;
        protected override CompositionTarget GetCompositionTargetCore() => null;
        public void Dispose() { if (disposed) return; RootVisual = null; RemoveSource(); disposed = true; }
    }
    public class SearchCatalog : DispatchProxy
    {
        internal CategoryList Categories;
        internal readonly List<ApplicationInfo> Launched = new();
        protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
        {
            "get_CategoryList" => Categories,
            "get_QuickLaunch" => Categories.GetSpecialCategory(AppCategoryType.QuickLaunch),
            "LaunchProgram" => Launch((ApplicationInfo)args[0]),
            _ => throw new InvalidOperationException("Unexpected synthetic catalog operation: " + method.Name)
        };
        private object Launch(ApplicationInfo app) { Launched.Add(app); return null; }
    }
}
