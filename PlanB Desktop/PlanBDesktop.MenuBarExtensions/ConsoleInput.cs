// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using System.Drawing;

namespace PlanBDesktop.MenuBarExtensions;

internal static class ConsoleInput
{
    internal static Rectangle Bounds(Rectangle work) =>
        new(work.Right - work.Width / 2, work.Top, work.Width / 2, work.Height / 2);
}
