// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Infrastructure.ExtensionMethods;
using ManagedShell;
using System.Collections.Generic;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Common;
using System;
using System.Linq;
using PlanBDesktop.AppGrabber;

namespace PlanBDesktop.MenuBarExtensions
{
    public sealed class MenuBarExtensionsShellExtension : IShellExtension
    {
        private readonly IPlanBApplication _planBApplication;
        private readonly Settings _settings;
        private readonly ShellManagerService _shellManager;
        private readonly WindowMetadataService _metadata;
        private readonly MenuBarWidgetService _widgets;
        private readonly IAppGrabber _catalog;
        private bool _started;

        public List<IMenuBarExtension> MenuExtras { get; private set; }

        public MenuBarExtensionsShellExtension(IPlanBApplication planBApplication, ShellManagerService shellManagerService, Settings settings, WindowMetadataService metadata)
            : this(planBApplication, shellManagerService, settings, metadata, null) { }

        public MenuBarExtensionsShellExtension(IPlanBApplication planBApplication, ShellManagerService shellManagerService, Settings settings, WindowMetadataService metadata = null, MenuBarWidgetService widgets = null, IAppGrabber catalog = null)
        {
            _planBApplication = planBApplication;
            _settings = settings;
            _shellManager = shellManagerService;
            _metadata = metadata;
            _widgets = widgets;
            _catalog = catalog;
            MenuExtras = new List<IMenuBarExtension>();
        }

        public void Start()
        {
            if (_started) return;
            MenuExtras.AddRange(new SystemTrayMenuBarExtension(_shellManager, _settings, _metadata),
                                new VolumeMenuBarExtension(_settings),
                                new ConsoleMenuBarExtension(),
                                new ClockMenuBarExtension(_settings),
                                new SearchMenuBarExtension(_settings, _catalog));

            MenuExtras.AddTo(_planBApplication.MenuBarExtensions);
            _started = true;
        }

        public void Stop()
        {
            if (!_started) return;
            _started = false;
            var errors = new System.Collections.Generic.List<Exception>();
            try { _widgets?.Reset(); } catch (Exception error) { errors.Add(error); }
            MenuExtras.RemoveFrom(_planBApplication.MenuBarExtensions);
            foreach (var disposable in MenuExtras.OfType<IDisposable>())
                try { disposable.Dispose(); } catch (Exception error) { errors.Add(error); }
            MenuExtras.Clear();
            if (errors.Count != 0) throw new AggregateException(errors);
        }
    }
}
