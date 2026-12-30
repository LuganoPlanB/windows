// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections;
using System.Linq;

namespace PlanBDesktop.Tests.Fixtures
{
    // Shared by the hosted LauncherNames scenario and the nonvisual baseline.
    // Object references identify actions; captions never identify launch targets.
    public static class LauncherSearchOracle
    {
        public static bool ProfilesMatch(IEnumerable actual, object first, object second, Func<object, string> caption, string stem = "Code")
        {
            var items = actual.Cast<object>().ToArray();
            return items.Length == 2 && ReferenceEquals(items[0], first) && ReferenceEquals(items[1], second) &&
                caption(items[0]) == stem + " (1)" && caption(items[1]) == stem + " (2)";
        }

        public static bool DispatchMatches(IEnumerable actual, IEnumerable expected)
        {
            var left = actual.Cast<object>().ToArray();
            var right = expected.Cast<object>().ToArray();
            return left.Length == right.Length && left.Zip(right).All(pair => ReferenceEquals(pair.First, pair.Second));
        }
    }
}
