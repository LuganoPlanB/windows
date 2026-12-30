// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Hosting;
using System.Reflection;
using System.Runtime.InteropServices;
using System.IO;
using System.Diagnostics;
using System.Xml.Linq;
using System.Security.Cryptography;
using PlanBDesktop.Common;
using PlanBDesktop.Services;
using PlanBDesktop.Infrastructure.Services;
using PlanBDesktop.Application.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace PlanBDesktop.Tests
{
    [CollectionDefinition("Lifecycle", DisableParallelization = true)]
    public class LifecycleCollection { }

    [Collection("Lifecycle")]
    public class LifecycleTests
    {
        private readonly ITestOutputHelper output;
        public LifecycleTests(ITestOutputHelper output) => this.output = output;
        private const string ChildGuard = "PLANB_LIFECYCLE_TEST_CHILD";
        private const string ApplicationTest = "PlanBDesktop.Tests.LifecycleTests.RealApplicationCancellationAndFinalExitRespectDispatcherAndServiceLifetime";
        private sealed class Host : IHost, IServiceProvider, IExtensionService
        {
            public readonly List<string> Calls = new List<string>();
            public int Owner;
            public int DisposeThread;
            public DesktopReloadEndpoint ReloadEndpoint;
            public string ReloadPipe;
            public Task<DesktopReloadResult> ReloadClient;
            public Task<DesktopReloadResult> QueuedReload;
            public int ReloadApplications;
            private DispatcherProcessingDisabled? transportStopBlock;
            public IServiceProvider Services => this;
            public object GetService(Type type)
            {
                if (type == typeof(DesktopReloadEndpoint))
                {
                    Calls.Add("reload endpoint stop");
                    transportStopBlock = Dispatcher.CurrentDispatcher.DisableProcessing();
                    return ReloadEndpoint;
                }
                if (type == typeof(DesktopConfigurationService))
                {
                    Calls.Add("configuration stop");
                    // Closing the endpoint must not pump or await the queued UI
                    // publication. All pipe operations must settle first.
                    try
                    {
                        Assert.False(QueuedReload.IsCompleted);
                        Assert.True(ReloadClient.Wait(TimeSpan.FromSeconds(2)));
                        Assert.NotEqual(DesktopReloadStatus.Applied, ReloadClient.Result.Status);
                        Assert.False(QueuedReload.IsCompleted);
                        var replacement = new DesktopReloadServer(_ => Task.FromResult(new DesktopReloadResult(DesktopReloadStatus.Failed)), ReloadPipe);
                        replacement.DisposeAsync().AsTask().GetAwaiter().GetResult();
                        Calls.Add("reload transport settled");
                    }
                    finally { transportStopBlock?.Dispose(); transportStopBlock = null; }
                    return null;
                }
                return type == typeof(IExtensionService) ? this : null;
            }
            public Task StartAsync(CancellationToken token = default) => Task.CompletedTask;
            public async Task StopAsync(CancellationToken token = default)
            {
                Calls.Add("host stop");
                if (ReloadEndpoint != null) await ReloadEndpoint.StopAsync(token);
                await Dispatcher.Yield();
                if (QueuedReload != null)
                    try { await QueuedReload; }
                    catch (OperationCanceledException) { }
                Calls.Add("host settled");
            }
            public void Dispose() { ReloadEndpoint?.Dispose(); DisposeThread = Environment.CurrentManagedThreadId; Calls.Add("dispose"); }
            public void Start() { }
            public void Stop() => Calls.Add("extensions");
        }

        private sealed class ApplicationProbe : PlanBApplication
        {
            public ApplicationProbe(Host host, LifecycleShutdown shutdown, Action terminate)
                : base(host, shutdown, () => host.Calls.Add("flush"), () => host.Calls.Add("restore"), terminate) { }
            public void Session(SessionEndingCancelEventArgs args) => base.OnSessionEnding(args);
            public void ExitNow(ExitEventArgs args) => base.OnExit(args);
            protected override void OnStartup(StartupEventArgs args) { }
        }

        [Fact]
        public async Task RealApplicationCancellationAndFinalExitRespectDispatcherAndServiceLifetime()
        {
            string assembly = typeof(LifecycleTests).Assembly.Location;
            string expectedGuard = assembly + "|" + typeof(LifecycleTests).Assembly.ManifestModule.ModuleVersionId.ToString("N");
            string guard = Environment.GetEnvironmentVariable(ChildGuard);
            if (guard != null)
            {
                Assert.Equal(expectedGuard, guard);
                RunRealApplicationProbe();
                return;
            }
            Assert.Null(System.Windows.Application.Current);
            AssertCompiledThemeLoads();
            string receipts = Path.Combine(Path.GetTempPath(), "PlanB-Lifecycle-Child-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(receipts);
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(assembly)
            };
            foreach (string argument in new[] { "vstest", assembly, "/TestCaseFilter:FullyQualifiedName=" + ApplicationTest,
                "/Logger:trx;LogFileName=isolated.trx", "/ResultsDirectory:" + receipts }) start.ArgumentList.Add(argument);
            start.Environment[ChildGuard] = expectedGuard;
            // Do not collect/instrument again: the child loads the same already
            // instrumented binaries and its ProcessExit tracker merges hit files.
            using var child = Process.Start(start);
            Assert.NotNull(child);
            using var stdout = File.Create(Path.Combine(receipts, "stdout.log"));
            using var stderr = File.Create(Path.Combine(receipts, "stderr.log"));
            var copies = Task.WhenAll(child.StandardOutput.BaseStream.CopyToAsync(stdout), child.StandardError.BaseStream.CopyToAsync(stderr));
            try
            {
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45));
            }
            finally
            {
                if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                await copies.WaitAsync(TimeSpan.FromSeconds(5));
            }
            string trx = Path.Combine(receipts, "isolated.trx");
            output.WriteLine("Isolated lifecycle receipts: " + receipts);
            Assert.True(File.Exists(trx), "isolated-lifecycle-trx-missing");
            Assert.InRange(new FileInfo(trx).Length, 1, 1024 * 1024);
            var document = XDocument.Load(trx); var ns = document.Root.Name.Namespace;
            var counters = document.Root.Element(ns + "ResultSummary").Element(ns + "Counters");
            Assert.Equal("1", (string)counters.Attribute("executed")); Assert.Equal("1", (string)counters.Attribute("total"));
            Assert.Equal("0", (string)counters.Attribute("notExecuted"));
            var result = Assert.Single(document.Root.Element(ns + "Results").Elements(ns + "UnitTestResult"));
            Assert.Equal(ApplicationTest, (string)result.Attribute("testName"));
            output.WriteLine("Isolated lifecycle TRX SHA256: " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(trx))));
            output.WriteLine("Isolated lifecycle exit={0} outcome={1} failed={2}", child.ExitCode, (string)result.Attribute("outcome"), (string)counters.Attribute("failed"));
            string message = (string)result.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message");
            if (message?.StartsWith("Assert.Null() Failure", StringComparison.Ordinal) == true && message.Contains(nameof(ApplicationProbe), StringComparison.Ordinal))
                output.WriteLine("isolated-lifecycle-application-current-not-cleared");
            if (message?.Contains("isolated-lifecycle-reload-endpoint-stage-missing", StringComparison.Ordinal) == true)
                output.WriteLine("isolated-lifecycle-reload-endpoint-shutdown-order");
            Assert.Equal(0, child.ExitCode); Assert.Equal("0", (string)counters.Attribute("failed"));
            Assert.Equal("1", (string)counters.Attribute("passed")); Assert.Equal("Passed", (string)result.Attribute("outcome"));
            Assert.Equal("Completed", (string)document.Root.Element(ns + "ResultSummary").Attribute("outcome"));
            Assert.Null(System.Windows.Application.Current);
            AssertCompiledThemeLoads();
            BindingRegistrationTests.AssertCallingDispatcherBindingLifetime();
        }

        private static void AssertCompiledThemeLoads()
        {
            var resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") };
            Assert.NotNull(resources["TaskListMenuIcon"]);
            Assert.IsType<double>(resources["MediumFontSize"]);
        }

        private static void RunRealApplicationProbe()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                ApplicationProbe app = null;
                try
                {
                    var host = new Host { Owner = Environment.CurrentManagedThreadId };
                    var deadline = new Deadline();
                    int armed = 0;
                    int killed = 0;
                    var shutdown = new LifecycleShutdown(_ => { armed++; return deadline; }, _ => { }, () => killed++);
                    app = new ApplicationProbe(host, shutdown, () => killed++);
                    app.SessionEnding += (_, args) => args.Cancel = true;
                    var session = (SessionEndingCancelEventArgs)Activator.CreateInstance(typeof(SessionEndingCancelEventArgs),
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                        new object[] { ReasonSessionEnding.Logoff }, null);
                    app.Session(session);
                    Assert.True(session.Cancel);
                    Assert.False(app.IsShuttingDown);
                    Assert.Equal(0, armed);
                    Assert.Empty(host.Calls);
                    AssertThemeSelection(app);
                    var queued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    host.ReloadPipe = "PlanB.lifecycle.reload." + Guid.NewGuid().ToString("N");
                    host.ReloadEndpoint = new DesktopReloadEndpoint(token =>
                    {
                        host.QueuedReload = app.Dispatcher.InvokeAsync(() =>
                        {
                            token.ThrowIfCancellationRequested();
                            host.ReloadApplications++;
                            return new DesktopReloadResult(DesktopReloadStatus.Applied, new string('A', 64));
                        }, DispatcherPriority.Background).Task;
                        queued.SetResult();
                        return host.QueuedReload;
                    }, host.ReloadPipe);
                    host.ReloadEndpoint.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                    host.ReloadClient = DesktopReloadClient.RequestAsync(host.ReloadPipe, DesktopReloadClient.Session, CancellationToken.None);
                    using (app.Dispatcher.DisableProcessing()) Assert.True(queued.Task.Wait(TimeSpan.FromSeconds(5)));
                    app.Exit += (_, _) => host.Calls.Add("exit callbacks");
                    bool lateCallback = false;
                    app.Dispatch(() => lateCallback = true);
                    var exit = (ExitEventArgs)Activator.CreateInstance(typeof(ExitEventArgs),
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[] { 0 }, null);
                    app.ExitNow(exit);
                    app.ExitNow(exit);
                    Assert.True(host.Calls.Contains("reload endpoint stop"), "isolated-lifecycle-reload-endpoint-stage-missing");
                    Assert.True(host.Calls.Contains("reload transport settled"), "isolated-lifecycle-reload-transport-not-settled");
                    Assert.Equal(new[] { "exit callbacks", "reload endpoint stop", "configuration stop", "reload transport settled", "flush", "restore", "extensions", "host stop", "host settled", "dispose" }, host.Calls);
                    Assert.Equal(0, host.ReloadApplications);
                    Assert.False(lateCallback);
                    Assert.Equal(host.Owner, host.DisposeThread);
                    Assert.Equal(1, armed);
                    Assert.True(deadline.Disarmed);
                    Assert.Equal(0, killed);
                }
                catch (Exception ex) { failure = ex; }
                finally
                {
                    try { ShutdownAndDrain(app); }
                    catch (Exception error) { failure ??= error; }
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
            Assert.Null(failure);
            // The application lived on another STA. A queued but unprocessed
            // Shutdown leaves Current pointing at that thread after it exits.
            Assert.Null(System.Windows.Application.Current);
            BindingRegistrationTests.AssertCallingDispatcherBindingLifetime();
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateHardLink(string link, string target, IntPtr reserved);

        private sealed class ThemeLog : ILogger<PlanBApplicationThemeService>
        {
            public string Error { get; set; }
            public int Warnings { get; private set; }
            public int AccentWatchFailures { get; private set; }

            public bool IsEnabled(LogLevel level) => true;
            public IDisposable BeginScope<T>(T state) where T : notnull => null;
            public void Log<T>(LogLevel level, EventId id, T state, Exception error, Func<T, Exception, string> format)
            {
                if (level == LogLevel.Error) Error = format(state, error);
                if (level == LogLevel.Warning)
                {
                    Warnings++;
                    if (format(state, error).StartsWith("Unable to follow Windows accent changes", StringComparison.Ordinal))
                        AccentWatchFailures++;
                }
            }
        }

        private static void AssertThemeSelection(PlanBApplication app)
        {
            string directory = Path.Combine(Path.GetTempPath(), "PlanB-Lifecycle-Themes-" + Guid.NewGuid().ToString("N"));
            string[] locations = { Path.Combine(directory, "first"), Path.Combine(directory, "second"), Path.Combine(directory, "linked") };
            string first = Path.Combine(locations[0], "Themes");
            string second = Path.Combine(locations[1], "Themes");
            const string empty = """<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" />""";
            const string relative = """
                <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                  <ResourceDictionary.MergedDictionaries>
                    <ResourceDictionary Source="support/child.xaml" />
                  </ResourceDictionary.MergedDictionaries>
                </ResourceDictionary>
                """;
            string valid = Path.Combine(first, "valid.xaml");
            string broken = Path.Combine(first, "broken.xaml");
            string vanished = Path.Combine(first, "vanished.xaml");
            string replaced = Path.Combine(first, "replaced.xaml");
            string badMetadata = Path.Combine(first, "wrong-metadata.xaml");
            var attempted = new List<string>();
            var opened = new List<string>();
            try
            {
                string support = Path.Combine(first, "support");
                Directory.CreateDirectory(support);
                Directory.CreateDirectory(second);
                File.WriteAllText(Path.Combine(support, "child.xaml"), """
                    <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                      <SolidColorBrush x:Key="HostedRelativeBrush" Color="Red" />
                    </ResourceDictionary>
                    """);
                File.WriteAllText(valid, relative);
                File.WriteAllText(Path.Combine(second, "VALID.xaml"), empty);
                File.WriteAllText(Path.Combine(second, "second-only.XAML"), empty);
                string dotted = Path.Combine(first, "dotted.v2.xaml");
                File.WriteAllText(dotted, relative);
                File.WriteAllText(vanished, empty);
                File.WriteAllText(replaced, empty);
                File.WriteAllText(broken, "<ResourceDictionary malformed");
                File.WriteAllText(badMetadata, """
                    <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                      <SolidColorBrush x:Key="FollowThemeColors" Color="Red" />
                    </ResourceDictionary>
                    """);
                File.WriteAllText(Path.Combine(first, "Default.xaml"), empty);
                File.WriteAllText(Path.Combine(first, "double.xaml.xaml"), empty);
                File.WriteAllText(Path.Combine(first, "ignored.xamlx"), empty);
                string target = Path.Combine(directory, "other");
                string otherThemes = Path.Combine(target, "Themes");
                Directory.CreateDirectory(otherThemes);
                string other = Path.Combine(otherThemes, "outside.xaml");
                File.WriteAllText(other, empty);
                File.CreateSymbolicLink(Path.Combine(second, "linked-file.xaml"), other);
                string alias = Path.Combine(second, "same-file.xaml");
                Assert.True(CreateHardLink(alias, other, IntPtr.Zero), "Hard link fixture error " + Marshal.GetLastWin32Error());
                Directory.CreateSymbolicLink(locations[2], target);

                var invalidSettings = new Settings { Theme = "double.xaml.xaml" };
                using (var migration = new PlanBApplicationThemeService(NullLogger<PlanBApplicationThemeService>.Instance,
                    invalidSettings, locations, PlanBApplicationThemeService.OpenThemeFile))
                    Assert.Equal("double.xaml.xaml", invalidSettings.Theme);
                var settings = new Settings { Theme = "valid.XAML" };
                var log = new ThemeLog();
                using var themes = new PlanBApplicationThemeService(log, settings, locations, path =>
                    {
                        attempted.Add(path);
                        if (path == vanished) File.Delete(path);
                        if (path == replaced)
                        {
                            File.Delete(path);
                            File.CreateSymbolicLink(path, other);
                        }
                        Stream stream = PlanBApplicationThemeService.OpenThemeFile(path);
                        if (stream != null) opened.Add(path);
                        return stream;
                    });
                Assert.Equal("valid", settings.Theme);
                Assert.Equal(new[] { "Default", "broken", "dotted.v2", "replaced", "second-only", "valid", "vanished", "wrong-metadata" },
                    themes.GetThemes());

                StartSelection("compiled");
                themes.SetTheme("dEfAuLt.XAML");
                Assert.NotNull(app.Resources["TaskListMenuIcon"]);
                Assert.False(LifecycleRecovery.Current.IsRecovery);
                Assert.Empty(attempted);

                foreach (var (name, expectedPath) in new (string Name, string Path)[]
                {
                    ("missing", null),
                    ("nested/child", null),
                    ("outside", null),
                    ("linked-file", null),
                    (invalidSettings.Theme, null),
                    ("same-file", alias),
                    ("vanished", vanished),
                    ("replaced", replaced),
                })
                {
                    string journal = StartSelection("fallback-" + Guid.NewGuid().ToString("N"));
                    themes.SetTheme(name);
                    if (expectedPath == null) Assert.Empty(attempted);
                    else Assert.Equal(expectedPath, Assert.Single(attempted));
                    Assert.Empty(opened);
                    Assert.False(LifecycleRecovery.Current.IsRecovery);
                    Assert.NotNull(app.Resources["TaskListMenuIcon"]);
                    Assert.Null(log.Error);
                    Assert.DoesNotContain("theme load failed", File.ReadAllText(journal));
                }

                StartSelection("dotted");
                themes.SetTheme("dotted.v2");
                Assert.Equal(dotted, Assert.Single(opened));
                Assert.NotNull(app.Resources["HostedRelativeBrush"]);
                settings.Theme = "kept-even-when-missing";
                Assert.Equal("kept-even-when-missing", settings.Theme);
                Assert.False(LifecycleRecovery.Current.IsRecovery);
                Assert.Null(app.Resources["HostedRelativeBrush"]);
                Assert.NotNull(app.Resources["TaskListMenuIcon"]);
                Assert.Equal(9, log.Warnings);

                StartSelection("second-root");
                themes.SetTheme("SECOND-ONLY");
                Assert.Equal(Path.Combine(second, "second-only.XAML"), Assert.Single(opened));
                Assert.False(LifecycleRecovery.Current.IsRecovery);

                string malformedJournal = StartSelection("malformed");
                themes.SetTheme("VaLiD.Xaml");
                Assert.Equal(valid, Assert.Single(attempted));
                Assert.Equal(valid, Assert.Single(opened));
                Assert.False(LifecycleRecovery.Current.IsRecovery);
                Assert.Equal(System.Windows.Media.Colors.Red,
                    Assert.IsType<System.Windows.Media.SolidColorBrush>(app.Resources["HostedRelativeBrush"]).Color);
                using (var released = File.Open(valid, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.True(released.CanWrite);
                var retained = System.Linq.Enumerable.ToArray(app.Resources.MergedDictionaries);

                themes.SetTheme("broken");
                Assert.Equal(new[] { valid, broken }, attempted);
                Assert.Equal(new[] { valid, broken }, opened);
                Assert.True(LifecycleRecovery.Current.IsRecovery);
                Assert.Equal(retained, app.Resources.MergedDictionaries);
                Assert.Contains("theme load failed", File.ReadAllText(malformedJournal));
                using (var released = File.Open(broken, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.True(released.CanWrite);

                int records = File.ReadAllLines(malformedJournal).Length;
                themes.SetTheme("valid");
                Assert.Equal(new[] { valid, broken }, attempted);
                Assert.Equal(records, File.ReadAllLines(malformedJournal).Length);

                string rollbackJournal = StartSelection("rollback");
                themes.SetTheme("wrong-metadata");
                Assert.Equal(badMetadata, Assert.Single(opened));
                Assert.True(LifecycleRecovery.Current.IsRecovery);
                Assert.Equal(retained, app.Resources.MergedDictionaries);
                Assert.Contains("theme load failed", File.ReadAllText(rollbackJournal));

                foreach (string shipped in new[] { "Flat", "White", "Flat Accent" })
                {
                    StartSelection(shipped);
                    string file = Path.Combine(first, shipped + ".xaml");
                    File.Copy(Path.Combine(AppContext.BaseDirectory, "Themes", shipped + ".xaml"), file);
                    Assert.Contains(shipped, themes.GetThemes());
                    themes.SetTheme("Default");
                    themes.SetTheme(shipped);
                    Assert.Equal(file, Assert.Single(opened));
                    Assert.False(LifecycleRecovery.Current.IsRecovery, log.Error);
                    Assert.True(app.Resources.MergedDictionaries[1].Contains("MenuBarBackground"), shipped);
                }
                int accentWatchFailures = log.AccentWatchFailures;
                Assert.InRange(accentWatchFailures, 0, 1);
                themes.SetTheme("Default");
                Assert.DoesNotContain(app.Resources.MergedDictionaries, dictionary => dictionary.Contains("FollowThemeColors"));
                themes.SetTheme("Flat Accent");
                Assert.False(LifecycleRecovery.Current.IsRecovery, log.Error);
                Assert.Equal(accentWatchFailures, log.AccentWatchFailures);
                Assert.Equal(new[] { Path.Combine(first, "Flat Accent.xaml"), Path.Combine(first, "Flat Accent.xaml") }, opened);
                Assert.True(app.Resources.MergedDictionaries[1].Contains("FollowThemeColors"));

                string StartSelection(string name)
                {
                    attempted.Clear();
                    opened.Clear();
                    log.Error = null;
                    string recovery = Path.Combine(directory, "recovery", name);
                    LifecycleRecovery.Current = new LifecycleRecovery(recovery, () => DateTime.UtcNow);
                    return Path.Combine(recovery, "lifecycle.jsonl");
                }
            }
            finally
            {
                app.Resources.MergedDictionaries.Clear();
                LifecycleRecovery.Current = null;
                Directory.Delete(directory, recursive: true);
            }
        }

        private static void ShutdownAndDrain(System.Windows.Application app)
        {
            if (app == null) return;
            var dispatcher = app.Dispatcher;
            dispatcher.VerifyAccess();
            app.Shutdown();
            var frame = new DispatcherFrame(); bool timedOut = false;
            var deadline = new DispatcherTimer(DispatcherPriority.Send, dispatcher) { Interval = TimeSpan.FromSeconds(5) };
            deadline.Tick += (_, _) => { timedOut = true; frame.Continue = false; };
            // WPF's normal-priority ShutdownCallback must settle before idle.
            dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            deadline.Start();
            try { if (!dispatcher.HasShutdownStarted) Dispatcher.PushFrame(frame); }
            finally { deadline.Stop(); if (!dispatcher.HasShutdownStarted) dispatcher.InvokeShutdown(); }
            Assert.False(timedOut);
            Assert.Null(System.Windows.Application.Current);
            Assert.True(dispatcher.HasShutdownFinished);
        }

        private sealed class App : IPlanBApplication
        {
            public List<IMenuItem> PlanBMenu { get; } = new List<IMenuItem>();
            public List<IShellExtension> Extensions { get; } = new List<IShellExtension>();
            public List<IMenuBarExtension> MenuBarExtensions { get; } = new List<IMenuBarExtension>();
            public List<IMenuItem> Places { get; } = new List<IMenuItem>();
            public string AppVersion => "test";
            public bool IsShuttingDown => false;
            public void ExitPlanB() { }
            public void RestartPlanB() { }
            public int Run() => 0;
            public void Dispatch(Action action) => action();
        }

        private sealed class Extension : IShellExtension
        {
            public bool FailStart;
            public bool FailStop;
            public int Stops;
            public void Start() { if (FailStart) throw new Exception("start"); }
            public void Stop() { Stops++; if (FailStop) throw new Exception("stop"); }
        }

        [Fact]
        public void PartialInitializationAndFailingExtensionDoNotSkipOtherExtensions()
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
            LifecycleRecovery.Current = new LifecycleRecovery(directory, () => DateTime.UtcNow);
            var app = new App();
            var first = new Extension { FailStart = true, FailStop = true };
            var second = new Extension();
            var service = new ExtensionService(app, NullLogger<ExtensionService>.Instance, new[] { first, second });
            service.Start();
            Assert.True(LifecycleRecovery.Current.IsRecovery);
            Assert.Single(app.Extensions);
            service.Stop();
            service.Stop();
            service.Start();
            Assert.Empty(app.Extensions);
            Assert.Equal(1, first.Stops);
            Assert.Equal(1, second.Stops);
            }
            finally { LifecycleRecovery.Current = null; Directory.Delete(directory, true); }
        }
        private sealed class Deadline : IDisposable
        {
            public bool Disarmed;
            public void Dispose() => Disarmed = true;
        }

        [Fact]
        public void OverlappingExitCannotDisposeWhileStopIsHeld()
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            int stops = 0;
            int disposals = 0;
            bool released = false;
            var shutdown = new LifecycleShutdown(_ => new Deadline(), _ => { }, () => { });
            var first = Task.Run(() => shutdown.Stop(("stop", () =>
            {
                Interlocked.Increment(ref stops);
                entered.Set();
                released = release.Wait(TimeSpan.FromSeconds(5));
            }), ("dispose", () => Interlocked.Increment(ref disposals))));
            try
            {
                Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
                shutdown.Stop(("dispose", () => Interlocked.Increment(ref disposals)));
                Assert.Equal(0, Volatile.Read(ref disposals));
            }
            finally
            {
                release.Set();
                Assert.True(first.Wait(TimeSpan.FromSeconds(5)));
            }
            Assert.True(released);
            Assert.Equal(1, stops);
            Assert.Equal(1, disposals);
        }

        [Fact]
        public void ReentryAndRepeatedExitStopAndDisposeExactlyOnceInOrder()
        {
            var observed = new List<string>();
            var deadline = new Deadline();
            Action expire = null;
            var shutdown = new LifecycleShutdown(callback => { expire = callback; return deadline; }, _ => { },
                () => observed.Add("terminate"));
            shutdown.Stop(
                ("flush", () => observed.Add("flush")),
                ("restore", () => observed.Add("restore")),
                ("stop", () => { observed.Add("stop"); shutdown.Stop(("nested", () => observed.Add("nested"))); }),
                ("dispose", () => observed.Add("dispose")));
            shutdown.Stop(("again", () => observed.Add("again")));
            expire(); // A queued timer callback after disarming is harmless.
            Assert.True(deadline.Disarmed);
            Assert.Equal(new[] { "flush", "restore", "stop", "dispose" }, observed);
        }

        [Fact]
        public void FailingStageAndDiagnosticsDoNotSkipRemainingCleanup()
        {
            int disposals = 0;
            var deadline = new Deadline();
            var shutdown = new LifecycleShutdown(_ => deadline, _ => throw new Exception("logger"), () => { });
            shutdown.Stop(("extension", () => throw new Exception("extension")), ("dispose", () => disposals++));
            Assert.Equal(1, disposals);
            Assert.True(deadline.Disarmed);
        }

        [Fact]
        public void DeadlineEscalatesWhileCallbackIsActiveWithoutConcurrentDisposal()
        {
            Action expire = null;
            bool active = false;
            int terminations = 0;
            int disposals = 0;
            bool activeAtTermination = false;
            int disposalsAtTermination = -1;
            var shutdown = new LifecycleShutdown(callback => { expire = callback; return new Deadline(); }, _ => { }, () =>
            {
                activeAtTermination = active;
                disposalsAtTermination = disposals;
                terminations++;
            });
            shutdown.Stop(("slow extension", () => { active = true; expire(); active = false; }),
                ("dispose", () => disposals++));
            expire();
            Assert.Equal(1, terminations);
            Assert.True(activeAtTermination);
            Assert.Equal(0, disposalsAtTermination);
            Assert.Equal(1, disposals);
        }
    }
}
