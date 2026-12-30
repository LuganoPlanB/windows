// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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
        private static object UnifiedFirstOpen(string binaries, object settings, IList original)
        {
            var application = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
            object categories = Activator.CreateInstance(app.Assembly.GetType("PlanBDesktop.AppGrabber.CategoryList", true), new object[] { false });
            object pins = categories.GetType().GetMethod("GetSpecialCategory").Invoke(categories, new[] { Enum.Parse(app.Assembly.GetType("PlanBDesktop.AppGrabber.AppCategoryType", true), "QuickLaunch") });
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
            object session = CreateSession(categories, pins, source, out var proxy);
            var extensions = Assembly.LoadFrom(Path.Combine(binaries, "PlanBDesktop.MenuBarExtensions.dll"));
            var indexType = extensions.GetType("PlanBDesktop.MenuBarExtensions.DesktopSearchIndex", true);
            var index = (IDisposable)Activator.CreateInstance(indexType, Instance, null,
                new object[] { Path.Combine(Path.GetTempPath(), "planb-unbuilt-" + Guid.NewGuid().ToString("N")), null, false, null }, null);
            var type = extensions.GetType("PlanBDesktop.MenuBarExtensions.Search", true);
            FrameworkElement view = null;
            using var presentation = new DetachedPresentationSource();
            object cold, reopen;
            var checks = new List<string>();
            try
            {
                cold = Measure(() => {
                    view = (FrameworkElement)Activator.CreateInstance(type, Instance, null, new object[] { null, index, session, null, null, null, null }, null);
                    presentation.RootVisual = view; Layout(view); Until(() => view.IsLoaded, "unified-search-did-not-load");
                    Complete((System.Threading.Tasks.Task)type.GetMethod("BeginSearchAsync", Instance).Invoke(view, null));
                    ((ComboBox)view.FindName("searchMode")).SelectedIndex = 1;
                    Complete((System.Threading.Tasks.Task)type.GetMethod("RefreshResultsAsync", Instance).Invoke(view, new object[] { false }));
                    Until(() => (bool)Get(session, "HasSnapshot") && !(bool)Get(session, "IsRefreshing"), "first-app-use-timeout");
                });
                checks.Add("actual-unified-search-first-app-use");
                var input = (TextBox)view.FindName("searchStr"); var results = (ListView)view.FindName("lstSearchResults");
                input.Text = "Code (2)";
                Complete((System.Threading.Tasks.Task)type.GetMethod("RefreshResultsAsync", Instance).Invoke(view, new object[] { false }));
                if (results.Items.Count != 1 || !ReferenceEquals(Get(results.Items[0], "App"), source[1]) || (string)Get(results.Items[0], "Name") != "Code (2)")
                    throw new InvalidOperationException("ordinal-query-keeps-current-profile-peer");
                checks.Add("ordinal-query-keeps-current-profile-peer");
                ((Action<object>)Get(view, "ActivateResult"))(results.Items[0]);
                if (!LauncherSearchOracle.DispatchMatches(proxy.Launched, new[] { source[1] })) throw new InvalidOperationException("production-menu-dispatch-keeps-action-reference");
                checks.Add("production-menu-dispatch-keeps-action-reference");
                SettleNames(source);
                reopen = Measure(() => Complete((System.Threading.Tasks.Task)type.GetMethod("BeginSearchAsync", Instance).Invoke(view, null)));
                input.Text = "No such application";
                Complete((System.Threading.Tasks.Task)type.GetMethod("RefreshResultsAsync", Instance).Invoke(view, new object[] { false }));
                if (results.Items.Count != 0) throw new InvalidOperationException("empty-search-removes-cached-peers");
                checks.Add("empty-search-removes-cached-peers");
                long scans = (long)Get(session, "HarvestCount"); if (scans != 1) throw new InvalidOperationException("cached-reopen-rescanned");
                checks.Add("cached-reopen-zero-harvests");
                return new { firstOpen = cold, reopenRefresh = reopen, providerScans = scans, checks, isLoaded = view.IsLoaded,
                    presentation = "managed detached PresentationSource; no visible HWND or Window", api = "production Search + shared ApplicationSearchSession",
                    scope = "cold constructs File-default Search then first App use; reopen uses cached App mode; synthetic harvest without native shell scan cost" };
            }
            finally
            {
                if (view != null) type.GetMethod("Stop", Instance).Invoke(view, null);
                presentation.RootVisual = null; ((IDisposable)session).Dispose(); index.Dispose(); Drain();
            }
        }
    }
}
