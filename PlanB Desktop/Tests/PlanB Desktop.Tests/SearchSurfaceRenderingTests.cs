// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.MenuBarExtensions;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public class SearchSurfaceRenderingTests
    {
        [Theory]
        [InlineData("compiled", 1d)] [InlineData("compiled", 1.25d)]
        [InlineData("legacy-dark", 1d)] [InlineData("legacy-dark", 1.25d)]
        [InlineData("high-contrast", 1d)] [InlineData("high-contrast", 1.25d)]
        public Task ProductionBodyRendersOpaqueWithReadableStateText(string theme, double scale) => MenuSourcesTests.OnSta(async () =>
        {
            // Register pack parsing and WPF resource plumbing explicitly. This
            // test must run first in a fresh process without creating Application
            // or depending on another fixture's initialization. URI creation is
            // pure; this synthetic package location is never requested.
            _ = System.IO.Packaging.PackUriHelper.Create(new Uri("http://planb.synthetic.invalid/"));
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(System.Windows.Application).TypeHandle);
            // Match Application.Resources: compiled theme first, optional legacy
            // resource overrides next, then the live appearance overlay last.
            var resources = new ResourceDictionary();
            resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
            if (theme == "legacy-dark")
            {
                resources.MergedDictionaries.Add(new ResourceDictionary { ["SearchResultBackground0"] = Brushes.Black, ["SearchResultBackground1"] = Brushes.Black, ["SearchResultText"] = Brushes.White });
            }
            using var appearance = new AppearanceRuntime(resources, Dispatcher.CurrentDispatcher, () => { },
                () => scale, () => theme == "high-contrast", false);
            appearance.Refresh();
            var catalog = DispatchProxy.Create<IAppGrabber, SearchCatalog>();
            ((SearchCatalog)(object)catalog).Categories = new CategoryList();
            bool failed = false;
            using var session = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher, _ => failed
                ? Task.FromException<IReadOnlyList<ApplicationInfo>>(new IOException("synthetic"))
                : Task.FromResult<IReadOnlyList<ApplicationInfo>>(Array.Empty<ApplicationInfo>()));
            using var index = new DesktopSearchIndex(Path.Combine(Path.GetTempPath(), "no-index-" + Guid.NewGuid().ToString("N")));
            var view = new Search(null, index, session, resources: resources);
            var menu = (MenuItem)view.FindName("PlanBSearchMenu"); var body = Assert.IsType<DockPanel>(Assert.Single(menu.Items.Cast<object>()));
            using var presentation = new SearchPresentationSource { RootVisual = body };
            try
            {
                await view.BeginSearchAsync(); Probe("file-unbuilt");
                ((ComboBox)view.FindName("searchMode")).SelectedIndex = 1; await view.RefreshResultsAsync(); Probe("app-empty");
                failed = true; await session.RefreshAsync(); await view.RefreshResultsAsync(); Probe("app-refresh-failed");

                void Probe(string state)
                {
                    body.Measure(new Size(460, 900)); body.Arrange(new Rect(new Point(), body.DesiredSize)); body.UpdateLayout();
                    int width = (int)Math.Ceiling(body.ActualWidth), height = (int)Math.Ceiling(body.ActualHeight);
                    Assert.True(width > 0 && height > 0);
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(body);
                    var pixels = new byte[width * height * 4]; bitmap.CopyPixels(pixels, width * 4, 0);
                    // Same 1/8,4/8,7/8 grid as the native window predicate, over
                    // the actual production body, with no synthetic backing.
                    var alpha = (from x in new[] { 1, 4, 7 } from y in new[] { 1, 4, 7 }
                        select pixels[((height * y / 8) * width + width * x / 8) * 4 + 3]).ToArray();
                    // The native R5 control drawing produced 254 at antialiased
                    // overlap points even with an opaque body. Permit one 8-bit
                    // compositing unit here, while proving the actual source
                    // brush and its isolated rendered fill exactly below.
                    Assert.True(alpha.All(value => value >= 254), "search-body-rendered-opaque:" + state + ":" + string.Join(",", alpha));
                    var backgroundBrush = Assert.IsType<SolidColorBrush>(body.Background);
                    var expectedBackground = Assert.IsType<SolidColorBrush>(body.FindResource("SearchResultBackground0"));
                    Assert.Equal((byte)255, backgroundBrush.Color.A); Assert.Equal(1d, backgroundBrush.Opacity); Assert.Equal(1d, body.Opacity);
                    Assert.Equal(expectedBackground.Color, backgroundBrush.Color); Assert.Equal(expectedBackground.Opacity, backgroundBrush.Opacity);
                    var brushDrawing = new DrawingVisual();
                    using (var drawing = brushDrawing.RenderOpen()) drawing.DrawRectangle(backgroundBrush, null, new Rect(0, 0, 8, 8));
                    var brushBitmap = new RenderTargetBitmap(8, 8, 96, 96, PixelFormats.Pbgra32); brushBitmap.Render(brushDrawing);
                    var brushPixels = new byte[8 * 8 * 4]; brushBitmap.CopyPixels(brushPixels, 8 * 4, 0);
                    for (int i = 3; i < brushPixels.Length; i += 4) Assert.Equal((byte)255, brushPixels[i]);
                    var background = backgroundBrush.Color;
                    var status = (TextBlock)view.FindName("searchStatus"); var foregroundBrush = Assert.IsType<SolidColorBrush>(status.Foreground);
                    var expectedForeground = Assert.IsType<SolidColorBrush>(body.FindResource("SearchResultText"));
                    Assert.Equal((byte)255, foregroundBrush.Color.A); Assert.Equal(1d, foregroundBrush.Opacity);
                    Assert.Equal(expectedForeground.Color, foregroundBrush.Color); Assert.Equal(expectedForeground.Opacity, foregroundBrush.Opacity);
                    var foreground = foregroundBrush.Color;
                    Assert.True(Contrast(background, foreground) >= 4.5, "search-state-text-contrast");
                    if (theme == "high-contrast")
                    {
                        Assert.Equal(SystemColors.WindowColor, background); Assert.Equal(SystemColors.WindowTextColor, foreground);
                    }
                }
            }
            finally { view.Stop(); presentation.RootVisual = null; }
        });
        private static double Contrast(Color a, Color b)
        {
            static double Linear(byte value) { double s = value / 255d; return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4); }
            static double Luminance(Color c) => .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);
            double x = Luminance(a), y = Luminance(b); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
        }
    }
}
