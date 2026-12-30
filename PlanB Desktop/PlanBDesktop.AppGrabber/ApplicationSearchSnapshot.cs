// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.AppGrabber
{
    /// <summary>A prepared caption/action generation. Querying performs no discovery or preparation.</summary>
    public sealed class ApplicationSearchSnapshot
    {
        private sealed record Entry(ApplicationInfo App, string Caption, string Path, string Target, bool Admin, bool Allowed);
        private readonly Entry[] entries;

        public ApplicationSearchSnapshot(IEnumerable<ApplicationInfo> source)
        {
            var apps = source.ToArray();
            var pinOrder = apps.Select(app => app.Category).Where(category => category?.Type == AppCategoryType.QuickLaunch)
                .Distinct(ReferenceEqualityComparer.Instance).Cast<Category>().SelectMany(category => category)
                .Distinct(ReferenceEqualityComparer.Instance).Cast<ApplicationInfo>().Select((app, index) => (app, index))
                .ToDictionary(value => value.app, value => value.index, ReferenceEqualityComparer.Instance);
            var actions = apps.OrderByDescending(app => pinOrder.ContainsKey(app))
                .ThenBy(app => pinOrder.TryGetValue(app, out int index) ? index : 0)
                .DistinctBy(app => app.Path, StringComparer.OrdinalIgnoreCase).ToArray();
            CatalogApplicationNames.Prepare(actions);
            entries = actions.Select(app => new Entry(app, app.AccessibleName, app.Path, app.Target, app.AlwaysAdmin, app.AllowRunAsAdmin))
                .OrderByDescending(entry => entry.App.Category != null)
                .ThenBy(entry => entry.Caption, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        public IReadOnlyList<ApplicationInfo> Search(string query, int limit) => entries
            .Where(entry => entry.Caption.IndexOf(query ?? "", StringComparison.CurrentCultureIgnoreCase) >= 0)
            .Take(limit).Select(entry => entry.App).ToArray();
        internal string Caption(ApplicationInfo app) => entries.First(entry => ReferenceEquals(entry.App, app)).Caption;

        internal bool ContainsCurrentAction(ApplicationInfo app) => entries.Any(entry => ReferenceEquals(entry.App, app) &&
            entry.Path == app.Path && entry.Target == app.Target && entry.Admin == app.AlwaysAdmin && entry.Allowed == app.AllowRunAsAdmin);
    }
}
