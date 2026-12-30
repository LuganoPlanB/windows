// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.MenuBar;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class NavigationWidgetTests
    {
        [Fact]
        public Task ContextSharesCatalogButRevocationOnlyClosesItsOwnOperations() => MenuSourcesTests.OnSta(() =>
        {
            var catalog = DispatchProxy.Create<IAppGrabber, SourceCatalog>();
            var commands = DispatchProxy.Create<ICommandService, NoCalls>();
            var settings = new Settings();
            var left = Context(catalog, commands, settings);
            var right = Context(catalog, commands, settings);
            Assert.Same(catalog, left.Catalog); Assert.Same(left.Catalog, right.Catalog);
            Assert.Same(commands, left.Commands); Assert.Same(settings, left.Settings);
            Assert.Equal(800, left.PopupWidth()); Assert.Null(left.Stacks);
            left.Revoke(); left.Revoke();
            Assert.False(left.IsActive); Assert.True(right.IsActive);
            return Task.CompletedTask;
        });

        [Fact]
        public Task InvalidContextsFailBeforeAcquiringResources() => MenuSourcesTests.OnSta(() =>
        {
            var catalog = DispatchProxy.Create<IAppGrabber, SourceCatalog>(); var commands = DispatchProxy.Create<ICommandService, NoCalls>();
            var settings = new Settings();
            Assert.Throws<ArgumentNullException>(() => new NavigationContext(null, commands, settings, null, () => 1));
            Assert.Throws<ArgumentNullException>(() => new NavigationContext(catalog, null, settings, null, () => 1));
            Assert.Throws<ArgumentNullException>(() => new NavigationContext(catalog, commands, null, null, () => 1));
            Assert.Throws<ArgumentNullException>(() => new NavigationContext(catalog, commands, settings, null, null));
            return Task.CompletedTask;
        });

        [Fact]
        public Task TwoScreensOwnIndependentViewsAndClosingOnePreservesTheOther() => MenuSourcesTests.OnSta(() =>
        {
            var left = new Menu(); var right = new Menu(); var shared = new object(); int released = 0;
            using var first = new NavigationWidgetHost(left, null, "primary"); using var second = new NavigationWidgetHost(right, null, "secondary");
            var a = new MenuItem { Header = "Custom menu", DataContext = shared }; var b = new MenuItem { Header = "Custom menu", DataContext = shared };
            first.Reconcile(new[] { ("menu", "menu", (object)a, (Action)(() => released++)) });
            second.Reconcile(new[] { ("menu", "menu", (object)b, (Action)(() => released++)) });
            Assert.Same(left, a.Parent); Assert.Same(right, b.Parent); Assert.Same(a.DataContext, b.DataContext);
            first.Dispose(); first.Dispose(); Assert.Empty(left.Items); Assert.Single(right.Items); Assert.Equal(1, released);
            Assert.True(b.IsEnabled); second.Dispose(); Assert.Equal(2, released);
            return Task.CompletedTask;
        });

        [Fact]
        public Task DefaultOrderReorderRetainsViewsAndDisabledMenuState() => MenuSourcesTests.OnSta(() =>
        {
            var menu = new Menu(); using var host = new NavigationWidgetHost(menu, null, "primary");
            var entries = new[] { "plan-b", "menu", "places" }.Select(id =>
                (id, id, (object)new MenuItem { Header = id, IsEnabled = id != "places" }, (Action)(() => { }))).ToArray();
            host.Reconcile(entries); Assert.Equal(new[] { "plan-b", "menu", "places" }, menu.Items.Cast<MenuItem>().Select(item => item.Header));
            host.Reconcile(entries.Reverse().ToArray()); Assert.Same(entries[0].Item3, menu.Items[2]);
            Assert.False(((MenuItem)menu.Items[0]).IsEnabled); Assert.Equal(4, NavigationWidgetHost.Ids.Length);
            return Task.CompletedTask;
        });

        [Fact]
        public Task PlanBRootStaysInTheLeadingMenuWhenNavigationReorders() => MenuSourcesTests.OnSta(() =>
        {
            var menu = new Menu();
            var leading = new Menu();
            using var host = new NavigationWidgetHost(menu, null, "primary", leadingMenu: leading);
            var main = new MenuItem { Header = "Plan B" };
            var programs = new MenuItem { Header = "Custom menu" };
            var places = new MenuItem { Header = "Places" };
            var entries = new[] { ("main", "plan-b", (object)main, (Action)null),
                ("menu", "menu", (object)programs, (Action)null),
                ("places", "places", (object)places, (Action)null) };

            host.Reconcile(entries);
            Assert.Same(main, Assert.Single(leading.Items.Cast<object>()));
            Assert.Equal(new object[] { programs, places }, menu.Items.Cast<object>());
            host.Reconcile(entries.Reverse().ToArray());
            Assert.Same(main, Assert.Single(leading.Items.Cast<object>()));
            Assert.Equal(new object[] { places, programs }, menu.Items.Cast<object>());
            host.Reconcile(entries.Skip(1).ToArray());
            Assert.Empty(leading.Items);
            Assert.Equal(new object[] { programs, places }, menu.Items.Cast<object>());
            return Task.CompletedTask;
        });

        [Fact]
        public Task OccupiedParentIsRejectedBeforeRetiringExistingRoots() => MenuSourcesTests.OnSta(() =>
        {
            var menu = new Menu(); var other = new Menu(); using var host = new NavigationWidgetHost(menu, null, "primary");
            int releases = 0; var root = new MenuItem(); var occupied = new MenuItem(); other.Items.Add(occupied);
            host.Reconcile(new[] { ("plan-b", "plan-b", (object)root, (Action)(() => releases++)) });
            Assert.Throws<InvalidOperationException>(() => host.Reconcile(new[] { ("places", "places", (object)occupied, (Action)(() => { })) }));
            Assert.Same(root, Assert.Single(menu.Items.Cast<object>())); Assert.Single(other.Items); Assert.Equal(0, releases);
            return Task.CompletedTask;
        });

        [Fact]
        public Task StacksHostUsesTheRemainingWidthAndReleasesOnlyTheView() => MenuSourcesTests.OnSta(() =>
        {
            var dock = new DockPanel { LastChildFill = true }; var left = new Border { Width = 180 }; var right = new Border { Width = 120 };
            DockPanel.SetDock(right, Dock.Right); dock.Children.Add(left); dock.Children.Add(right);
            var fill = new Grid(); dock.Children.Add(fill); using var host = new NavigationWidgetHost(null, fill, "primary");
            var view = new Border(); host.Reconcile(new[] { ("stacks", "stacks", (object)view, (Action)(() => { })) });
            dock.Measure(new Size(900, 24)); dock.Arrange(new Rect(0, 0, 900, 24)); Assert.Equal(600, view.ActualWidth);
            dock.Measure(new Size(240, 24)); dock.Arrange(new Rect(0, 0, 240, 24)); Assert.True(view.ActualWidth >= 0);
            host.Dispose(); Assert.Empty(fill.Children); Assert.Equal(3, dock.Children.Count);
            return Task.CompletedTask;
        });

        private static NavigationContext Context(IAppGrabber catalog, ICommandService commands, Settings settings) =>
            new(catalog, commands, settings, null, () => 800);

        [Fact]
        public Task FailedAttachmentRestoresHostBookkeepingAndLivePreviousRoots() => MenuSourcesTests.OnSta(() =>
        {
            var menu = new Menu(); using var host = new NavigationWidgetHost(menu, null, "secondary");
            var old = new MenuItem { Header = "Custom menu" }; var next = new MenuItem { Header = "Places" }; int released = 0;
            var prior = new[] { ("menu", "menu", (object)old, (Action)(() => released++)) };
            host.Reconcile(prior); bool fail = true;
            ((System.Collections.Specialized.INotifyCollectionChanged)menu.Items).CollectionChanged += (_, args) =>
            {
                if (fail && args.NewItems?.Contains(next) == true) { fail = false; throw new InvalidOperationException("synthetic attach failure"); }
            };
            Assert.Throws<AggregateException>(() => host.Reconcile(new[] { ("places", "places", (object)next, (Action)(() => { })) }));
            Assert.Same(old, Assert.Single(menu.Items.Cast<object>())); Assert.Same(menu, old.Parent); Assert.Equal(0, released);
            host.Reconcile(prior); Assert.Same(old, Assert.Single(menu.Items.Cast<object>()));
            host.Reconcile(new[] { ("places", "places", (object)next, (Action)(() => { })) });
            Assert.Same(next, Assert.Single(menu.Items.Cast<object>())); Assert.Equal(1, released); Assert.Equal("secondary", host.MonitorId);
            return Task.CompletedTask;
        });
        public class NoCalls : DispatchProxy
        {
            protected override object Invoke(MethodInfo method, object[] args) => throw new InvalidOperationException("Unexpected operation");
        }

    }
}
