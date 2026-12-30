// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PlanBDesktop.MenuBar
{
    // Reads live object references from the persisted catalog, never from
    // CatalogEditor drafts. No duplicate storage or implicit save is created.
    internal sealed class MenuCatalogSource : IDisposable
    {
        private readonly IAppGrabber catalog;
        private CategoryList observed;
        private readonly AppGrabberService service;
        private bool disposed;
        internal event EventHandler Changed;
        internal MenuCatalogSource(IAppGrabber catalog)
        {
            this.catalog = catalog;
            service = catalog as AppGrabberService;
            if (service != null) service.EditCompleted += Edited;
            CatalogApplicationNames.Changed += ChangedNames;
            Observe();
        }
        private void Observe()
        {
            if (ReferenceEquals(observed, catalog.CategoryList)) return;
            if (observed != null) observed.CategoryChanged -= ChangedNames;
            observed = catalog.CategoryList;
            if (observed != null) observed.CategoryChanged += ChangedNames;
        }
        private void Edited(object sender, CatalogSaveResult result) { Observe(); ChangedNames(sender, EventArgs.Empty); }
        private void ChangedNames(object sender, EventArgs args) => Changed?.Invoke(this, EventArgs.Empty);
        internal ApplicationInfo[] Applications()
        {
            Observe();
            if (disposed || observed == null || observed.Count > 128) return [];
            var apps = observed.Where(c => c.Type != AppCategoryType.All).SelectMany(c => c).Take(1025).ToArray();
            return apps.Length > 1024 ? [] : apps.Distinct<ApplicationInfo>(ReferenceEqualityComparer.Instance).ToArray();
        }
        internal static string ApplicationId(ApplicationInfo app) => "catalog." + Digest(app.Target);
        private static string Digest(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text ?? ""))).ToLowerInvariant();
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            if (observed != null) observed.CategoryChanged -= ChangedNames;
            if (service != null) service.EditCompleted -= Edited;
            CatalogApplicationNames.Changed -= ChangedNames;
            Changed = null;
        }
    }
}
