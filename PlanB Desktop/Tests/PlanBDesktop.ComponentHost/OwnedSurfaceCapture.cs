// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;

namespace PlanBDesktop.Testing
{
    internal static class OwnedSurfaceCapture
    {
        internal sealed record UiaValue(string Name, string Help, string Id, string Type, bool Enabled, bool Offscreen, bool Focused);
        internal static async Task<List<UiaValue>> Uia(Window host, string automationId = null, bool missingScopeIsEmpty = false)
        {
            IntPtr handle = new WindowInteropHelper(host).Handle;
            return await Task.Run(() => {
                var result = new List<UiaValue>();
                var root = AutomationElement.FromHandle(handle);
                if (automationId != null)
                {
                    root = root.FindFirst(TreeScope.Subtree, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
                    if (root == null)
                    {
                        if (missingScopeIsEmpty) return result;
                        throw new InvalidOperationException("Missing scoped production UIA element");
                    }
                }
                foreach (AutomationElement element in root.FindAll(TreeScope.Subtree, System.Windows.Automation.Condition.TrueCondition))
                {
                    var value = element.Current;
                    if (value.ProcessId != Environment.ProcessId) throw new InvalidOperationException("foreign-uia");
                    result.Add(new UiaValue(value.Name, value.HelpText, value.AutomationId, value.ControlType.ProgrammaticName, value.IsEnabled, value.IsOffscreen, value.HasKeyboardFocus));
                }
                return result;
            }).WaitAsync(TimeSpan.FromSeconds(15));
        }

        internal static object Capture(Window host, FrameworkElement surface, string output, string name, Dictionary<string, string> options)
        {
            IntPtr handle = new WindowInteropHelper(host).Handle;
            int dpi = (int)HostedDesktopNative.GetDpiForWindow(handle);
            var mode = HostedDesktopNative.Current();
            var bounds = HostedDesktopNative.WindowBounds(handle);
            var work = HostedDesktopNative.WorkArea();
            bool windowClear = HostedDesktopNative.WindowUnoccluded(handle), taskbarClear = HostedDesktopNative.TaskbarUnoccluded();
            var metrics = new Dictionary<string, object> { ["dpi"] = dpi, ["expectedDpi"] = int.Parse(options["expected-dpi"]),
                ["screenWidth"] = mode.w, ["screenHeight"] = mode.h, ["windowBounds"] = bounds, ["workArea"] = work,
                ["windowUnoccluded"] = windowClear, ["taskbarUnoccluded"] = taskbarClear };
            Check(dpi == int.Parse(options["expected-dpi"]) && mode.w + "x" + mode.h == options["resolution"], "actual-resolution-and-dpi");
            Check(windowClear && taskbarClear, "unobstructed-synthetic-window");
            IntPtr awareness = HostedDesktopNative.SetThreadDpiAwarenessContext(new IntPtr(-4));
            Check(awareness != IntPtr.Zero, "capture-awareness");
            try
            {
                Point a = surface.PointToScreen(new Point());
                Point b = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight));
                var region = System.Drawing.Rectangle.FromLTRB((int)Math.Ceiling(a.X), (int)Math.Ceiling(a.Y), (int)Math.Floor(b.X), (int)Math.Floor(b.Y));
                metrics["cropBounds"] = new[] { region.Left, region.Top, region.Right, region.Bottom };
                Check(region.Width > 0 && region.Height > 0 && region.Left >= 0 && region.Top >= 0 && region.Right <= mode.w && region.Bottom <= mode.h, "contained-synthetic-crop");
                IntPtr surfaceHandle = (PresentationSource.FromVisual(surface) as HwndSource)?.Handle ?? IntPtr.Zero;
                using var backdrop = new SyntheticCaptureBackdrop(surfaceHandle, region);
                var backgroundBefore = backdrop.Verify();
                using var bitmap = new System.Drawing.Bitmap(region.Width, region.Height);
                using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen(region.Left, region.Top, 0, 0, region.Size);
                var backgroundAfter = backdrop.Verify();
                backdrop.Dispose();
                bitmap.Save(Path.Combine(output, name), System.Drawing.Imaging.ImageFormat.Png);
                return new { path = name, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(output, name)))), dpi, region.X, region.Y, region.Width, region.Height,
                    backgroundBefore = SyntheticCaptureBackdrop.PublicObservation(backgroundBefore), backgroundAfter = SyntheticCaptureBackdrop.PublicObservation(backgroundAfter), backgroundDestroyed = true, source = "Direct physical crop of real controls over verified opaque owned synthetic background" };
            }
            catch (CaptureFailure) { throw; }
            catch (Exception error)
            {
                metrics["causeType"] = error.GetType().FullName; metrics["causeHresult"] = error.HResult;
                if (error.Data[nameof(CaptureBackdropState)] is CaptureBackdropState state) metrics["backgroundState"] = SyntheticCaptureBackdrop.PublicObservation(state);
                throw new CaptureFailure("physical-capture", metrics);
            }
            finally { HostedDesktopNative.SetThreadDpiAwarenessContext(awareness); }
            void Check(bool value, string id)
            {
                if (!value) throw new CaptureFailure(id, metrics);
            }
        }
        internal sealed class CaptureFailure : InvalidOperationException
        {
            internal static object PublicEvidence(Exception error) => error is CaptureFailure capture
                ? new { checkId = capture.CheckId, metrics = CapturePrivacyPolicy.SanitizeMetrics(capture.Metrics) } : null;
            internal string CheckId { get; }
            internal Dictionary<string, object> Metrics { get; }
            internal CaptureFailure(string checkId, Dictionary<string, object> metrics) { CheckId = checkId; Metrics = metrics; }
        }
    }
}
