// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.MenuBarExtensions;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public class SearchFileFocusTests
    {
        [Theory]
        [InlineData(false)] [InlineData(true)]
        public Task BuildFocusDoesNotWaitForOrReturnAfterPendingQuery(bool completeQuery) => Exercise(completeQuery, null);
        [Theory]
        [InlineData(false)] [InlineData(true)]
        public Task PendingBuildCannotRefocusAfterNewModeOrClose(bool close) => Exercise(true, close);

        private static Task Exercise(bool completeQuery, bool? supersede) => MenuSourcesTests.OnSta(async () =>
        {
            _ = System.IO.Packaging.PackUriHelper.Create(new Uri("http://planb.synthetic.invalid/"));
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(System.Windows.Application).TypeHandle);
            var resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml") };
            string root = Path.Combine(Path.GetTempPath(), "planb-focus-order-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "oracle.txt"), "");
            var catalog = DispatchProxy.Create<IAppGrabber, SearchCatalog>(); ((SearchCatalog)(object)catalog).Categories = new CategoryList();
            using var apps = new ApplicationSearchSession(catalog, Dispatcher.CurrentDispatcher, _ => Task.FromResult<IReadOnlyList<ApplicationInfo>>(Array.Empty<ApplicationInfo>()));
            using var index = new DesktopSearchIndex(root);
            var query = new TaskCompletionSource<DesktopSearchPage>(TaskCreationOptions.RunContinuationsAsynchronously); int calls = 0;
            var view = new Search(null, index, apps, (_, _, _) => { calls++; return query.Task; }, resources: resources);
            var text = (TextBox)view.FindName("searchStr"); var build = (Button)view.FindName("btnBuildIndex");
            var handler = new HandlerCompletion();
            try
            {
                text.Text = "oracle"; await view.BeginSearchAsync(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(text.IsEnabled);
                using var posted = new FocusPosts(view);
                handler.Invoke(() => build.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, build)));
                Assert.Equal(1, handler.Started);
                await Until(() => index.IsBuilt && !index.IsBuilding && calls >= 2);
                Assert.True(text.IsEnabled); Assert.Equal(Visibility.Collapsed, build.Visibility); Assert.False(query.Task.IsCompleted);
                if (!completeQuery)
                {
                    Assert.True(posted.Priorities.Count > 0 && posted.Priorities.All(value => value == DispatcherPriority.Input),
                        $"search-file-focus-order:ready-before-query; requests={posted.Priorities.Count}; handler={handler.Started}/{handler.Finished}");
                }
                else
                {
                    if (supersede == true) view.CloseSearch();
                    else if (supersede == false) { ((ComboBox)view.FindName("searchMode")).SelectedIndex = 1; await view.RefreshResultsAsync(); }
                    int before = posted.Priorities.Count;
                    query.SetResult(new DesktopSearchPage(Array.Empty<DesktopSearchMatch>(), false));
                    // A dispatcher idle marker alone can overtake a continuation
                    // not yet posted by RunContinuationsAsynchronously. Wait for
                    // the actual async-void build handler, then its focus callback.
                    await handler.Completed.WaitAsync(TimeSpan.FromSeconds(10));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.Equal(1, handler.Finished);
                    Assert.True(posted.AllCompleted, "file-focus-request-not-drained");
                    Assert.True(posted.Priorities.Count == before, $"search-file-focus-order:no-late-focus; before={before}; after={posted.Priorities.Count}; handler={handler.Started}/{handler.Finished}; callbacksDrained={posted.AllCompleted}");
                    if (supersede == true) Assert.False(view.IsOpen);
                    if (supersede == false) Assert.True(view.IsAppMode);
                }
            }
            finally
            {
                view.Stop(); query.TrySetResult(new DesktopSearchPage(Array.Empty<DesktopSearchMatch>(), false));
                if (handler.Started > 0) await handler.Completed.WaitAsync(TimeSpan.FromSeconds(10));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); Directory.Delete(root, true);
            }
        });
        private static async Task Until(Func<bool> condition)
        {
            var end = DateTime.UtcNow.AddSeconds(10);
            while (!condition()) { if (DateTime.UtcNow >= end) throw new TimeoutException("file-focus-query-precondition"); await Task.Delay(10); }
        }
        // Preserve the dispatcher transport/priority while observing the real
        // async-void event handler lifetime. Its Task has no public return value;
        // AsyncVoidMethodBuilder reports completion through this context.
        private sealed class HandlerCompletion : SynchronizationContext
        {
            private readonly SynchronizationContext dispatcher = Current ?? throw new InvalidOperationException("file-focus-dispatch-context-missing");
            private readonly TaskCompletionSource completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal int Started { get; private set; }
            internal int Finished { get; private set; }
            internal Task Completed => completed.Task;
            internal void Invoke(Action action)
            {
                var previous = Current; SetSynchronizationContext(this);
                try { action(); } finally { SetSynchronizationContext(previous); }
            }
            public override SynchronizationContext CreateCopy() => this;
            public override void OperationStarted() { dispatcher.OperationStarted(); Started++; }
            public override void OperationCompleted()
            {
                Finished++; dispatcher.OperationCompleted();
                if (Finished == Started) completed.TrySetResult();
            }
            public override void Post(SendOrPostCallback callback, object state) => dispatcher.Post(_ => Invoke(() => callback(state)), null);
            public override void Send(SendOrPostCallback callback, object state) => dispatcher.Send(_ => Invoke(() => callback(state)), null);
        }
        // Observe actual FocusInput dispatcher requests without introducing a
        // production test API or attempting keyboard focus on a hidden HWND.
        // This is scheduling evidence; the physical fixture requires real focus.
        private sealed class FocusPosts : IDisposable
        {
            private readonly Search view;
            private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            private readonly FieldInfo method = typeof(DispatcherOperation).GetField("_method", BindingFlags.NonPublic | BindingFlags.Instance);
            private readonly HashSet<DispatcherOperation> pending = new();
            internal readonly List<DispatcherPriority> Priorities = new();
            internal bool AllCompleted => pending.Count == 0;
            internal FocusPosts(Search view)
            {
                this.view = view; Assert.NotNull(method); dispatcher.Hooks.OperationPosted += Posted; dispatcher.Hooks.OperationCompleted += Completed;
            }
            private void Posted(object sender, DispatcherHookEventArgs args)
            {
                if (method.GetValue(args.Operation) is not Delegate callback || !callback.Method.Name.Contains("FocusInput", StringComparison.Ordinal)) return;
                if (callback.Target != null && callback.Target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Any(field => field.FieldType == typeof(Search) && ReferenceEquals(field.GetValue(callback.Target), view)))
                { Priorities.Add(args.Operation.Priority); pending.Add(args.Operation); }
            }
            private void Completed(object sender, DispatcherHookEventArgs args) => pending.Remove(args.Operation);
            public void Dispose()
            { dispatcher.Hooks.OperationPosted -= Posted; dispatcher.Hooks.OperationCompleted -= Completed; }
        }
    }
}
