// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using System;
using PlanBDesktop.Application.Structs;

namespace PlanBDesktop.Application.Interfaces
{
    public interface IMenuBar
    {
        IntPtr GetHandle();
        
        bool GetIsPrimaryDisplay();

        MenuBarDimensions GetDimensions();

        void PeekDuringAutoHide(int msToPeek = 1000);
    }
}
