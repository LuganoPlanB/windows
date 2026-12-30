// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using PlanBDesktop.MenuBar;
using PlanBDesktop.Tests.Fixtures;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace PlanBDesktop.Testing
{
    // Called only after Program.Guard has verified the exact reviewed source and fresh guest.
    internal static class NavigationWidgetsScenario
    {
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"]; Directory.CreateDirectory(output);
            string scale = options["resolution"] == "1366x768" ? "Low" : "High";
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "NavigationWidgets" };
            var checks = new List<string>();
            string stage = "setup", lastInputReason = null;
            Func<object> observe = () => null;
            void Require(bool value, string id)
            {
                report["activeCheck"] = id;
                checks.Add(id);
                if (!value) { report["failedCheck"] = id; report["failureState"] = observe(); throw new InvalidOperationException(id); }
            }
            var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var owners = new List<NavigationMenus>(); var stackHosts = new List<NavigationWidgetHost>(); var contexts = new List<NavigationContext>();
            var profile = PlanBDesktop.Common.ApplicationIdentity.Profile;
            AppGrabberService stored = null; Window window = null; bool ownProfile = false;
            try
            {
                if (Directory.Exists(profile.LocalDirectory) || Directory.Exists(profile.RoamingDirectory)) throw new InvalidOperationException("Fresh profile required");
                profile.EnsureDirectories(); ownProfile = true;
                File.WriteAllText(profile.StacksFile, "<ArrayOfString />");
                File.WriteAllText(profile.AppGrabberFile, "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'/><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作'><Application><Name>Budget-private-2026.xlsx</Name><Path>C:\\Synthetic\\Code.exe</Path><Target>C:\\Synthetic\\Code.exe</Target></Application></Category></CategoryList>");
                var settings = new Settings { Language = "en_US", ShowStacksRemovableDrives = false, };
                SyntheticSettings.Publish(settings);
                application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                stored = new AppGrabberService(profile.AppGrabberFile);
                var catalog = DispatchProxy.Create<IAppGrabber, Catalog>(); var proxy = (Catalog)(object)catalog; proxy.Stored = stored;
                var commands = DispatchProxy.Create<ICommandService, Commands>();
                var facade = new SettingsLiveReloadScenario.ApplicationFacade(application.Dispatcher);
                var body = new StackPanel { Margin = new Thickness(12, 12, 12, 0) };
                var surface = new Border { Background = Brushes.DimGray, Child = body };
                window = new Window { Content = surface, Title = "Navigation widgets", Width = 900, SizeToContent = SizeToContent.Height, Left = 20, Top = 60,
                    DataContext = new PlanBDesktop.Common.Localization.DisplayString(),
                    ShowInTaskbar = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize };
                var menus = new List<Menu>(); var fills = new List<Grid>();
                var expectedRoots = new List<MenuItem[]>();
                for (int i = 0; i < 2; i++)
                {
                    body.Children.Add(new TextBlock { Text = i == 0 ? "Primary — 制作" : "Secondary — independent source", Foreground = Brushes.White });
                    var dock = new DockPanel { LastChildFill = true, Height = 24, Margin = new Thickness(0, 0, 0, i == 0 ? 16 : 0) };
                    var menu = new Menu { Style = (Style)application.FindResource("PlanBMenuBarMainContainerStyle") }; menus.Add(menu);
                    var main = new MenuItem { Header = new Image { Width = 38, Height = 22, Source = (ImageSource)application.FindResource("MenuIcon") }, Style = (Style)application.FindResource("PlanBMenuItemPlanBMenuStyle") };
                    var places = new MenuItem { Header = DisplayString.sPlacesMenu, FontWeight = FontWeights.SemiBold }; places.Items.Add(new MenuItem());
                    expectedRoots.Add(new[] { main, places });
                    var context = new NavigationContext(catalog, commands, settings, StacksManager.Instance, () => window.Width,
                        i == 0 ? "primary" : "secondary");
                    contexts.Add(context);
                    dock.Children.Add(menu); var extras = new Border { Width = 100 }; DockPanel.SetDock(extras, Dock.Right); dock.Children.Add(extras);
                    var fill = new Grid(); fills.Add(fill); dock.Children.Add(fill); body.Children.Add(dock);
                    var stack = new StacksContainer { Context = context }; var stackHost = new NavigationWidgetHost(null, fill, context.MonitorId); stackHosts.Add(stackHost);
                    stackHost.Reconcile(new[] { ("stacks", "stacks", (object)stack, (Action)(() => stack.Context = null)) });
                    owners.Add(new NavigationMenus(context, facade, menu, main, places, null, null, null));
                }
                observe = () => new
                {
                    stage, lastInputReason,
                    window = new { window.IsActive, window.IsVisible, window.ActualWidth, window.ActualHeight },
                    focusRole = FocusRole(),
                    roots = menus.Select((menu, screen) => new
                    {
                        screen,
                        rows = menu.Items.OfType<MenuItem>().Select((root, index) => new
                        {
                            index, root.IsLoaded, root.IsVisible, root.IsEnabled, root.IsSubmenuOpen, root.IsKeyboardFocused,
                            headerMatchesLocalized = index == 1 ? Equals(root.Header, DisplayString.sPlacesMenu) : root.Header is Image,
                            recognizesAccessKey = root.Template?.FindName("HeaderHost", root) is ContentPresenter presenter && presenter.RecognizesAccessKey,
                            accessKeys = AccessKeys(root).Select(key => (int)key).ToArray()
                        }).ToArray()
                    }).ToArray()
                };
                application.Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        window.Show(); window.Activate();
                        await ComponentScenario.Present(window);
                        stage = "default-presentation";
                        string[] ids = { "plan-b", "places" };
                        Require(menus.Select((menu, screen) => menu.Items.Cast<object>().SequenceEqual(expectedRoots[screen]) &&
                            ids.Select((id, index) => ReferenceEquals(owners[screen].Renderer.FindRoot(id), expectedRoots[screen][index])).All(value => value)).All(value => value), "default-two-root-order");
                        Require(ReferenceEquals(contexts[0].Catalog, contexts[1].Catalog) && !ReferenceEquals(expectedRoots[0][1].Parent, expectedRoots[1][1].Parent), "shared-catalog-independent-wpf-parents");
                        Require(fills.All(fill => fill.ActualWidth > 100), "stacks-fill-remainder");
                        var wide = fills.Select(fill => fill.ActualWidth).ToArray();
                        window.Width = 400; await ComponentScenario.Present(window);
                        Require(fills.Select((fill, index) => fill.ActualWidth < wide[index] && fill.ActualWidth <= 276 && fill.ActualWidth > 0).All(value => value), "overflow-constrains-stacks-to-available-width");
                        window.Width = 900;
                        stage = "primary-source-opening";
                        var first = expectedRoots[0][1];
                        Require(SetForegroundWindow(new WindowInteropHelper(window).Handle) && first.Focus(), "primary-places-root-focus-requested");
                        await Until(() => first.IsKeyboardFocused && InputReady(first), "primary-places-native-input-ready");
                        Require(!first.IsSubmenuOpen, "primary-keyboard-opening-starts-closed");
                        Key(0x0d);
                        await Until(() => first.IsSubmenuOpen && MenuCompositionScenario.Popup(first).IsOpen, "primary-places-enter-opens-popup");
                        first.ApplyTemplate(); var firstPopup = (Popup)first.Template.FindName("SubMenuPopup", first);
                        first.IsSubmenuOpen = false;
                        await Until(() => !first.IsSubmenuOpen && !firstPopup.IsOpen, "primary-popup-dismissed-before-secondary");
                        owners[0].Renderer.SourceVisibility("places", false);
                        Require(((MenuItem)menus[0].Items[1]).Visibility == Visibility.Collapsed && ((MenuItem)menus[1].Items[1]).Visibility == Visibility.Visible, "disabled-source-is-instance-local");
                        var second = (MenuItem)menus[1].Items[1];
                        stage = "native-places-keyboard";
                        Require(Equals(second.Header, DisplayString.sPlacesMenu), "shipped-localized-navigation-captions");
                        second.ApplyTemplate();
                        Require(second.Template.FindName("HeaderHost", second) is ContentPresenter presenter && presenter.RecognizesAccessKey, "production-header-recognizes-access-keys");
                        report["localizedAccessKeys"] = new { places = AccessKeys(second).Select(key => (int)key).ToArray() };
                        Require(SetForegroundWindow(new WindowInteropHelper(window).Handle), "own-native-keyboard-target");
                        Require(second.Focus(), "places-root-focus-requested");
                        await Until(() => second.IsKeyboardFocused && InputReady(second), "places-root-native-input-ready");
                        Require(!second.IsSubmenuOpen, "native-keyboard-opening-starts-closed");
                        Key(0x0d); // The shipped header supports normal focused MenuItem Enter navigation.
                        await Until(() => second.IsSubmenuOpen && MenuCompositionScenario.Popup(second).IsOpen, "native-places-enter-opens-popup");
                        owners[0].Renderer.SourceVisibility("places", true);
                        var unsafeText = new TextBlock { Text = "Budget-private-2026.xlsx tab-CANARY" }; body.Children.Add(unsafeText);
                        await ComponentScenario.Present(window);
                        Require(AppNamePrivacyFixtures.FindLeaks((await OwnedSurfaceCapture.Uia(window)).Select(row => row.Name + " " + row.Help)).Count > 0, "uia-canary-positive-control");
                        body.Children.Remove(unsafeText);
                        ((MenuItem)menus[0].Items[1]).IsEnabled = false;
                        await Capture("");
                        contexts[0].Revoke(); owners[0].Dispose(); stackHosts[0].Dispose(); await ComponentScenario.Present(window);
                        Require(menus[0].Items.Count == 0 && menus[1].Items.Cast<object>().SequenceEqual(expectedRoots[1]) &&
                            ReferenceEquals(owners[1].Renderer.FindRoot("places"), second) && second.IsSubmenuOpen, "close-primary-preserves-secondary-popup");
                        await ComponentScenario.Present(window); await Capture("-secondary");
                        report["status"] = "passed";
                    }
                    catch (Exception error) { Failure(error); }
                    finally { CleanupViews(); window.Close(); application.Shutdown(); }
                });
                application.Run();
                async Task Capture(string suffix)
                {
                    stage = "capture" + suffix;
                    report["activeCheck"] = stage;
                    await ComponentScenario.Present(window);
                    var active = menus.SelectMany(menu => menu.Items.OfType<MenuItem>()).Where(root => root.IsSubmenuOpen).ToArray();
                    var uia = await MenuCompositionScenario.Uia(window, active);
                    Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(row => row.Name + " " + row.Help)).Count == 0, "safe-uia" + suffix);
                    Require(uia.Any(row => row.Focused && !row.Offscreen), "visible-focus" + suffix);
                    string prefix = "navigation-widgets" + suffix + "-" + scale;
                    File.WriteAllText(Path.Combine(output, prefix + ".uia.json"), JsonSerializer.Serialize(uia));
                    report[prefix] = OwnedSurfaceCapture.Capture(window, surface, output, prefix + ".png", options);
                    if (active.Length == 1)
                    {
                        active[0].ApplyTemplate();
                        var popup = (Popup)active[0].Template.FindName("SubMenuPopup", active[0]);
                        report[prefix + "-popup"] = OwnedSurfaceCapture.Capture(window, (FrameworkElement)popup.Child, output, prefix + "-popup.png", options);
                    }
                }
                bool InputReady(FrameworkElement target)
                {
                    lastInputReason = MenuCompositionScenario.InputReadiness(window, target);
                    return lastInputReason == null;
                }
                async Task Until(Func<bool> ready, string check)
                {
                    report["activeCheck"] = check;
                    var timer = Stopwatch.StartNew(); int observations = 0;
                    while (true)
                    {
                        await ComponentScenario.Present(window); observations++;
                        if (ready()) break;
                        if (timer.Elapsed >= TimeSpan.FromSeconds(15))
                        { report[check] = new { observations, elapsedMilliseconds = timer.ElapsedMilliseconds }; Require(false, check); }
                        await Task.Delay(20); // Poll the measured native/presentation/focus state.
                    }
                    report[check] = new { observations, elapsedMilliseconds = timer.ElapsedMilliseconds };
                    Require(true, check);
                }
                string FocusRole()
                {
                    var focus = Keyboard.FocusedElement;
                    for (int i = 0; i < menus.Count; i++) if (menus[i].IsKeyboardFocusWithin) return "navigation-root-" + i;
                    return focus == null ? "none" : "other-owned-control";
                }
            }
            catch (Exception error) { Failure(error); }
            finally
            {
                CleanupViews(); stored?.Dispose();
                if (ownProfile)
                {
                    StacksManager.Instance.Dispose();
                    Directory.Delete(profile.LocalDirectory, true); Directory.Delete(profile.RoamingDirectory, true);
                }
                report["checks"] = checks; report["assertions"] = checks.Count;
                report["monitorCoverage"] = "two synthetic presentations; physical multi-monitor unverified";
                File.WriteAllText(Path.Combine(output, "NavigationWidgets-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
            void CleanupViews()
            {
                foreach (var context in contexts) context.Revoke(); foreach (var owner in owners) owner.Dispose(); foreach (var host in stackHosts) host.Dispose();
            }
            void Failure(Exception error)
            {
                report["failedStage"] = stage;
                if (!report.ContainsKey("failedCheck")) report["failedCheck"] = report.TryGetValue("activeCheck", out var check) ? check : stage;
                report["failureState"] = observe();
                report["failure"] = ComponentFailure.Describe(error);
                if (error is OwnedSurfaceCapture.CaptureFailure capture) report["captureFailure"] = new { check = capture.CheckId, metrics = capture.Metrics };
            }
        }
        private static void Key(byte key)
        {
            keybd_event(key, 0, 0, UIntPtr.Zero); keybd_event(key, 0, 2, UIntPtr.Zero);
        }
        private static IEnumerable<char> AccessKeys(DependencyObject root)
        {
            if (root is AccessText text && text.AccessKey != '\0') yield return text.AccessKey;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (char key in AccessKeys(VisualTreeHelper.GetChild(root, i))) yield return key;
        }
        public class Catalog : DispatchProxy
        {
            internal AppGrabberService Stored;
            protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
            {
                "get_CategoryList" => Stored.CategoryList,

                _ => throw new InvalidOperationException("Unapproved catalog operation")
            };
        }
        public class Commands : DispatchProxy
        {
            protected override object Invoke(MethodInfo method, object[] args) => method.Name switch
            {
                "get_Commands" => Array.Empty<IPlanBCommandInfo>(),
                "InvokeCommand" => false,
                _ => throw new InvalidOperationException("Unapproved command operation")
            };
        }
    }
}
