// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using ManagedShell.WindowsTasks;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Infrastructure.ObjectModel;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace PlanBDesktop.Taskbar.SupportingClasses
{
    internal sealed class DockAppLaunch : IDisposable
    {
        private const int MonitorCount = 80;
        private const uint UseMonitor = 0x00200000, NoShellErrorDialog = 0x400, KeepProcessHandle = 0x40;
        private const uint NearestMonitor = 2, MoveAsyncWithoutActivation = 0x4014;
        private const int ShowNormal = 1, ShowMaximized = 3, PlaceAsync = 4;
        private readonly Dictionary<string, CancellationTokenSource> pending = new(StringComparer.OrdinalIgnoreCase);

        internal async void Launch(IAppGrabber catalog, Tasks tasks, PlanBAppBarWindow owner,
            ApplicationInfo app, string verb)
        {
            IntPtr targetMonitor = owner.Screen.HMonitor;
            if (catalog is not AppGrabberService service || targetMonitor == IntPtr.Zero || GetSystemMetrics(MonitorCount) < 2)
            {
                TaskWidgetContext.Launch(catalog, app, verb);
                return;
            }

            string identity = app.IsStoreApp ? app.Target : app.Path;
            if (string.IsNullOrEmpty(identity))
            {
                TaskWidgetContext.Launch(catalog, app, verb);
                return;
            }
            if (pending.TryGetValue(identity, out var previous)) previous.Cancel();
            using var request = new CancellationTokenSource();
            pending[identity] = request;

            var existing = tasks.GroupedWindows.SourceCollection.Cast<ApplicationWindow>().Select(window => window.Handle).ToHashSet();
            IntPtr initialForeground = GetForegroundWindow();
            uint launchedProcess = 0;
            try
            {
                if (!service.LaunchFromDock(app, verb, (path, args, working, requestedVerb) =>
                    Start(owner.Handle, targetMonitor, path, args, working, requestedVerb, out launchedProcess)))
                    return;

                var elapsed = Stopwatch.StartNew();
                var inventory = tasks.GroupedWindows.SourceCollection.Cast<ApplicationWindow>();
                while (elapsed.Elapsed < TimeSpan.FromSeconds(8) && !owner.IsClosing)
                {
                    request.Token.ThrowIfCancellationRequested();
                    IntPtr foreground = GetForegroundWindow();
                    // A broker can open a window in a different process. Require its
                    // exact app identity, and only accept an old HWND on fresh activation.
                    var candidates = inventory.Where(window => window.ShowInTaskbar && !window.IsMinimized).ToArray();
                    var match = candidates.FirstOrDefault(window => !existing.Contains(window.Handle) &&
                        launchedProcess != 0 && ProcessId(window.Handle) == launchedProcess);
                    match ??= candidates.FirstOrDefault(window => !existing.Contains(window.Handle) && MatchesApp(app, window));
                    if (match == null && elapsed.Elapsed < TimeSpan.FromSeconds(1) && foreground != initialForeground)
                        match = candidates.FirstOrDefault(window => window.Handle == foreground && MatchesApp(app, window));
                    if (match != null)
                    {
                        MoveWindow(match.Handle, targetMonitor);
                        return;
                    }

                    await Task.Delay(125, request.Token);
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
            }
            finally
            {
                if (pending.TryGetValue(identity, out var current) && ReferenceEquals(current, request))
                    pending.Remove(identity);
            }
        }

        private static bool MatchesApp(ApplicationInfo app, ApplicationWindow window)
        {
            if (app.IsStoreApp)
                return string.Equals(app.Target, window.AppUserModelID, StringComparison.OrdinalIgnoreCase);

            string executable = Path.GetExtension(app.Target)?.Equals(".exe", StringComparison.OrdinalIgnoreCase) == true
                ? app.Target : app.Path;
            return !string.IsNullOrEmpty(executable) && Path.IsPathFullyQualified(executable) &&
                Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(executable, window.WinFileName, StringComparison.OrdinalIgnoreCase);
        }

        private static uint ProcessId(IntPtr handle)
        {
            GetWindowThreadProcessId(handle, out uint id);
            return id;
        }

        private static bool Start(IntPtr owner, IntPtr monitor, string path, string arguments,
            string directory, string verb, out uint processId)
        {
            processId = 0;
            if (path.StartsWith("appx:", StringComparison.OrdinalIgnoreCase))
                path = "shell:appsFolder\\" + path[5..];

            var info = new ShellExecuteInfo
            {
                Size = Marshal.SizeOf<ShellExecuteInfo>(),
                Mask = UseMonitor | NoShellErrorDialog | KeepProcessHandle,
                Owner = owner,
                File = path,
                Parameters = arguments,
                Directory = string.IsNullOrEmpty(directory) ? null : directory,
                Verb = verb,
                Show = ShowNormal,
                Monitor = monitor
            };
            bool started = ShellExecuteExW(ref info);
            if (info.Process != IntPtr.Zero)
            {
                processId = GetProcessId(info.Process);
                CloseHandle(info.Process);
            }
            return started;
        }

        private static void MoveWindow(IntPtr window, IntPtr destination)
        {
            IntPtr current = MonitorFromWindow(window, NearestMonitor);
            if (current == destination || current == IntPtr.Zero) return;

            var source = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            var target = source;
            if (!GetMonitorInfoW(current, ref source) || !GetMonitorInfoW(destination, ref target)) return;
            var placement = new WindowPlacement { Size = Marshal.SizeOf<WindowPlacement>() };
            if (!GetWindowPlacement(window, ref placement)) return;
            int workWidth = target.Work.Right - target.Work.Left;
            int workHeight = target.Work.Bottom - target.Work.Top;
            if (workWidth < 1 || workHeight < 1) return;
            if (placement.Show == ShowMaximized)
            {
                // A maximized window's restored bounds are in workspace coordinates.
                placement.Normal = Translate(placement.Normal, source.Monitor, target.Monitor, workWidth, workHeight);
                placement.Flags = PlaceAsync;
                SetWindowPlacement(window, ref placement);
            }
            else if (GetWindowRect(window, out var rectangle))
            {
                var bounds = Translate(rectangle, source.Work, target.Work, workWidth, workHeight);
                // SWP_ASYNCWINDOWPOS | SWP_NOZORDER | SWP_NOACTIVATE
                SetWindowPos(window, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, MoveAsyncWithoutActivation);
            }
        }

        private static Rectangle Translate(Rectangle rectangle, Rectangle source, Rectangle target, int workWidth, int workHeight)
        {
            int width = Math.Clamp(rectangle.Right - rectangle.Left, 1, workWidth);
            int height = Math.Clamp(rectangle.Bottom - rectangle.Top, 1, workHeight);
            int left = Math.Clamp(target.Left + (rectangle.Left - source.Left), target.Left, target.Left + workWidth - width);
            int top = Math.Clamp(target.Top + (rectangle.Top - source.Top), target.Top, target.Top + workHeight - height);
            return new Rectangle { Left = left, Top = top, Right = left + width, Bottom = top + height };
        }

        public void Dispose()
        {
            foreach (var request in pending.Values.ToArray()) request.Cancel();
            pending.Clear();
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShellExecuteInfo
        {
            internal int Size;
            internal uint Mask;
            internal IntPtr Owner;
            internal string Verb, File, Parameters, Directory;
            internal int Show;
            internal IntPtr Instance, ItemList;
            internal string Class;
            internal IntPtr ClassKey;
            internal uint HotKey;
            internal IntPtr Monitor, Process;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rectangle { internal int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo { internal int Size; internal Rectangle Monitor, Work; internal uint Flags; }
        [StructLayout(LayoutKind.Sequential)]
        private struct WindowPlacement
        {
            internal int Size, Flags, Show, MinX, MinY, MaxX, MaxY;
            internal Rectangle Normal;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool ShellExecuteExW(ref ShellExecuteInfo info);
        [DllImport("kernel32.dll")]
        private static extern uint GetProcessId(IntPtr process);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")]
        private static extern bool GetWindowPlacement(IntPtr window, ref WindowPlacement placement);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPlacement(IntPtr window, ref WindowPlacement placement);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Rectangle rectangle);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    }
}
