// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using ManagedShell.WindowsTasks;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace PlanBDesktop.Taskbar.SupportingClasses
{
    internal sealed class TaskWindowMonitorTracking : IDisposable
    {
        private const uint MoveSizeEnd = 0x000B, ObjectLocationChange = 0x800B;
        private const uint OutOfContext = 0;
        private readonly IEnumerable windows;
        private readonly Func<bool> multipleMonitors;
        private readonly HashSet<IntPtr> moved = new();
        private readonly DispatcherTimer batch;
        private readonly WinEvent callback;
        private readonly IntPtr locationHook, moveEndHook;

        internal TaskWindowMonitorTracking(IEnumerable windows, Dispatcher dispatcher, Func<bool> multipleMonitors)
        {
            this.windows = windows;
            this.multipleMonitors = multipleMonitors;
            batch = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(50)
            };
            batch.Tick += UpdateMonitors;
            callback = WindowMoved;
            locationHook = SetWinEventHook(ObjectLocationChange, ObjectLocationChange, IntPtr.Zero, callback, 0, 0, OutOfContext);
            moveEndHook = SetWinEventHook(MoveSizeEnd, MoveSizeEnd, IntPtr.Zero, callback, 0, 0, OutOfContext);
        }

        private void WindowMoved(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint threadId, uint time)
        {
            // Accept the window itself. Caret and accessibility child events also use LocationChange.
            if (window == IntPtr.Zero || objectId != 0 || childId != 0 || !multipleMonitors()) return;
            moved.Add(window);
            if (!batch.IsEnabled) batch.Start();
        }

        private void UpdateMonitors(object sender, EventArgs args)
        {
            batch.Stop();
            foreach (var item in windows)
            {
                if (item is ApplicationWindow window && moved.Contains(window.Handle))
                {
                    // ManagedShell reads the current native monitor from this getter and
                    // raises HMonitor changes for the live-filtered dock and popup views.
                    _ = window.HMonitor;
                }
            }
            moved.Clear();
        }

        public void Dispose()
        {
            if (locationHook != IntPtr.Zero) UnhookWinEvent(locationHook);
            if (moveEndHook != IntPtr.Zero) UnhookWinEvent(moveEndHook);
            batch.Stop();
            batch.Tick -= UpdateMonitors;
            moved.Clear();
            GC.KeepAlive(callback);
        }

        private delegate void WinEvent(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint threadId, uint time);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback,
            uint process, uint thread, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWinEvent(IntPtr hook);
    }
}
