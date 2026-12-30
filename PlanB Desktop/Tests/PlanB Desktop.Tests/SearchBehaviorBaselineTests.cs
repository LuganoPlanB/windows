// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using PlanBDesktop.MenuBarExtensions;
using PlanBDesktop.Tests.Fixtures;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class SearchBehaviorBaselineTests
    {
        [Fact]
        public Task OwnedStartMenusKeepDistinctProfilesPinsPackagesAndExactLaunchActions() => MenuSourcesTests.OnSta(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "planb-search-oracle-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string user = Path.Combine(root, "User", "Programs"), common = Path.Combine(root, "Common", "Programs");
                Directory.CreateDirectory(user); Directory.CreateDirectory(common);
                string first = Path.Combine(user, "Budget-private-2026.xlsx.lnk");
                string second = Path.Combine(common, "Editor version 17.4.2.lnk");
                Shortcut(first, "--profile=tab-CANARY-one", Path.Combine(root, "one.ico"));
                Shortcut(second, "--profile=tab-CANARY-two", Path.Combine(root, "two.ico"));
                string[] paths = { first, second };
                var hashes = paths.Select(p => SHA256.HashData(File.ReadAllBytes(p))).ToArray();
                string config = Path.Combine(root, "catalog.xml");
                File.WriteAllText(config, "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'/><Category Name='Uncategorized' Type='2' ShowInMenu='False'/></CategoryList>");
                using var service = new AppGrabberService(config);
                var scan = typeof(AppGrabberService).GetMethod("generateAppList", BindingFlags.NonPublic | BindingFlags.Instance);
                var discovered = ((List<ApplicationInfo>)scan.Invoke(service, new object[] { user }))
                    .Concat((List<ApplicationInfo>)scan.Invoke(service, new object[] { common })).ToArray();
                Assert.Equal(paths.OrderBy(p => p), discovered.Select(a => a.Path).OrderBy(p => p));
                Assert.All(discovered, a => Assert.Equal(@"C:\Synthetic\Code.exe", a.Target));
                var pin = discovered.Single(a => a.Path == second);
                service.QuickLaunch.Add(pin);
                service.QuickLaunch.Add(discovered.Single(a => a.Path == first));
                var package = new ApplicationInfo { Path = "appx:Example.Suite_abc!Draw", Target = "Example.Suite_abc!Draw", Name = "title-CANARY-L1", AllowRunAsAdmin = true };
                var copy = new ApplicationInfo { Path = first.ToUpperInvariant(), Target = @"C:\Synthetic\Code.exe", Name = "private-copy" };
                var source = service.QuickLaunch.Concat(discovered).Append(copy).Append(package).ToArray();
                CatalogApplicationNames.ReloadAliases(new AppNameAliases(aumids: new Dictionary<string, string> { [package.Target] = "制作" }));
                var matches = CatalogApplicationNames.Search(source, "Code", 50);
                Assert.Equal(new[] { pin, discovered.Single(a => a.Path == first) }, matches);
                Assert.True(LauncherSearchOracle.ProfilesMatch(matches, pin, discovered.Single(a => a.Path == first), item => ((ApplicationInfo)item).AccessibleName));
                Assert.Same(matches[1], Assert.Single(CatalogApplicationNames.Search(source, "Code (2)", 1)));
                Assert.Empty(CatalogApplicationNames.Search(source, "Budget-private", 50));
                Assert.Same(package, Assert.Single(CatalogApplicationNames.Search(source, "制作", 50)));
                var launched = new List<string>();
                foreach (var match in matches)
                    Assert.True(service.LaunchProgramWithOutcome(match, (p, args, working) => { Assert.Null(args); launched.Add(p); return true; }, _ => throw new InvalidOperationException(), () => throw new InvalidOperationException()));
                Assert.Equal(matches.Select(a => a.Path), launched);
                string activated = null;
                Assert.True(service.LaunchProgramWithOutcome(package, (_, _, _) => throw new InvalidOperationException(), id => { activated = id; return true; }, () => throw new InvalidOperationException()));
                Assert.Equal("Example.Suite_abc!Draw", activated);
                CatalogApplicationNames.ReloadAliases(new AppNameAliases(executables: new Dictionary<string, string> { ["Code.exe"] = "Editor" }));
                Assert.Empty(CatalogApplicationNames.Search(source, "Code", 50));
                Assert.Same(matches[1], Assert.Single(CatalogApplicationNames.Search(source, "Editor (2)", 1)));
                for (int i = 0; i < paths.Length; i++) Assert.Equal(hashes[i], SHA256.HashData(File.ReadAllBytes(paths[i])));
                await Task.CompletedTask;
            }
            finally { CatalogApplicationNames.ReloadAliases(AppNameAliases.Empty); Directory.Delete(root, true); }
        });

        [Fact]
        public async Task FileSearchInitialAndExpandedPagesRetainExactActivationPaths()
        {
            string root = Path.Combine(Path.GetTempPath(), "planb-file-oracle-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var paths = Enumerable.Range(0, 45).Select(i => Path.Combine(root, $"oracle-{i:D2}.txt")).ToArray();
                foreach (string path in paths) File.WriteAllText(path, "not-searchable-content");
                using var index = new DesktopSearchIndex(root);
                await index.BuildAsync();
                var initial = await index.SearchAsync("oracle", 8, CancellationToken.None);
                var expanded = await index.SearchAsync("oracle", 40, CancellationToken.None);
                var all = await index.SearchAsync("oracle", 72, CancellationToken.None);
                Assert.Equal(8, initial.Matches.Count); Assert.True(initial.HasMore);
                Assert.Equal(40, expanded.Matches.Count); Assert.True(expanded.HasMore);
                Assert.Equal(initial.Matches, expanded.Matches.Take(8));
                Assert.Equal(expanded.Matches, all.Matches.Take(40));
                Assert.False(all.HasMore);
                Assert.Equal(paths.OrderBy(p => p), all.Matches.Select(m => m.Path).OrderBy(p => p));
                Assert.All(all.Matches, match => { Assert.True(File.Exists(match.Path)); Assert.Equal(Path.GetFileName(match.Path), match.Name); });
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public Task FileResultClickUsesTheBoundOriginalPathAndReportsFailureWithoutLaunching() => MenuSourcesTests.OnSta(async () =>
        {
            string path = @"C:\Synthetic\Documents\oracle original.txt";
            var match = new DesktopSearchMatch("oracle original.txt", path);
            var started = new List<string>();
            bool succeeds = true;
            int errors = 0;
            // Only the static icon is needed by this detached result's XAML.
            var icon = new DrawingImage(); icon.Freeze();
            var resources = new ResourceDictionary { ["NullIcon"] = icon };
            var result = new SearchResult(p => { started.Add(p); return succeeds; }, () => errors++, resources) { DataContext = match };
            result.Measure(new Size(400, 100)); result.Arrange(new Rect(0, 0, 400, 100));
            var row = Assert.IsType<MenuItem>(result.Content);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            BindingOperations.GetBindingExpression(row, MenuItem.CommandParameterProperty)?.UpdateTarget();
            Assert.Same(match, row.CommandParameter);
            row.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, row));
            Assert.Equal(new[] { path }, started); Assert.Equal(0, errors);
            succeeds = false;
            row.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, row));
            Assert.Equal(new[] { path, path }, started); Assert.Equal(1, errors);
            result.DataContext = "not a file result";
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            BindingOperations.GetBindingExpression(row, MenuItem.CommandParameterProperty)?.UpdateTarget();
            Assert.Equal("not a file result", row.CommandParameter);
            row.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, row));
            Assert.Equal(new[] { path, path }, started); Assert.Equal(1, errors);
        });

        internal static void Shortcut(string path, string arguments, string icon)
        {
            object shell = null, shortcut = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                shortcut = ((dynamic)shell).CreateShortcut(path);
                dynamic link = shortcut;
                link.TargetPath = @"C:\Synthetic\Code.exe"; link.Arguments = arguments; link.IconLocation = icon + ",0"; link.Save();
            }
            finally
            {
                if (shortcut != null) Marshal.FinalReleaseComObject(shortcut);
                if (shell != null) Marshal.FinalReleaseComObject(shell);
            }
        }
    }
}
