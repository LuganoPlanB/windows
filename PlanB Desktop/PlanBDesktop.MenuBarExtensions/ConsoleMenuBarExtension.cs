// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Infrastructure.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace PlanBDesktop.MenuBarExtensions;

internal sealed class ConsoleMenuBarExtension : UserControlMenuBarExtension
{
    public override WidgetDescriptor WidgetDescriptor => Describe("console");
    public override UserControl StartControl(IMenuBar host) => new ConsoleChip();
    public override void StopControl(IMenuBar host, UserControl control) => ((ConsoleChip)control).Dismiss();
}

internal sealed class ConsoleChip : UserControl
{
    private QuickConsole panel;

    internal ConsoleChip()
    {
        var icon = new AnimatedSvgIcon { Asset = "cpu", Width = 36, Height = 22 };
        icon.SetResourceReference(AnimatedSvgIcon.TintProperty, "MenuHeaderForeground");
        var outline = new GeometryDrawing(null, new Pen(Brushes.White, 2),
            Geometry.Parse("M8,8H24V24H8Z M13,13H19V19H13Z M13,5V8 M19,5V8 M13,24V27 M19,24V27 M5,13H8 M5,19H8 M24,13H27 M24,19H27"));
        var pen = outline.Pen;
        System.Windows.Data.BindingOperations.SetBinding(pen, Pen.BrushProperty,
            new System.Windows.Data.Binding("Tint") { Source = icon });
        icon.Fallback = new DrawingImage(outline);
        var button = new Button
        {
            Content = icon, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            Background = Brushes.Transparent, ToolTip = "Quick console · Type or dictate"
        };
        AutomationProperties.SetName(button, "Quick console");
        button.Click += (_, _) =>
        {
            if (panel != null) { Dismiss(); return; }
            panel = new QuickConsole();
            panel.Closed += (_, _) => panel = null;
            panel.Deactivated += (_, _) =>
            {
                if (!IsMouseOver) Dismiss();
                else panel?.StopListening();
            };
            panel.Open(this);
        };
        Content = button;
        Unloaded += (_, _) => Dismiss();
    }

    internal void Dismiss() => panel?.Dismiss();
}
