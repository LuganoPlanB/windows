// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Windows.Threading;

namespace PlanBDesktop.Testing
{
    // Console-only workload: no visible window, appbar, or real catalog.
    // Reflection lets the exact same workload measure parent and candidate assemblies.
    internal static partial class SearchBaselineProgram
    {
        private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static Type app, names;
        private static Type sessionType;
        private static object activeSession, pendingInventory;
        private static int notifications;
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (!OperatingSystem.IsWindows() || args.Length != 3 || !new[] { "100", "500", "2000" }.Contains(args[1]))
                    throw new ArgumentException("Usage: host <production-bin> <100|500|2000> <new-output.json>");
                string binaries = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[2]);
                if (File.Exists(output)) throw new IOException("Output already exists.");
                AssemblyLoadContext.Default.Resolving += (context, name) => {
                    string path = Path.Combine(binaries, name.Name + ".dll");
                    return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
                };
                var common = Assembly.LoadFrom(Path.Combine(binaries, "PlanBDesktop.Common.dll"));
                var settingsType = common.GetType("PlanBDesktop.Common.Settings", true);
                object settings = Activator.CreateInstance(settingsType);
                settingsType.GetProperty("Language").SetValue(settings, "en_US");
                object startup = settingsType.GetField("_startup", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                var published = startup.GetType().GetField("published", BindingFlags.NonPublic | BindingFlags.Instance);
                if (published.GetValue(startup) != null) throw new InvalidOperationException("Settings already loaded.");
                Activator.CreateInstance(common.GetType("PlanBDesktop.Common.SettingsConfiguration", true), settings, Array.Empty<string>(),
                    Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(settingsType), typeof(SearchBaselineProgram).GetMethod(nameof(Ignore), BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(settingsType)));
                published.SetValue(startup, settings);
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                var assembly = Assembly.LoadFrom(Path.Combine(binaries, "PlanBDesktop.AppGrabber.dll"));
                app = assembly.GetType("PlanBDesktop.AppGrabber.ApplicationInfo", true);
                names = assembly.GetType("PlanBDesktop.AppGrabber.CatalogApplicationNames", true);
                int count = int.Parse(args[1], CultureInfo.InvariantCulture);
                var source = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(app));
                var categories = Activator.CreateInstance(assembly.GetType("PlanBDesktop.AppGrabber.CategoryList", true), new object[] { false });
                var categoryType = assembly.GetType("PlanBDesktop.AppGrabber.AppCategoryType", true);
                var pins = categories.GetType().GetMethod("GetSpecialCategory").Invoke(categories, new[] { Enum.Parse(categoryType, "QuickLaunch") });
                for (int i = 0; i < count; i++)
                {
                    object item = Activator.CreateInstance(app);
                    Set(item, "Path", $@"C:\Synthetic\Programs\profile-{i:D4}.lnk");
                    Set(item, "Target", i < 20 ? "Code.exe" : $"Synthetic{i % 40:D2}.exe");
                    Set(item, "Name", "Budget-private-2026.xlsx");
                    ((INotifyPropertyChanged)item).PropertyChanged += (_, _) => Interlocked.Increment(ref notifications);
                    if (i < 10) pins.GetType().GetMethod("Add", new[] { app }).Invoke(pins, new[] { item });
                    source.Add(item);
                }
                // Duplicate path objects and captions must not collapse distinct shortcuts.
                for (int i = 0; i < 10; i++)
                {
                    object copy = Activator.CreateInstance(app);
                    Set(copy, "Path", ((string)Get(source[i], "Path")).ToUpperInvariant());
                    Set(copy, "Target", "Code.exe"); Set(copy, "Name", "private-copy"); source.Add(copy);
                }
                sessionType = assembly.GetType("PlanBDesktop.AppGrabber.ApplicationSearchSession");
                if (sessionType != null) activeSession = CreateSession(categories, pins, source, out _);
                var cold = Measure(() => {
                    if (activeSession != null) Complete((System.Threading.Tasks.Task)sessionType.GetMethod("EnsureAsync").Invoke(activeSession, new object[] { CancellationToken.None }));
                    else names.GetMethod("Prepare").Invoke(null, new object[] { source });
                    Search(source, "Code");
                });
                // Settle all metadata tasks and dispatcher invalidations before warm samples.
                foreach (object item in source)
                {
                    object label = names.GetMethod("For", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new[] { item });
                    Complete((System.Threading.Tasks.Task)Get(label, "Pending"));
                }
                Drain();
                var samples = new List<object>();
                string[] queries = { "Code", "Code (2)", "Synthetic", "No such application" };
                foreach (string query in queries)
                {
                    for (int i = 0; i < 25; i++)
                    {
                        int before = notifications;
                        long preparations = Count("PreparationCount"), scans = Count("HarvestCount");
                        string[] result = null;
                        var measured = Measure(() => result = Search(source, query));
                        if (query == "Code (2)" && (result.Length != 1 || result[0] != @"C:\Synthetic\Programs\profile-0001.lnk"))
                            throw new InvalidOperationException("Exact profile oracle failed.");
                        if (query == "Code" && result.Length != 20 || query == "No such application" && result.Length != 0)
                            throw new InvalidOperationException("Result count oracle failed.");
                        samples.Add(new { query, measured, notifications = notifications - before, resultCount = result.Length,
                            preparations = activeSession == null ? 1 : Count("PreparationCount") - preparations,
                            scans = Count("HarvestCount") - scans,
                            resultDigest = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", result)))) });
                        if (activeSession != null && (Count("PreparationCount") != preparations || Count("HarvestCount") != scans))
                            throw new InvalidOperationException("Warm session query performed preparation or discovery.");
                        Drain();
                    }
                }
                long totalPreparations = activeSession == null ? 102 : Count("PreparationCount"), totalScans = Count("HarvestCount");
                ((IDisposable)activeSession)?.Dispose(); activeSession = null;
                var report = new { version = 2, observedAt = DateTime.UtcNow, status = "passed", workload = sessionType == null ? "legacy-production-search" : "production-app-search-session",
                    count, sourceCount = source.Count, culture = CultureInfo.CurrentCulture.Name, uiCulture = CultureInfo.CurrentUICulture.Name,
                    apartment = Thread.CurrentThread.GetApartmentState().ToString(), runtime = RuntimeInformation.FrameworkDescription,
                    os = RuntimeInformation.OSDescription, processArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
                    production = new[] { "PlanBDesktop.AppGrabber.dll", "PlanBDesktop.Common.dll", "PlanBDesktop.MenuBar.dll", "PlanBDesktop.MenuBarExtensions.dll", "PlanBDesktop.Infrastructure.dll", "ManagedShell.dll", "ffssw.dll" }
                        .Select(p => new { name = p, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(binaries, p)))) }),
                    coldPreparationAndFirstQuery = cold, warm = samples, files = FileWorkload(binaries), programs = FirstOpen(binaries, settings, source),
                    scanCount = totalScans, scanCoverage = "session harvest calls counted; synthetic source, no native discovery cost measured",
                    preparationCount = totalPreparations, preparationCoverage = sessionType == null ? "parent source-derived: explicit Prepare + one Prepare per 101 Search calls" : "actual production session PreparationCount; warm deltas asserted zero",
                    limitations = "No visible popup, UIA, native launch or real shell inventory. Separate cold descriptor and detached Programs first-open/refresh samples are retained. The synthetic provider does no shell scan; native popup rendering/keyboard focus remain unmeasured." };
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        private static void Ignore<T>(T value) { }
        private static void SettleNames(IEnumerable source)
        {
            foreach (object item in source)
            {
                object label = names.GetMethod("For", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new[] { item });
                Complete((System.Threading.Tasks.Task)Get(label, "Pending"));
            }
            Drain();
        }
        private static void Complete(System.Threading.Tasks.Task task)
        {
            Until(() => task.IsCompleted, "async-work-timeout");
            task.GetAwaiter().GetResult();
        }
        private static void Until(Func<bool> ready, string id)
        {
            var deadline = Stopwatch.StartNew();
            while (!ready())
            {
                if (deadline.Elapsed > TimeSpan.FromSeconds(30)) throw new InvalidOperationException(id);
                Drain();
            }
        }
        private static object FileWorkload(string binaries)
        {
            string root = Path.Combine(Path.GetTempPath(), "planb-search-measure-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            IDisposable index = null;
            try
            {
                for (int i = 0; i < 45; i++) File.WriteAllText(Path.Combine(root, $"oracle-{i:D2}.txt"), "not-searchable-content");
                var type = Assembly.LoadFrom(Path.Combine(binaries, "PlanBDesktop.MenuBarExtensions.dll"))
                    .GetType("PlanBDesktop.MenuBarExtensions.DesktopSearchIndex", true);
                index = (IDisposable)Activator.CreateInstance(type, Instance, null, new object[] { root, null, false, null }, CultureInfo.InvariantCulture);
                var cold = Measure(() => ((System.Threading.Tasks.Task)type.GetMethod("BuildAsync", Instance).Invoke(index, null)).GetAwaiter().GetResult());
                var samples = new List<object>();
                foreach (int limit in new[] { 8, 40, 72 })
                    for (int i = 0; i < 25; i++)
                    {
                        object page = null;
                        var measured = Measure(() => {
                            var task = (System.Threading.Tasks.Task)type.GetMethod("SearchAsync", Instance).Invoke(index, new object[] { "oracle", limit, CancellationToken.None });
                            task.GetAwaiter().GetResult(); page = Get(task, "Result");
                        });
                        var paths = ((IEnumerable)Get(page, "Matches")).Cast<object>().Select(m => Path.GetRelativePath(root, (string)Get(m, "Path"))).ToArray();
                        if (paths.Length != Math.Min(limit, 45) || (bool)Get(page, "HasMore") != (limit < 45))
                            throw new InvalidOperationException("File paging oracle failed.");
                        samples.Add(new { limit, measured, resultCount = paths.Length, hasMore = Get(page, "HasMore"),
                            resultDigest = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", paths)))) });
                    }
                return new { coldBuild = cold, warm = samples, scope = "45 owned files; index worker allocations excluded from STA allocation counter" };
            }
            finally { index?.Dispose(); Directory.Delete(root, true); }
        }
        private static void Set(object value, string property, object content) => value.GetType().GetProperty(property).SetValue(value, content);
        private static object Get(object value, string property) => value.GetType().GetProperty(property, Instance).GetValue(value);
        private static long Count(string property) => activeSession == null ? 0 : (long)Get(activeSession, property);
        private static string[] Search(object source, string query) => ((IEnumerable)(activeSession == null ? names.GetMethod("Search").Invoke(null, new[] { source, query, (object)50 }) :
            sessionType.GetMethod("Search").Invoke(activeSession, new object[] { query, 50 })))
            .Cast<object>().Select(item => (string)Get(item, "Path")).ToArray();
        private static object CreateSession(object categories, object pins, object source, out BaselineCatalogProxy proxy)
        {
            object provider = DispatchProxy.Create(app.Assembly.GetType("PlanBDesktop.AppGrabber.IAppGrabber", true), typeof(BaselineCatalogProxy));
            proxy = (BaselineCatalogProxy)provider; proxy.Categories = categories; proxy.Pins = pins; proxy.Apps = source;
            pendingInventory = source;
            var constructor = sessionType.GetConstructors().Single();
            var callback = Delegate.CreateDelegate(constructor.GetParameters()[2].ParameterType,
                typeof(SearchBaselineProgram).GetMethod(nameof(SyntheticHarvest), BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(app));
            return constructor.Invoke(new object[] { provider, Dispatcher.CurrentDispatcher, callback });
        }
        private static System.Threading.Tasks.Task<IReadOnlyList<T>> SyntheticHarvest<T>(CancellationToken token)
        { token.ThrowIfCancellationRequested(); return System.Threading.Tasks.Task.FromResult((IReadOnlyList<T>)pendingInventory); }
        private static object Measure(Action action)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(), started = Stopwatch.GetTimestamp();
            action();
            return new { milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds, uiThreadAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated };
        }
        private static void Drain()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
    }
}
