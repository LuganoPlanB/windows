// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace PlanBDesktop.AppGrabber
{
    /// <summary>Session inventory shared by monitor views; result and activation leases belong to each view.</summary>
    public sealed class ApplicationSearchSession : IDisposable
    {
        private readonly IAppGrabber catalog;
        private readonly Dispatcher dispatcher;
        private readonly Func<CancellationToken, Task<IReadOnlyList<ApplicationInfo>>> harvest;
        private readonly CancellationTokenSource lifetime = new();
        private IReadOnlyList<ApplicationInfo> inventory;
        private ApplicationSearchSnapshot snapshot;
        private Task refreshing;
        private bool disposed, namesQueued, attempted;
        private CategoryList observed;
        public long Revision { get; private set; }
        public bool HasSnapshot => snapshot != null;
        public bool IsRefreshing => refreshing != null;
        public bool RefreshFailed { get; private set; }
        internal long HarvestCount { get; private set; }
        internal long PreparationCount { get; private set; }
        public event Action Changed;

        public ApplicationSearchSession(IAppGrabber catalog, Dispatcher dispatcher,
            Func<CancellationToken, Task<IReadOnlyList<ApplicationInfo>>> harvest = null)
        {
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            dispatcher.VerifyAccess();
            this.harvest = harvest ?? (token => HarvestOnSta(() => AppGrabberService.HarvestApplications(token), token));
            CatalogApplicationNames.Changed += NamesChanged;
            if (catalog is AppGrabberService service) service.EditCompleted += Edited;
            Observe();
        }

        internal static Task<IReadOnlyList<ApplicationInfo>> HarvestOnSta(Func<IReadOnlyList<ApplicationInfo>> read, CancellationToken token)
        {
            var result = new TaskCompletionSource<IReadOnlyList<ApplicationInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() => {
                try { token.ThrowIfCancellationRequested(); var apps = read(); token.ThrowIfCancellationRequested(); result.TrySetResult(apps); }
                catch (OperationCanceledException) { result.TrySetCanceled(token); }
                catch (Exception error) { result.TrySetException(error); }
            }) { IsBackground = true, Name = "PlanB app discovery" };
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            return result.Task;
        }

        public Task EnsureAsync(CancellationToken token = default)
        {
            dispatcher.VerifyAccess();
            ObjectDisposedException.ThrowIf(disposed, this);
            if (HasSnapshot) return Task.CompletedTask;
            if (refreshing != null) return refreshing.WaitAsync(token);
            // A failed initial attempt is settled state. Typing, completion
            // notifications and another view cannot start an implicit retry.
            return attempted ? Task.CompletedTask : RefreshAsync(token);
        }

        public Task RefreshAsync(CancellationToken token = default)
        {
            dispatcher.VerifyAccess();
            ObjectDisposedException.ThrowIf(disposed, this);
            Task active = refreshing;
            if (active == null)
            {
                // Publish ownership before invoking any callback, including a synchronous fixture.
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                attempted = true;
                refreshing = active = completion.Task;
                _ = RefreshCore(completion);
            }
            return active.WaitAsync(token);
        }

        private async Task RefreshCore(TaskCompletionSource completion)
        {
            try
            {
                Changed?.Invoke();
                HarvestCount++;
                var next = await harvest(lifetime.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                var accepted = (next ?? throw new InvalidOperationException("App inventory unavailable.")).ToArray();
                var prepared = Prepare(accepted);
                // Publish both only after the entire candidate is prepared.
                inventory = accepted; Publish(prepared); RefreshFailed = false;
                completion.TrySetResult();
            }
            catch (OperationCanceledException) { completion.TrySetCanceled(); }
            catch (Exception) { RefreshFailed = true; completion.TrySetResult(); }
            finally
            {
                refreshing = null;
                if (!disposed) Changed?.Invoke();
                else lifetime.Dispose();
            }
        }

        private void Observe()
        {
            if (ReferenceEquals(observed, catalog.CategoryList)) return;
            if (observed != null) observed.CategoryChanged -= NamesChanged;
            observed = catalog.CategoryList;
            if (observed != null) observed.CategoryChanged += NamesChanged;
        }
        private void Edited(object sender, CatalogSaveResult result) => NamesChanged(sender, EventArgs.Empty);
        private void NamesChanged(object sender, EventArgs args)
        {
            if (disposed || dispatcher.HasShutdownStarted) return;
            if (!dispatcher.CheckAccess()) { _ = dispatcher.BeginInvoke(new Action(() => NamesChanged(sender, args))); return; }
            if (namesQueued) return;
            namesQueued = true;
            _ = dispatcher.BeginInvoke(new Action(() => {
                namesQueued = false;
                if (disposed || inventory == null) return;
                try { Publish(Prepare(inventory)); }
                catch (Exception) { RefreshFailed = true; }
                Changed?.Invoke();
            }), DispatcherPriority.Background);
        }
        private ApplicationSearchSnapshot Prepare(IReadOnlyList<ApplicationInfo> source)
        {
            Observe();
            return new ApplicationSearchSnapshot(catalog.CategoryList.Where(c => c.Type == AppCategoryType.QuickLaunch)
                .SelectMany(c => c).Concat(catalog.CategoryList.FlatList).Concat(source));
        }
        private void Publish(ApplicationSearchSnapshot prepared)
        {
            snapshot = prepared;
            Revision++;
            PreparationCount++;
        }
        public IReadOnlyList<ApplicationInfo> Search(string query, int limit)
        {
            dispatcher.VerifyAccess();
            return disposed || snapshot == null ? Array.Empty<ApplicationInfo>() : snapshot.Search(query, limit);
        }
        public string Caption(ApplicationInfo app) { dispatcher.VerifyAccess(); return snapshot.Caption(app); }
        public bool TryLaunch(ApplicationInfo app, long revision)
        {
            dispatcher.VerifyAccess();
            if (disposed || revision != Revision || snapshot?.ContainsCurrentAction(app) != true) return false;
            catalog.LaunchProgram(app); return true;
        }
        public void Dispose()
        {
            dispatcher.VerifyAccess(); if (disposed) return; disposed = true;
            lifetime.Cancel(); CatalogApplicationNames.Changed -= NamesChanged;
            if (observed != null) observed.CategoryChanged -= NamesChanged;
            if (catalog is AppGrabberService service) service.EditCompleted -= Edited;
            snapshot = null; inventory = null; Revision++; Changed = null;
            if (refreshing == null) lifetime.Dispose();
        }
    }
}
