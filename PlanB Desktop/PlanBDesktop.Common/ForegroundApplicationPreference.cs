// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

namespace PlanBDesktop.Common
{
    public sealed record ForegroundApplicationPreference(string Alias, bool Browser)
    {
        public static string KeyFor(AppNameInput identity)
        {
            AppNameText.TryKey(identity?.ExecutableLeaf, true, out var executable);
            string leaf = executable?.ToUpperInvariant();
            // Browsers can assign a different window AppUserModelID to each profile.
            // These controls customize the browser, so both windows must share the same preference.
            if (leaf is "CHROME.EXE" or "MSEDGE.EXE" or "BRAVE.EXE" or "VIVALDI.EXE" or "FIREFOX.EXE")
                return "exe:" + leaf;
            if (AppNameText.TryKey(identity?.ExactAumid, false, out var aumid))
                return "aumid:" + aumid;
            return leaf != null && !AppNameResolver.IsSharedHost(executable) ? "exe:" + leaf : null;
        }

        public static string CleanAlias(string value)
        {
            value = value?.Trim();
            return string.IsNullOrEmpty(value) || value.Length > 64 || AppNameText.HasUnsafeUnicode(value)
                ? null : value;
        }
    }
}
