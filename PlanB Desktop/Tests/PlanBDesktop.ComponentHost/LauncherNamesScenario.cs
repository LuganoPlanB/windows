// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.MenuBar;
using PlanBDesktop.Taskbar;
using PlanBDesktop.Tests.Fixtures;

namespace PlanBDesktop.Testing
{
    // Reached only through Program.Guard and the existing paired hosted display guard.
    internal static class LauncherNamesScenario
    {
        private static readonly List<string> checks = new();
        private static string stage;
        private static void Require(bool value, string id)
        { checks.Add(id); if (!value) throw new InvalidOperationException(id); }
        internal static int Run(Dictionary<string, string> options)
        {
            string output = options["output-directory"];
            Directory.CreateDirectory(output);
            string root = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "LauncherNames-" + Guid.NewGuid().ToString("N"));
            var report = new Dictionary<string, object> { ["status"] = "failed", ["component"] = "LauncherNames" };
            var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            AppGrabberService service = null;
            Window host = null;
            try
            {
                var settings = new Settings { Language = "en_US", EnableTaskbarThumbnails = false };
                SyntheticSettings.Publish(settings);
                Directory.CreateDirectory(root);
                string firstShortcut = Path.Combine(root, "Budget-private-2026.xlsx.lnk");
                string secondShortcut = Path.Combine(root, "Editor version 17.4.2.lnk");
                CreateShortcut(firstShortcut, "--profile=tab-CANARY-one", Path.Combine(root, "private-custom-icon-one.ico"));
                CreateShortcut(secondShortcut, "--profile=tab-CANARY-two", Path.Combine(root, "private-custom-icon-two.ico"));
                var shortcutHashes = new[] { firstShortcut, secondShortcut }.Select(p => SHA256.HashData(File.ReadAllBytes(p))).ToArray();
                var native = AppGrabberService.PathToApp(firstShortcut, true, true);
                Require(native.Target == @"C:\Synthetic\Code.exe" && native.Path == firstShortcut && native.DisplayName == "Code", "actual-misleading-shortcut-target-projection");
                string path = Path.Combine(root, "PlanBAppConfig.xml");
                string app(string name, string shortcut, string target) => $"<Application AllowRunAsAdmin='False'><Name>{name}</Name><Path>{shortcut}</Path><Target>{target}</Target></Application>";
                string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'>" +
                    app("Budget-private-2026.xlsx", firstShortcut, @"C:\Synthetic\Code.exe") + app("Editor version 17.4.2", secondShortcut, @"C:\Synthetic\Code.exe") +
                    "</Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='制作'>" +
                    app("tab-CANARY", "browser.lnk", "firefox.exe") + app("title-CANARY-L1", "appx:Example.Suite_abc!Draw", "Example.Suite_abc!Draw") +
                    app("title-CANARY-L1", "ambiguous.lnk", @"Code.exe --open C:\Private\Docs\Payroll.exe") +
                    app("My folder", root, root) + "</Category></CategoryList>";
                File.WriteAllText(path, xml); File.WriteAllText(path + ".bak", xml);
                byte[] original = SHA256.HashData(File.ReadAllBytes(path));
                service = new AppGrabberService(path);
                var all = service.CategoryList.FlatList.Concat(service.QuickLaunch).ToList();
                foreach (var item in all)
                {
                    var icon = new DrawingImage(new GeometryDrawing(Brushes.DodgerBlue, new Pen(Brushes.White, 1), new RectangleGeometry(new Rect(1, 1, 14, 14))));
                    icon.Freeze(); item.Icon = icon;
                }
                var catalog = DispatchProxy.Create<IAppGrabber, LauncherCatalogProxy>();
                var proxy = (LauncherCatalogProxy)(object)catalog;
                proxy.Service = service; proxy.Apps = all;
                application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") });
                var panel = new StackPanel();
                var title = new TextBlock { Text = "Quick Launch", Foreground = Brushes.White, Margin = new Thickness(8) };
                panel.Children.Add(title);
                var pins = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
                foreach (var item in catalog.QuickLaunch)
                {
                    var pin = new QuickLaunchButton { DataContext = item, Width = 40, Height = 36, Settings = settings, InputCatalog = catalog };
                    pins.Children.Add(pin);
                }
                panel.Children.Add(pins);
                var surface = new Border { Background = (Brush)application.Resources["MenuBackgroundGradient"], Padding = new Thickness(12), Child = panel };
                var area = SystemParameters.WorkArea;
                host = new Window { Title = "Launcher labels", ShowInTaskbar = false, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                    Left = area.Left + 20, Top = area.Top + 20, Width = 580, Height = Math.Min(610, area.Height - 40), Content = surface };
                host.Loaded += async (_, _) => {
                    try
                    {
                        stage = "negative-control";
                        await ComponentScenario.Present(host);
                        title.Text = AppNamePrivacyFixtures.Canaries[0].UnsafeProjection;
                        await ComponentScenario.Present(host);
                        Require(AppNamePrivacyFixtures.FindLeaks(Text(surface)).Count > 0, "wpf-negative-control");
                        Require(AppNamePrivacyFixtures.FindLeaks((await OwnedSurfaceCapture.Uia(host)).Select(v => v.Name)).Count > 0, "uia-negative-control");
                        title.Text = "Quick Launch";
                        stage = "aliases-and-pins";
                        CatalogApplicationNames.ReloadAliases(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" }));
                        CatalogApplicationNames.Prepare(all);
                        await ComponentScenario.Present(host);
                        var pinViews = pins.Children.Cast<QuickLaunchButton>().ToArray();
                        var matches = service.QuickLaunch.ToArray();
                        Require(matches.Length == 2 && matches[0].AccessibleName == "Editor (1)" && matches[1].AccessibleName == "Editor (2)", "pin-labels-retain-distinct-shortcuts");
                        Require(matches.Select(pin => pin.Path).SequenceEqual(new[] { firstShortcut, secondShortcut }), "exact-shortcuts-and-pin-order");
                        Require(all.Single(item => item.Path == "ambiguous.lnk").DisplayName == "Application", "ambiguous-target-remains-neutral");
                        Require(AppNamePrivacyFixtures.FindLeaks(Text(surface)).Count == 0, "safe-pins-wpf");
                        foreach (var pin in pinViews)
                        {
                            var button = (PlanBDesktop.Taskbar.SupportingClasses.TaskActionButton)pin.FindName("btn");
                            Require(button.Focus(), "pin-keyboard-focus");
                            var invoke = button.CaptureInputInvocation();
                            Require(invoke != null, "pin-action-captured");
                            invoke();
                        }
                        Require(LauncherSearchOracle.DispatchMatches(proxy.Launched, matches), "exact-pin-actions-once-and-in-order");
                        var uia = await OwnedSurfaceCapture.Uia(host);
                        Require(AppNamePrivacyFixtures.FindLeaks(uia.Select(v => v.Name + " " + v.Help)).Count == 0, "safe-pins-uia");
                        Require(matches.All(pin => uia.Any(v => v.Name == pin.AccessibleName && !v.Offscreen)), "each-pin-has-visible-safe-peer");
                        string scale = options["resolution"] == "1366x768" ? "Low" : "High";
                        File.WriteAllText(Path.Combine(output, "launcher-names-" + scale + ".uia.json"), JsonSerializer.Serialize(uia));
                        report["capture"] = OwnedSurfaceCapture.Capture(host, surface, output, "launcher-names-" + scale + ".png", options);
                        Require(original.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))) && original.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path + ".bak"))), "pin-dispatch-and-aliases-no-profile-write");
                        using var reloaded = new AppGrabberService(path);
                        Require(reloaded.CategoryList.FlatList.Concat(reloaded.QuickLaunch).Select(v => (v.Name, v.Path, v.Target)).SequenceEqual(all.Select(v => (v.Name, v.Path, v.Target))), "reload-preserves-names-targets-order");
                        Require(shortcutHashes[0].SequenceEqual(SHA256.HashData(File.ReadAllBytes(firstShortcut))) &&
                            shortcutHashes[1].SequenceEqual(SHA256.HashData(File.ReadAllBytes(secondShortcut))), "actual-shortcut-arguments-custom-icons-and-bytes-unchanged");
                        report["status"] = "passed";
                    }
                    catch (Exception ex) { report["failure"] = new { stage, type = ex.GetType().FullName, hresult = ex.HResult, check = checks.LastOrDefault() }; }
                    finally { host.Close(); application.Shutdown(); }
                };
                host.Show(); application.Run();
            }
            catch (Exception ex) { report["failure"] = new { stage, type = ex.GetType().FullName, hresult = ex.HResult }; }
            finally
            {
                host?.Close(); service?.Dispose(); CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty);
                try { if (Directory.Exists(root)) Directory.Delete(root, true); }
                catch { report["status"] = "failed"; report["cleanupFailed"] = true; }
                report["checks"] = checks; report["assertions"] = checks.Count;
                report["profileUnchanged"] = !File.Exists(Program.ProfileSettingsPath());
                if (File.Exists(Program.ProfileSettingsPath())) report["status"] = "failed";
                File.WriteAllText(Path.Combine(output, "LauncherNames-after-cold-" + options["resolution"] + ".json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            }
            return (string)report["status"] == "passed" ? 0 : 1;
        }
        private static void CreateShortcut(string path, string arguments, string icon)
        {
            object shell = null, shortcut = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                shortcut = ((dynamic)shell).CreateShortcut(path);
                dynamic link = shortcut;
                link.TargetPath = @"C:\Synthetic\Code.exe";
                link.Arguments = arguments;
                link.IconLocation = icon + ",0";
                link.Description = "title-CANARY-L1";
                link.Save();
            }
            finally
            {
                if (shortcut != null) Marshal.FinalReleaseComObject(shortcut);
                if (shell != null) Marshal.FinalReleaseComObject(shell);
            }
        }
        private static IEnumerable<string> Text(DependencyObject root)
        {
            if (root is TextBlock block) yield return block.Text;
            if (root is AccessText access) yield return access.Text;
            if (root is ContentControl content && content.Content is string text) yield return text;
            if (root is FrameworkElement element) { yield return element.ToolTip as string; yield return AutomationProperties.GetName(element); yield return AutomationProperties.GetHelpText(element); }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (string value in Text(VisualTreeHelper.GetChild(root, i))) yield return value;
        }
    }
    public class LauncherCatalogProxy : DispatchProxy
    {
        internal AppGrabberService Service;
        internal List<ApplicationInfo> Apps;
        internal List<ApplicationInfo> Launched = new();
        protected override object Invoke(MethodInfo method, object[] args)
        {
            if (method.Name == "LaunchProgram") { Launched.Add((ApplicationInfo)args[0]); return null; }
            return method.Invoke(Service, args);
        }
    }
}
