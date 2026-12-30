// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace PlanBDesktop.Testing
{
    internal static class SearchSurfaceGeometry
    {
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
        internal sealed record Sample(int Column, int Row, bool InsideBody, string Hit);
        internal static Sample[] Samples(int[] bounds, int[] body, Func<int, int, string> classify)
        {
            if (!Valid(bounds) || !Valid(body)) throw new ArgumentException("search-owned-geometry");
            return (from column in new[] { 1, 4, 7 } from row in new[] { 1, 4, 7 }
                let x = bounds[0] + (bounds[2] - bounds[0]) * column / 8
                let y = bounds[1] + (bounds[3] - bounds[1]) * row / 8
                select new Sample(column, row, x >= body[0] && x < body[2] && y >= body[1] && y < body[3], SafeHit(classify(x, y)))).ToArray();
        }
        internal static bool Valid(int[] bounds) => bounds?.Length == 4 && bounds[2] > bounds[0] && bounds[3] > bounds[1];
        internal static bool Overlap(int[] a, int[] b) => Valid(a) && Valid(b) && a[0] < b[2] && b[0] < a[2] && a[1] < b[3] && b[1] < a[3];
        private static string SafeHit(string value) => value is "source" or "owner" or "other-owned" or "other-process" or "none" ? value : "unknown";
        internal static object Observe(Window owner, FrameworkElement target, FrameworkElement body)
        {
            if (PresentationSource.FromVisual(target) is not HwndSource source || !body.IsLoaded) return new { available = false };
            IntPtr awareness = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (awareness == IntPtr.Zero) return new { available = false };
            try
            {
                IntPtr ownerHandle = new WindowInteropHelper(owner).Handle;
                if (HostedDesktopNative.WindowProcessId(source.Handle) != Environment.ProcessId || HostedDesktopNative.WindowProcessId(ownerHandle) != Environment.ProcessId)
                    return new { available = false };
                var a = body.PointToScreen(new Point()); var b = body.PointToScreen(new Point(body.ActualWidth, body.ActualHeight));
                int[] bodyBounds = { (int)Math.Floor(a.X), (int)Math.Floor(a.Y), (int)Math.Ceiling(b.X), (int)Math.Ceiling(b.Y) };
                int[] sourceBounds = HostedDesktopNative.WindowBounds(source.Handle), ownerBounds = HostedDesktopNative.WindowBounds(ownerHandle);
                var mode = HostedDesktopNative.Current();
                bool OnScreen(int[] rectangle) => rectangle[0] >= 0 && rectangle[1] >= 0 && rectangle[2] <= mode.w && rectangle[3] <= mode.h;
                string Hit(int x, int y)
                {
                    IntPtr root = GetAncestor(WindowFromPoint(new NativePoint { X = x, Y = y }), 2);
                    return root == IntPtr.Zero ? "none" : root == source.Handle ? "source" : root == ownerHandle ? "owner" :
                        HostedDesktopNative.WindowProcessId(root) == Environment.ProcessId ? "other-owned" : "other-process";
                }
                return new { available = true, sourceBounds, ownerBounds, bodyBounds, ownerPopupOverlap = Overlap(ownerBounds, sourceBounds),
                    sourceWithinScreen = OnScreen(sourceBounds), bodyWithinScreen = OnScreen(bodyBounds),
                    sourceSamples = Samples(sourceBounds, bodyBounds, Hit), ownerSamples = Samples(ownerBounds, ownerBounds, Hit),
                    bodyBrush = body is System.Windows.Controls.Panel panel && panel.Background is SolidColorBrush brush ? brush.Color.A == 255 ? "solid-opaque" : "solid-translucent" : "other-or-none" };
            }
            finally { HostedDesktopNative.SetThreadDpiAwarenessContext(awareness); }
        }
    }
}
