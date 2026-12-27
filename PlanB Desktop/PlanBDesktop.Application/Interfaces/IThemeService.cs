// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using System.Collections.Generic;

namespace PlanBDesktop.Application.Interfaces
{
    public interface IThemeService
    {
        List<string> GetThemes();

        void SetTheme(string theme);

        void SetThemeFromSettings();
    }
}