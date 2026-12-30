// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PlanBDesktop.Tests.Fixtures;

namespace PlanBDesktop.Testing
{
    internal static partial class SearchBaselineProgram
    {
        private static object FirstOpen(string binaries, object settings, IList original)
        {
            if (sessionType != null) return UnifiedFirstOpen(binaries, settings, original);
            var application = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
            var grabber = app.Assembly;
            var catalogType = grabber.GetType("PlanBDesktop.AppGrabber.IAppGrabber", true);
            var categories = Activator.CreateInstance(grabber.GetType("PlanBDesktop.AppGrabber.CategoryList", true), new object[] { false });
            var categoryType = grabber.GetType("PlanBDesktop.AppGrabber.AppCategoryType", true);
            var pins = categories.GetType().GetMethod("GetSpecialCategory").Invoke(categories, new[] { Enum.Parse(categoryType, "QuickLaunch") });
            var source = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(app));
            var icon = new DrawingImage(); icon.Freeze();
            foreach (object item in original)
            {
                object clone = Activator.CreateInstance(app);
                foreach (string field in new[] { "Path", "Target", "Name" }) Set(clone, field, Get(item, field));
                Set(clone, "Icon", icon);
                if (source.Count < 10) pins.GetType().GetMethod("Add", new[] { app }).Invoke(pins, new[] { clone });
                source.Add(clone);
            }
            object provider = DispatchProxy.Create(catalogType, typeof(BaselineCatalogProxy));
            var proxy = (BaselineCatalogProxy)provider;
            proxy.Categories = categories; proxy.Pins = pins; proxy.Apps = source;
            var menuType = Assembly.LoadFrom(System.IO.Path.Combine(binaries, "PlanBDesktop.MenuBar.dll")).GetType("PlanBDesktop.MenuBar.ProgramsMenu", true);
            FrameworkElement menu = null;
            using var presentation = new DetachedPresentationSource();
            object cold = null, refresh = null;
            var checks = new List<string>();
            try
            {
                cold = Measure(() => {
                    menu = (FrameworkElement)Activator.CreateInstance(menuType);
                    Set(menu, "AppGrabber", provider); Set(menu, "ViewSettings", settings);
                    presentation.RootVisual = menu;
                    Layout(menu);
                    Until(() => menu.IsLoaded, "detached-menu-did-not-load");
                    menuType.GetMethod("FocusSearchBox").Invoke(menu, null);
                    Until(() => !(bool)menuType.GetField("_isFetchingSearchCache", Instance).GetValue(menu), "first-open-refresh-timeout");
                });
                if (proxy.Scans != 1 || !ReferenceEquals(menuType.GetField("_searchAppsCache", Instance).GetValue(menu), source))
                    throw new InvalidOperationException("first-open-provider-snapshot");
                checks.Add("actual-programs-first-open-refresh");
                var input = (TextBox)menu.FindName("txtProgramsSearch");
                var results = (ItemsControl)menu.FindName("searchResultsList");
                input.Text = "Code (2)"; Drain();
                if (results.Items.Count != 1 || !ReferenceEquals(results.Items[0], source[1]) || (string)Get(results.Items[0], "AccessibleName") != "Code (2)")
                    throw new InvalidOperationException("ordinal-query-keeps-current-profile-peer");
                checks.Add("ordinal-query-keeps-current-profile-peer");
                // Invoke the production click handler with the exact current model;
                // hosted LauncherNames separately requires actual visible realized rows.
                var row = new MenuItem { DataContext = results.Items[0] };
                menuType.GetMethod("programsMenu_Open", Instance).Invoke(menu, new object[] { row, new RoutedEventArgs(MenuItem.ClickEvent, row) });
                if (!LauncherSearchOracle.DispatchMatches(proxy.Launched, new[] { source[1] }))
                    throw new InvalidOperationException("production-menu-dispatch-keeps-action-reference");
                checks.Add("production-menu-dispatch-keeps-action-reference");
                input.Text = "No such application"; Drain();
                if (results.Items.Count != 0) throw new InvalidOperationException("empty-search-removes-cached-peers");
                checks.Add("empty-search-removes-cached-peers");
                input.Clear();
                SettleNames(source);
                refresh = Measure(() => {
                    menuType.GetMethod("FocusSearchBox").Invoke(menu, null);
                    Until(() => !(bool)menuType.GetField("_isFetchingSearchCache", Instance).GetValue(menu), "reopen-refresh-timeout");
                });
                if (proxy.Scans != 2) throw new InvalidOperationException("one-provider-scan-per-open");
                checks.Add("one-provider-scan-per-open");
                return new { firstOpen = cold, reopenRefresh = refresh, providerScans = proxy.Scans, checks,
                    isLoaded = menu.IsLoaded, presentation = "managed detached PresentationSource; no visible HWND or Window",
                    scope = "actual ProgramsMenu constructor, XAML, Loaded, FocusSearchBox, async refresh, result handlers and controlled dispatch; provider returns a synthetic inventory without native discovery" };
            }
            finally
            {
                if (menu != null) menuType.GetMethod("SetMenuLifetime", Instance).Invoke(menu, new object[] { false });
                presentation.RootVisual = null;
                Drain();
            }
        }

        private static void Layout(FrameworkElement menu)
        {
            menu.Measure(new Size(580, 610)); menu.Arrange(new Rect(0, 0, 580, 610)); menu.UpdateLayout();
            Drain();
        }
    }

    public class BaselineCatalogProxy : DispatchProxy
    {
        internal object Categories, Pins, Apps;
        internal int Scans;
        internal readonly List<object> Launched = new();
        protected override object Invoke(MethodInfo method, object[] args)
        {
            switch (method.Name)
            {
                case "get_CategoryList": return Categories;
                case "get_QuickLaunch": return Pins;
                case "GetApps": Interlocked.Increment(ref Scans); return Apps;
                case "LaunchProgram": Launched.Add(args[0]); return null;
                default: throw new InvalidOperationException("Unexpected synthetic provider operation: " + method.Name);
            }
        }
    }

    // RootChanged uses WPF's real presentation/Loaded bookkeeping. No IsLoaded
    // flags or production lifetime guards are modified by this test source.
    internal sealed class DetachedPresentationSource : PresentationSource, IDisposable
    {
        private Visual root;
        private bool disposed;
        internal DetachedPresentationSource() => AddSource();
        public override Visual RootVisual
        {
            get => root;
            set { if (ReferenceEquals(root, value)) return; var previous = root; root = value; RootChanged(previous, value); }
        }
        public override bool IsDisposed => disposed;
        protected override CompositionTarget GetCompositionTargetCore() => null;
        public void Dispose() { if (disposed) return; RootVisual = null; RemoveSource(); disposed = true; }
    }
}
