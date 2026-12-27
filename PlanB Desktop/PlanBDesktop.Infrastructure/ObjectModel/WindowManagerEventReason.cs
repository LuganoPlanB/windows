// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

namespace PlanBDesktop.Infrastructure.ObjectModel
{
    public enum WindowManagerEventReason
    {
        DeviceChange,
        DisplayChange,
        DpiChange,
        DwmChange,
        FirstRun,
        Reconciliation,
        WorkArea
    }
}
