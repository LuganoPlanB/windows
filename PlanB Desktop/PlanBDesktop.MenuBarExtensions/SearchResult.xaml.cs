// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using System;
using System.Windows;
using System.Windows.Controls;
using PlanBDesktop.Common;
using ManagedShell.Common.Helpers;

namespace PlanBDesktop.MenuBarExtensions
{
    /// <summary>
    /// Interaction logic for MenuExtraSearchResult.xaml
    /// </summary>
    public partial class SearchResult : UserControl
    {
        public static readonly DependencyProperty ActivationProperty = DependencyProperty.Register(nameof(Activation), typeof(Action<object>), typeof(SearchResult),
            new PropertyMetadata(null, (owner, _) => ((SearchResult)owner).UpdateActivationLifetime()));
        public Action<object> Activation { get => (Action<object>)GetValue(ActivationProperty); set => SetValue(ActivationProperty, value); }
        private readonly Func<string, bool> start;
        private readonly Action unavailable;

        public SearchResult() : this(path => ShellHelper.StartProcess(path), ShowUnavailable) { }

        internal SearchResult(Func<string, bool> start, Action unavailable, ResourceDictionary resources = null)
        {
            this.start = start ?? throw new ArgumentNullException(nameof(start));
            this.unavailable = unavailable ?? throw new ArgumentNullException(nameof(unavailable));
            if (resources != null) Resources = resources;
            InitializeComponent();
            UpdateActivationLifetime();
        }

        private void UpdateActivationLifetime()
        {
            // WPF closes leaf menus during PreviewClick and queues Click until
            // after render. The owner must validate and consume its current
            // action lease before it closes Search. Legacy rows keep the default.
            if (Content is MenuItem row) row.SetCurrentValue(MenuItem.StaysOpenOnClickProperty, Activation != null);
        }

        private static void ShowUnavailable() => PlanBMessage.Show(Common.Localization.DisplayString.sSearch_Error,
            Common.Localization.DisplayString.sError_OhNo, MessageBoxButton.OK, PlanBMessageImage.Error);

        private void MenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem menuItem)
            {
                if (Activation != null) { Activation(menuItem.CommandParameter); return; }
                if (menuItem.CommandParameter is DesktopSearchMatch searchObj)
                {
                    if (!start(searchObj.Path))
                    {
                        unavailable();
                    }
                }
            }
        }
    }
}
