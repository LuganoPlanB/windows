// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using System;
using System.Collections.Generic;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using Microsoft.Extensions.DependencyInjection;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.ShellFolders;

namespace PlanBDesktop.MenuBar
{
    // These controls belong to one bar window. Command subscriptions live until
    // that window closes, even when a submenu is dismissed and opened again.
    internal sealed class NavigationMenus : IDisposable
    {
        internal MenuRenderer Renderer => _menuRenderer;
        private MenuRenderer _menuRenderer;
        private readonly Dictionary<MenuItem, List<Action>> _placesReleases = new();
        private IConfigurableActionService _menuActions;
        private IConfigurableActionTargets _menuTargets;

        private readonly NavigationContext context;
        private IAppGrabber _appGrabber => context.Catalog;
        private ICommandService _commandService => context.Commands;
        private Settings _settings => context.Settings;
        private readonly IPlanBApplication _planBApplication;
        private readonly Menu ComposedMenu;
        private readonly MenuItem PlanBMenu, PlacesMenu;
        private readonly System.Windows.Threading.Dispatcher Dispatcher;

        internal NavigationMenus(NavigationContext context, IPlanBApplication application, Menu menu,
            MenuItem main, MenuItem places,
            IConfigurableActionService actions, IConfigurableActionTargets targets,
            System.Collections.Specialized.INotifyCollectionChanged running, PlanBDesktop.Infrastructure.ObjectModel.HorizontalRegionHost surface = null, Menu leadingMenu = null)
        {
            this.context = context; _planBApplication = application; ComposedMenu = menu;
            PlanBMenu = main; PlacesMenu = places;
            Dispatcher = menu.Dispatcher;
            _menuActions = actions ?? new EmptyActions(); _menuTargets = targets ?? new EmptyTargets();
            InitializeMenuComposition(running, surface, leadingMenu);
        }

        private void InitializeMenuComposition(System.Collections.Specialized.INotifyCollectionChanged running, PlanBDesktop.Infrastructure.ObjectModel.HorizontalRegionHost surface, Menu leadingMenu)
        {
            _menuRenderer = new MenuRenderer(ComposedMenu, _commandService, _menuActions,
                document => new MenuSources(_appGrabber, _menuActions, _menuTargets, document.Sources, Dispatcher, _commandService,
                    document.Menus.Any(menu => menu.Source == "running") ? running : null),
                CreateLegacyRoot,
                () => _planBApplication.PlanBMenu.Select(extension => (extension.Header, new RoutedEventHandler(extension.MenuItem_Click))).ToArray(),
                ReleaseLegacyRoot, context.MonitorId, surface, leadingMenu);
            try
            {
                MenuGenerationChanged(null, EventArgs.Empty);
                MenuConfigurationState.Changed += MenuGenerationChanged;
            }
            catch { _menuRenderer.Dispose(); throw; }
        }
        private void MenuGenerationChanged(object sender, EventArgs args)
        {
            // A settings participant may close this bar earlier in the same
            // captured transaction notification list.
            if (_menuRenderer == null) return;
            _menuRenderer.Render(MenuConfigurationState.Current);
            _menuRenderer.SourceVisibility("places", _settings.EnablePlacesMenu);
        }
        private MenuItem CreateLegacyRoot(MenuDefinition definition, bool defaults)
        {
            if (defaults && definition.Id == "plan-b") return PlanBMenu;
            if (definition.Source == "places")
            {
                if (defaults) { PlacesMenu.SubmenuOpened -= PlacesMenu_Opened; PlacesMenu.SubmenuOpened += PlacesMenu_Opened; return PlacesMenu; }
                var root = new MenuItem { Header = new TextBlock { Text = MenuRenderer.Caption(definition.Caption, definition.Source) }, Style = PlacesMenu.Style };
                root.Items.Add(new MenuItem()); root.SubmenuOpened += PlacesMenu_Opened;
                root.Visibility = _settings.EnablePlacesMenu ? Visibility.Visible : Visibility.Collapsed;
                return root;
            }
            return null;
        }
        private void ReleaseLegacyRoot(MenuItem root)
        {
            if (_placesReleases.Remove(root, out var releases)) foreach (var release in releases) release();
            root.SubmenuOpened -= PlacesMenu_Opened;
        }
        public void Dispose()
        {
            MenuConfigurationState.Changed -= MenuGenerationChanged;
            _menuRenderer?.Dispose(); _menuRenderer = null;
        }

        private sealed class EmptyActions : IConfigurableActionService
        {
            public IReadOnlyCollection<ActionDescriptor> Descriptors => Array.Empty<ActionDescriptor>();
            public bool Validate(ActionRequest request) => false;
            public bool Invoke(ActionRequest request) => false;
        }
        private sealed class EmptyTargets : IConfigurableActionTargets
        {
            public IReadOnlyCollection<string> CatalogReferences => Array.Empty<string>();
            public IReadOnlyCollection<string> WindowReferences => Array.Empty<string>();
            public bool CanLaunch(string reference) => false;
            public bool Launch(string reference, Func<bool> admission) => false;
            public bool CanActivate(string reference) => false;
            public bool Activate(string reference, Func<bool> admission) => false;
        }

        private void PlacesMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (!context.IsActive) return;
            if (!ReferenceEquals(sender, e.Source) || sender is not MenuItem root || _placesReleases.ContainsKey(root))
            {
                return;
            }

            root.Items.Clear();
            var releases = new List<Action>();
            _placesReleases.Add(root, releases);

            var placesMenuItems = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify),
                KnownFolders.GetPath(KnownFolder.Downloads),
                Environment.GetFolderPath(Environment.SpecialFolder.MyMusic, Environment.SpecialFolderOption.DoNotVerify),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.DoNotVerify),
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos, Environment.SpecialFolderOption.DoNotVerify),
                "",
                ShellFolderPath.ComputerFolder.Value,
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolderOption.DoNotVerify),
                "",
                ShellFolderPath.RecycleBinFolder.Value
            };

            var boldItems = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify),
                ShellFolderPath.ComputerFolder.Value
            };

            foreach (var path in placesMenuItems)
            {
                if (string.IsNullOrEmpty(path))
                {
                    root.Items.Add(new Separator());
                    continue;
                }

                using var folder = new ShellFolder(path, IntPtr.Zero, true, false);
                if (!folder.Loaded)
                {
                    continue;
                }

                var menuItem = new MenuItem
                {
                    Header = folder.DisplayName.Replace("_", "__"),
                    FontWeight = boldItems.Contains(path) ? FontWeights.Bold : FontWeights.Normal
                };
                RoutedEventHandler click = (_sender, _e) =>
                {
                    if (!ReferenceEquals(_e.Source, menuItem)) return;
                    _e.Handled = true;
                    _commandService.InvokeCommand("OpenLocationInWindow", ("Path", path));
                };
                menuItem.Click += click; releases.Add(() => menuItem.Click -= click);
                root.Items.Add(menuItem);
            }

            // Add PlacesMenu MenuItems
            if (_planBApplication.Places.Count > 0)
            {
                root.Items.Add(new Separator());
                foreach (var placesMenuItem in _planBApplication.Places)
                {
                    var menuItem = new MenuItem { Header = placesMenuItem.Header };
                    menuItem.Click += placesMenuItem.MenuItem_Click;
                    releases.Add(() => menuItem.Click -= placesMenuItem.MenuItem_Click);
                    root.Items.Add(menuItem);
                }
            }

            MenuRenderer.Normalize(root);
        }
    }
}
