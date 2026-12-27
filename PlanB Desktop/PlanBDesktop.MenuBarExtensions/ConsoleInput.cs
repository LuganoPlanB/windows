// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using System.Drawing;

namespace PlanBDesktop.MenuBarExtensions;

internal static class ConsoleInput
{
    internal static Rectangle Bounds(Rectangle work) =>
        new(work.Right - work.Width / 2, work.Top, work.Width / 2, work.Height / 2);

    internal static string Insert(string text, int start, int length, string phrase)
    {
        var end = start + length;
        var before = start > 0 && !char.IsWhiteSpace(text[start - 1]) && !char.IsPunctuation(phrase[0]);
        var after = end < text.Length && !char.IsWhiteSpace(text[end]) && !char.IsPunctuation(text[end]);
        return (before ? " " : "") + phrase + (after ? " " : "");
    }
}
