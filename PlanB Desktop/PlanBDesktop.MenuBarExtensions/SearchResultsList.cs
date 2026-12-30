// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace PlanBDesktop.MenuBarExtensions
{
    // Expose the actual current MenuItem controls, never a data-item peer whose
    // fallback name could stringify an action model or retain an old generation.
    public sealed class SearchResultsList : ListView
    {
        private bool queued;
        public SearchResultsList()
        {
            ItemContainerGenerator.StatusChanged += (_, _) => RefreshPeers();
            Loaded += (_, _) => RefreshPeers(); Unloaded += (_, _) => RefreshPeers();
        }
        protected override void OnItemsChanged(NotifyCollectionChangedEventArgs args) { base.OnItemsChanged(args); RefreshPeers(); }
        public override void OnApplyTemplate() { base.OnApplyTemplate(); RefreshPeers(); }
        private void RefreshPeers()
        {
            if (queued || Dispatcher.HasShutdownStarted) return; queued = true;
            _ = Dispatcher.BeginInvoke(new Action(() => {
                queued = false;
                if (UIElementAutomationPeer.FromElement(this) is AutomationPeer peer) { peer.ResetChildrenCache(); peer.InvalidatePeer(); }
            }), DispatcherPriority.Loaded);
        }
        protected override AutomationPeer OnCreateAutomationPeer() => new ResultsPeer(this);
        private sealed class ResultsPeer : ListViewAutomationPeer
        {
            internal ResultsPeer(SearchResultsList owner) : base(owner) { }
            protected override List<AutomationPeer> GetChildrenCore()
            {
                var owner = (SearchResultsList)Owner; var peers = new List<AutomationPeer>();
                if (!owner.IsLoaded) return peers;
                for (int i = 0; i < owner.Items.Count; i++)
                    if (owner.ItemContainerGenerator.ContainerFromIndex(i) is DependencyObject container)
                        foreach (var row in Rows(container))
                            if (row.IsLoaded && row.IsVisible && UIElementAutomationPeer.CreatePeerForElement(row) is AutomationPeer peer) peers.Add(peer);
                return peers;
            }
            private static IEnumerable<MenuItem> Rows(DependencyObject node)
            {
                if (node is MenuItem row) { yield return row; yield break; }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) foreach (var child in Rows(VisualTreeHelper.GetChild(node, i))) yield return child;
            }
        }
    }
}
