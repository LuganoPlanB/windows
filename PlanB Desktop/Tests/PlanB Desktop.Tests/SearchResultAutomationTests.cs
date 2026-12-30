// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.MenuBarExtensions;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public class SearchResultAutomationTests
    {
        private static ResourceDictionary Resources()
        {
            _ = System.IO.Packaging.PackUriHelper.Create(new Uri("http://planb.synthetic.invalid/"));
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(System.Windows.Application).TypeHandle);
            return new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") };
        }
        [Theory]
        [InlineData(false)] [InlineData(true)]
        public Task InvokeKeepsOwnerLeaseThroughFrameworkPreviewAndDeferredClick(bool file) => MenuSourcesTests.OnSta(async () =>
        {
            var resources = Resources();
            string root = Path.Combine(Path.GetTempPath(), "planb-row-invoke-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            string path = Path.Combine(root, "oracle.txt"); File.WriteAllText(path, "");
            var catalog = DispatchProxy.Create<IAppGrabber, SearchCatalog>(); var proxy = (SearchCatalog)(object)catalog; proxy.Categories = new CategoryList();
            var app = new ApplicationInfo { Path = @"C:\Synthetic\one.lnk", Target = "Code.exe" };
            using var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher, _ => Task.FromResult<IReadOnlyList<ApplicationInfo>>(new[] { app }));
            using var index = new DesktopSearchIndex(root);
            var files = new List<string>();
            var page = new DesktopSearchPage(new[] { new DesktopSearchMatch("oracle.txt", path) }, false);
            var view = new Search(null, index, session, (_, _, _) => Task.FromResult(page), p => { files.Add(p); return true; },
                () => throw new InvalidOperationException("synthetic unexpected file failure"), resources);
            // Do not realize Search's deferred item template: its default row
            // constructor resolves StaticResource before acquiring an ancestor
            // in a headless test without Application.Resources. Use the actual
            // row's existing resource-injection constructor, then bind it to a
            // real current Entry and owner callback from the unchanged view.
            using var presentation = new SearchPresentationSource();
            try
            {
                if (file) { await index.BuildAsync(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); }
                else ((ComboBox)view.FindName("searchMode")).SelectedIndex = 1;
                await view.BeginSearchAsync();
                if (!file) { _ = app.DisplayName; await CatalogApplicationNames.For(app).Pending; await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); }
                ((TextBox)view.FindName("searchStr")).Text = file ? "oracle" : "Code"; await view.RefreshResultsAsync();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                await view.RefreshResultsAsync(); // Capture the current lease after queued index/name notifications.
                var list = (ListView)view.FindName("lstSearchResults"); object entry = Assert.Single(list.Items.Cast<object>());
                var result = new SearchResult(_ => throw new InvalidOperationException("unexpected legacy launch"),
                    () => throw new InvalidOperationException("unexpected legacy failure"), Resources()) { DataContext = entry };
                result.SetBinding(SearchResult.ActivationProperty, new Binding(nameof(Search.ActivateResult)) { Source = view });
                presentation.RootVisual = result;
                result.Measure(new Size(460, 100)); result.Arrange(new Rect(0, 0, 460, 100)); result.UpdateLayout();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var row = Assert.IsType<MenuItem>(result.Content);
                BindingOperations.GetBindingExpression(result, SearchResult.ActivationProperty)?.UpdateTarget();
                BindingOperations.GetBindingExpression(row, MenuItem.CommandParameterProperty)?.UpdateTarget();
                Assert.Same(entry, row.CommandParameter); Assert.Same(view.ActivateResult, result.Activation);
                Assert.True(row.IsLoaded && row.IsVisible && row.IsEnabled); Assert.Same(presentation, PresentationSource.FromVisual(row));
                Assert.True(view.IsOpen); Assert.Same(entry, Assert.Single(list.Items.Cast<object>()));
                Action<object> savedActivation = result.Activation;
                var peer = UIElementAutomationPeer.CreatePeerForElement(row);
                var invoke = Assert.IsAssignableFrom<IInvokeProvider>(peer.GetPattern(PatternInterface.Invoke));
                var preview = Assert.IsType<RoutedEvent>(typeof(MenuItem).GetField("PreviewClickEvent", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null));
                Assert.Equal("PreviewClick", preview.Name);
                int previews = 0, clicks = 0;
                // This models MenuBase.OnMenuItemPreviewClick's verified close
                // branch without opening a visible native popup. The actual row,
                // automation provider, PreviewClick and deferred Click are WPF.
                RoutedEventHandler closeMenu = (_, _) => { previews++; if (!row.StaysOpenOnClick) view.CloseSearch(); };
                row.AddHandler(preview, closeMenu, true); row.Click += (_, _) => clicks++;
                invoke.Invoke(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                int Count() => file ? files.Count : proxy.Launched.Count;
                Assert.True(Count() == 1 && !view.IsOpen, "search-uia-leaf-dispatch-once:count=" + Count() + ";open=" + view.IsOpen);
                Assert.Equal(1, previews); Assert.Equal(1, clicks);
                if (file) Assert.Equal(path, Assert.Single(files)); else Assert.Same(app, Assert.Single(proxy.Launched));
                row.RemoveHandler(preview, closeMenu);
                await view.BeginSearchAsync(); await view.RefreshResultsAsync(); Assert.True(view.IsOpen);
                savedActivation(entry); Assert.Equal(1, Count()); Assert.True(view.IsOpen);
                Assert.True(row.IsLoaded && row.IsVisible); Assert.Same(entry, row.CommandParameter);
                try { invoke.Invoke(); } catch (ElementNotAvailableException) { } catch (ElementNotEnabledException) { }
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(1, Count()); Assert.True(view.IsOpen); // Old provider cannot dispatch or close a new lease.
            }
            finally { view.Stop(); presentation.RootVisual = null; Directory.Delete(root, true); }
        });
        [Fact]
        public Task OwnerCallbackControlsMenuLifetimeWhileLegacyFallbackKeepsDefault() => MenuSourcesTests.OnSta(async () =>
        {
            int actions = 0, files = 0;
            var result = new SearchResult(_ => { files++; return true; }, () => throw new InvalidOperationException(), Resources())
                { DataContext = new DesktopSearchMatch("oracle.txt", @"C:\Synthetic\oracle.txt") };
            var row = Assert.IsType<MenuItem>(result.Content); Assert.False(row.StaysOpenOnClick);
            result.Activation = _ => actions++; Assert.True(row.StaysOpenOnClick);
            result.Measure(new Size(400, 100)); result.Arrange(new Rect(0, 0, 400, 100)); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            BindingOperations.GetBindingExpression(row, MenuItem.CommandParameterProperty)?.UpdateTarget();
            row.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, row)); Assert.Equal(1, actions); Assert.Equal(0, files);
            result.Activation = null; Assert.False(row.StaysOpenOnClick);
            row.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, row)); Assert.Equal(1, actions); Assert.Equal(1, files);
        });
    }
}
