// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using ManagedShell.Interop;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Screen = System.Windows.Forms.Screen;

namespace PlanBDesktop.MenuBarExtensions;

public partial class QuickConsole : Window
{
    private bool isClosing;

    public QuickConsole()
    {
        InitializeComponent();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); }
        };
    }

    /// <summary>Closes the console unless WPF is already closing it.</summary>
    internal void Dismiss()
    {
        if (!isClosing) Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Closing an active window can raise Deactivated and request another dismissal.
        isClosing = true;
        base.OnClosing(e);
        if (e.Cancel) isClosing = false;
    }

    internal void Open(FrameworkElement chip)
    {
        var point = chip.PointToScreen(new Point());
        var screen = Screen.FromPoint(new System.Drawing.Point((int)point.X, (int)point.Y));
        var bounds = ConsoleInput.Bounds(screen.WorkingArea);
        var handle = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.SetWindowPos(handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            (int)NativeMethods.SetWindowPosFlags.SWP_NOZORDER | (int)NativeMethods.SetWindowPosFlags.SWP_NOACTIVATE);
        Show();
        Activate();
        Editor.Focus();
        if (SystemParameters.ClientAreaAnimation)
            Slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new DoubleAnimation(-ActualHeight, 0, TimeSpan.FromMilliseconds(145))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                });
    }
}
