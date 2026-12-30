// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Helpers;
using PlanBDesktop.Infrastructure.ObjectModel;
using System;
using System.Collections.Generic;
using System.Windows.Controls;
using PlanBDesktop.AppGrabber;

namespace PlanBDesktop.MenuBarExtensions
{
    class SearchMenuBarExtension : UserControlMenuBarExtension, IDisposable
    {
        private readonly Settings _settings;
        private readonly List<Search> _searchList = new List<Search>();
        private DesktopSearchIndex _index;
        private ApplicationSearchSession _apps;
        private readonly IAppGrabber _catalog;
        private readonly Func<DesktopSearchIndex> _createIndex;
        private readonly Func<string, bool> _startFile;
        private readonly Action _unavailable;
        private bool _disposed;
        public override PlanBDesktop.Application.Structs.WidgetDescriptor WidgetDescriptor => Describe("search");
        public override bool IsEnabled(IMenuBar host) => !_disposed && _settings.EnableMenuExtraSearch;

        internal SearchMenuBarExtension(Settings settings, IAppGrabber catalog, ApplicationSearchSession apps = null, Func<DesktopSearchIndex> createIndex = null,
            Func<string, bool> startFile = null, Action unavailable = null)
        {
            _settings = settings;
            _catalog = catalog;
            _apps = apps;
            _createIndex = createIndex ?? (() => new DesktopSearchIndex());
            _startFile = startFile; _unavailable = unavailable;
        }

        public override UserControl StartControl(IMenuBar host)
        {
            if (!IsEnabled(host))
                return null;

            _index ??= _createIndex();
            _apps ??= new ApplicationSearchSession(_catalog, System.Windows.Threading.Dispatcher.CurrentDispatcher);
            var search = new Search(host, _index, _apps, startFile: _startFile, unavailable: _unavailable);
            _searchList.Add(search);
            return search;
        }

        public override void StopControl(IMenuBar host, UserControl control)
        {
            if (control is Search search && _searchList.Contains(search))
            {
                search.Host = null;
                _searchList.Remove(search);
                try { search.Stop(); }
                finally { if (_searchList.Count == 0) StopSearch(); }
            }
        }

        private void StopSearch()
        {
            _index?.Dispose();
            _index = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            var errors = new List<Exception>();
            foreach (var search in _searchList.ToArray())
                try { StopControl(search.Host, search); } catch (Exception error) { errors.Add(error); }
            try { StopSearch(); } catch (Exception error) { errors.Add(error); }
            try { _apps?.Dispose(); } catch (Exception error) { errors.Add(error); }
            _apps = null;
            if (errors.Count != 0) throw new AggregateException(errors);
        }

        internal static Search SelectSearchView(IReadOnlyList<Search> views, bool multipleMonitors, Func<Search, bool> containsCursor)
        {
            foreach (Search search in views)
                if (!multipleMonitors || containsCursor(search)) return search;
            return null;
        }

        internal void OnShowSearch() => SelectSearchView(_searchList, _settings.EnableMenuBarMultiMon,
            search => CursorHelper.IsCursorOnScreen(System.Windows.Forms.Screen.FromHandle(search.Host.GetHandle())))?.ToggleSearch();
    }
}
