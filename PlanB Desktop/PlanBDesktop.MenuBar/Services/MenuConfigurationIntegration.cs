// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using System;

namespace PlanBDesktop.MenuBar.Services
{
    // Host-owned late binding; registered once after command admission and before
    // any menu bar exists. No native task ingestion or action is started here.
    public sealed class MenuConfigurationIntegration : IDisposable
    {
        private readonly ICommandService commands;
        private readonly IConfigurableActionService actions;
        private readonly IConfigurableActionTargets targets;
        private readonly Action completeStartup;
        private IDisposable binding;
        public MenuConfigurationIntegration(ICommandService commands,
            IConfigurableActionService actions, IConfigurableActionTargets targets, DesktopConfigurationService coordinator)
            : this(commands, actions, targets, coordinator.CompleteStartupMenuConfiguration) { }
        internal MenuConfigurationIntegration(ICommandService commands,
            IConfigurableActionService actions, IConfigurableActionTargets targets, Action completeStartup)
        { this.commands = commands; this.actions = actions; this.targets = targets; this.completeStartup = completeStartup; }
        public void CompleteStartup()
        {
            Bind();
            completeStartup();
        }
        public void Bind() => binding ??= MenuConfigurationState.Bind(document => Validate(document, commands, actions, targets));
        internal static ConfigurationDiagnostic Validate(MenuDocument document, ICommandService commands,
            IConfigurableActionService actions, IConfigurableActionTargets targets)
        {
            if (commands is not ICommandRegistryState { IsStarted: true })
                return new("menus.toml", 1, 1, "$", "command-registry-unavailable");
            MenuConfigurationBinding.Bind(document, actions, targets, MenuSources.PlaceIds, out var error);
            return error;
        }
        public void Dispose() { binding?.Dispose(); binding = null; }
    }
}
