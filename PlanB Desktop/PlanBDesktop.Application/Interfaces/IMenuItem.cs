// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using System;

namespace PlanBDesktop.Application.Interfaces
{
    public interface IMenuItem
    {
        string Header { get; }

        void MenuItem_Click<TEventArgs>(object sender, TEventArgs e) where TEventArgs : EventArgs;
    }
}