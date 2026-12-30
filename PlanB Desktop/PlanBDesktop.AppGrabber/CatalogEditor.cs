// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Generic;
using System.Linq;

namespace PlanBDesktop.AppGrabber
{
    // Quick Launch operations commit once and preserve the legacy profile on failure.
    public sealed class CatalogEditor
    {
        private readonly CategoryList categories;
        private readonly Action commit;
        private readonly AppGrabberService service;
        public CatalogSaveResult Outcome { get; private set; } = new CatalogSaveResult(CatalogSaveStatus.Unchanged);

        public CatalogEditor(CategoryList categories, Action commit = null)
        {
            this.categories = categories ?? throw new ArgumentNullException(nameof(categories));
            this.commit = commit;
        }

        private CatalogEditor(AppGrabberService service) : this(service.CategoryList) => this.service = service;

        public static CatalogEditor For(IAppGrabber appGrabber) => appGrabber is AppGrabberService service ?
            new CatalogEditor(service) : new CatalogEditor(appGrabber.CategoryList, appGrabber.Save);

        private bool Edit(Func<bool> mutation)
        {
            Outcome = new CatalogSaveResult(CatalogSaveStatus.Unchanged);
            var before = CreateSnapshot(categories);
            bool changed = false;
            bool publish = false;
            categories.BeginEdit();
            try
            {
                changed = mutation();
                if (!changed) return false;
                if (service != null) Outcome = service.CommitCatalog();
                else
                {
                    commit?.Invoke();
                    Outcome = new CatalogSaveResult(CatalogSaveStatus.Saved);
                }
                publish = true;
                return Outcome.Succeeded;
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException ||
                ex is ArgumentException || ex is InvalidOperationException || ex is NotSupportedException)
            {
                Restore(before);
                changed = true;
                publish = true;
                Outcome = new CatalogSaveResult(CatalogSaveStatus.Failed);
                return false;
            }
            finally
            {
                categories.EndEdit(changed);
                if (publish) service?.PublishResult(Outcome);
            }
        }

        private bool OwnsPin(ApplicationInfo app) =>
            app != null && app.Category?.Type == AppCategoryType.QuickLaunch &&
            categories.Contains(app.Category) && IndexOfEntry(app.Category, app) >= 0;

        public static int IndexOfEntry(Category category, ApplicationInfo app)
        {
            for (int i = 0; i < category.Count; i++)
                if (ReferenceEquals(category[i], app)) return i;
            return -1;
        }

        public bool Rename(ApplicationInfo app, string name) => Edit(() =>
        {
            if (!OwnsPin(app) || name == null || app.Name == name) return false;
            app.Name = name;
            return true;
        });

        public bool PinRange(IEnumerable<ApplicationInfo> apps, int index = -1) => Edit(() =>
        {
            if (apps == null || index < -1) return false;
            var target = categories.GetSpecialCategory(AppCategoryType.QuickLaunch);
            if (target == null || index > target.Count) return false;
            bool changed = false;
            foreach (var app in apps.ToArray())
            {
                if (app == null || target.Contains(app)) continue;
                var copy = Copy(app);
                if (index < 0) target.Add(copy);
                else target.Insert(index++, copy);
                changed = true;
            }
            return changed;
        });

        public bool Pin(ApplicationInfo app, int index = -1) => PinRange(new[] { app }, index);

        internal static bool? Confirm(bool? confirmed, Func<bool> edit) => confirmed == true ? edit() : confirmed;

        public bool Unpin(ApplicationInfo app) => Edit(() =>
        {
            if (!OwnsPin(app)) return false;
            return app.Category.Remove(app);
        });

        public bool ReorderPin(ApplicationInfo app, int index) => Edit(() =>
        {
            var pins = categories.GetSpecialCategory(AppCategoryType.QuickLaunch);
            int current = IndexOfEntry(pins, app);
            if (current < 0 || index < 0 || index >= pins.Count || current == index) return false;
            pins.Move(current, index);
            return true;
        });

        private static ApplicationInfo Copy(ApplicationInfo app)
        {
            return new ApplicationInfo {
                Name = app.Name, Path = app.Path, Target = app.Target,
                AllowRunAsAdmin = app.AllowRunAsAdmin,
                AskAlwaysAdmin = app.AskAlwaysAdmin, AlwaysAdmin = app.AlwaysAdmin
            };
        }

        internal static CategoryList CreateSnapshot(CategoryList source)
        {
            var result = new CategoryList();
            foreach (var category in source.Where(c => c.Type != AppCategoryType.All))
            {
                var copy = new Category(category.Name, category.ShowInMenu, category.Type);
                result.Add(copy);
                foreach (var app in category) copy.Add(Copy(app));
            }
            return result;
        }

        internal void Restore(CategoryList draft)
        {
            // Materialize the last saved contents before replacing live entries.
            var copy = CreateSnapshot(draft);
            categories.BeginEdit();
            try
            {
                var old = categories.ToArray();
                var available = new List<Category>(old);
                var replacements = copy.Select(c => {
                    var match = available.FirstOrDefault(o => o.Type == c.Type &&
                        (c.Type != AppCategoryType.Standard || o.Name == c.Name));
                    if (match != null) available.Remove(match);
                    return match ?? new Category(c.Name, c.ShowInMenu, c.Type);
                }).ToArray();
                foreach (var category in old.Where(c => c.Type != AppCategoryType.All)) category.Clear();
                categories.GetSpecialCategory(AppCategoryType.All).Clear();
                categories.Clear();
                for (int i = 0; i < copy.Count; i++)
                {
                    var target = replacements[i];
                    categories.Add(target);
                    target.Name = copy[i].Name;
                    target.ShowInMenu = copy[i].ShowInMenu;
                    if (target.Type != AppCategoryType.All)
                        foreach (var app in copy[i]) target.Add(Copy(app));
                }
            }
            finally { categories.EndEdit(); }
        }
    }
}
