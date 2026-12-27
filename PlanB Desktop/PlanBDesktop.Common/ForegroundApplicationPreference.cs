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
            // Browser detection is an app-wide preference, even when aliases differ by profile.
            if (leaf is "CHROME.EXE" or "MSEDGE.EXE" or "BRAVE.EXE" or "VIVALDI.EXE" or "FIREFOX.EXE")
                return "exe:" + leaf;
            if (AppNameText.TryKey(identity?.ExactAumid, false, out var aumid))
                return "aumid:" + aumid;
            return leaf != null && !AppNameResolver.IsSharedHost(executable) ? "exe:" + leaf : null;
        }

        /// <summary>Scopes an alias to the app and the literal window ID when one is present.</summary>
        public static string AliasKeyFor(AppNameInput identity, string windowAumid, string imagePath,
            string processAumid = null, bool windowIdUnavailable = false)
        {
            if (windowIdUnavailable) return null;
            if (string.IsNullOrEmpty(windowAumid)) return KeyFor(identity);

            var application = !string.IsNullOrEmpty(imagePath) ? "image:" + imagePath.ToUpperInvariant()
                : !string.IsNullOrEmpty(processAumid) ? "process-aumid:" + processAumid : null;
            // Length-prefix the app component so arbitrary punctuation in the window ID stays literal.
            return application == null ? null : System.FormattableString.Invariant($"window:{application.Length}:{application}{windowAumid}");
        }

        public static string CleanAlias(string value)
        {
            value = value?.Trim();
            return string.IsNullOrEmpty(value) || value.Length > 1024 || AppNameText.HasUnsafeAliasUnicode(value) ||
                new System.Globalization.StringInfo(value).LengthInTextElements > 64
                ? null : value;
        }
    }
}
