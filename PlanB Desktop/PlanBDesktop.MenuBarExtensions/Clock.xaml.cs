// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using PlanBDesktop.Common;
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using PlanBDesktop.Application.Interfaces;
using Keys = System.Windows.Forms.Keys;

namespace PlanBDesktop.MenuBarExtensions
{
    public partial class Clock : UserControl
    {
        internal IMenuBar Host;

        private readonly Settings _settings;

        private DispatcherTimer _clock;

        public Clock(IMenuBar host, Settings settings)
        {
            InitializeComponent();

            Host = host;

            _settings = settings;
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            InitializeClock();
            AppearanceConfigurationState.Changed += AppearanceChanged;
        }

        private void AppearanceChanged(object sender, EventArgs args) => UpdateTextAndToolTip();
        internal int ActiveTimerCount => _clock?.IsEnabled == true ? 1 : 0;

        private void InitializeClock()
        {
            Stop();
            UpdateTextAndToolTip();

            // Create our timer for clock
            _clock = new DispatcherTimer(new TimeSpan(0, 0, 0, 0, 500), DispatcherPriority.Background, Clock_Tick, Dispatcher);
        }

        private void Clock_Tick(object sender, EventArgs args)
        {
            UpdateTextAndToolTip();
        }

        private void UpdateTextAndToolTip()
        {
            UpdateText();
            UpdateToolTip();
        }

        private void UpdateToolTip()
        {
            dateText.ToolTip = AppearanceConfiguration.RenderClock(DateTime.Now, AppearanceConfigurationState.Current.ClockDate, _settings.DateFormat, CultureInfo.CurrentCulture);
        }

        private void UpdateText()
        {
            dateText.Text = AppearanceConfiguration.RenderClock(DateTime.Now, AppearanceConfigurationState.Current.ClockFormat, _settings.TimeFormat, CultureInfo.CurrentCulture);
        }

        /// <summary>
        /// Formats a DateTime using standard .NET format strings with ISO week number support.
        /// Supports "W" for unpadded ISO week number and "WW" for zero-padded ISO week number.
        /// </summary>
        public static string FormatDateTimeWithIsoWeek(DateTime dateTime, string format)
        {
            return AppearanceConfiguration.RenderClock(dateTime, format, null, CultureInfo.CurrentCulture);
        }

        /// <summary>Opens the Windows notification center from the clock.</summary>
        private async void OpenNotifications(object sender, RoutedEventArgs e)
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                ShellHelper.ShowActionCenter();
                return;
            }

            const int monitorDefaultToNull = 0;
            var monitor = NativeMethods.MonitorFromWindow(Host?.GetHandle() ?? IntPtr.Zero, monitorDefaultToNull);
            if (monitor != IntPtr.Zero && await Task.Run(() => TryOpenNotificationsOnMonitor(monitor))) return;
            if (!IsLoaded) return;

            const uint extendedKey = 1;
            const uint keyUp = 2;
            NativeMethods.INPUT[] shortcut =
            [
                KeyboardInput(Keys.LWin, extendedKey), KeyboardInput(Keys.N, 0),
                KeyboardInput(Keys.N, keyUp), KeyboardInput(Keys.LWin, extendedKey | keyUp)
            ];
            NativeMethods.SendInput((uint)shortcut.Length, shortcut, Marshal.SizeOf<NativeMethods.INPUT>());
        }

        /// <summary>Invokes Explorer's notification button on the requested monitor through UI Automation.</summary>
        private static bool TryOpenNotificationsOnMonitor(IntPtr monitor)
        {
            var notificationButton = new PropertyCondition(AutomationElement.AutomationIdProperty, "NotificationCenterButton");
            foreach (var taskbarClass in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            {
                var taskbar = IntPtr.Zero;
                while ((taskbar = NativeMethods.FindWindowEx(IntPtr.Zero, taskbar, taskbarClass, IntPtr.Zero)) != IntPtr.Zero)
                {
                    if (NativeMethods.MonitorFromWindow(taskbar, 0) != monitor) continue;

                    try
                    {
                        var button = AutomationElement.FromHandle(taskbar).FindFirst(TreeScope.Descendants, notificationButton);
                        if (button == null || !button.Current.IsEnabled) continue;
                        if (button.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
                        {
                            ((InvokePattern)invoke).Invoke();
                            return true;
                        }
                        if (button.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle))
                        {
                            ((TogglePattern)toggle).Toggle();
                            return true;
                        }
                    }
                    catch (Exception error) when (error is ElementNotAvailableException or ElementNotEnabledException
                        or InvalidOperationException or ArgumentException or COMException)
                    {
                        // Explorer can rebuild a taskbar while monitors change or Explorer restarts.
                    }
                }
            }
            return false;
        }

        private static NativeMethods.INPUT KeyboardInput(Keys key, uint flags) => new()
        {
            type = 1, // INPUT_KEYBOARD
            mkhi = new() { ki = new() { wVk = (ushort)key, dwFlags = flags } }
        };

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            Stop();
        }
        internal void Stop()
        {
            AppearanceConfigurationState.Changed -= AppearanceChanged;
            if (_clock != null) { _clock.Stop(); _clock.Tick -= Clock_Tick; _clock = null; }
        }
    }
}
