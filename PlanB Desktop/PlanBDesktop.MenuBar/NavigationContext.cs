// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using System;
using System.Windows;

namespace PlanBDesktop.MenuBar
{
    /// <summary>Operations supplied by a bar; navigation views never own its native window.</summary>
    public sealed class NavigationContext
    {
        public IAppGrabber Catalog { get; }
        public ICommandService Commands { get; }
        public Settings Settings { get; }
        public StacksManager Stacks { get; }
        public Func<double> PopupWidth { get; }
        public string MonitorId { get; }
        private bool disposed;

        public NavigationContext(IAppGrabber catalog, ICommandService commands, Settings settings,
            StacksManager stacks, Func<double> popupWidth,
            string monitorId = "navigation")
        {
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            Commands = commands ?? throw new ArgumentNullException(nameof(commands));
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            Stacks = stacks;
            PopupWidth = popupWidth ?? throw new ArgumentNullException(nameof(popupWidth));
            MonitorId = monitorId;
        }
        public bool IsActive => !disposed;
        public void Revoke() => disposed = true;
    }
}
