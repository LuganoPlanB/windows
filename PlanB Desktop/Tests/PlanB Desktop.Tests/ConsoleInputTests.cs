// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using PlanBDesktop.MenuBarExtensions;
using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace PlanBDesktop.Tests;

public class ConsoleInputTests
{
    [Fact]
    public async Task DismissDuringClosingClosesTheConsoleOnce()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var console = new QuickConsole();
                var closed = 0;
                console.Closing += (_, _) => console.Dismiss();
                console.Closed += (_, _) => closed++;

                console.Dismiss();

                Assert.Equal(1, closed);
                completion.SetResult();
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(0, 25, 1920, 1040, 960, 960, 520)]
    [InlineData(-1365, -400, 1365, 751, -682, 682, 375)]
    public void RightEdgeTracksMonitorWorkArea(int x, int y, int width, int height, int left, int w, int h)
    {
        Assert.Equal(new Rectangle(left, y, w, h), ConsoleInput.Bounds(new Rectangle(x, y, width, height)));
    }

    [Theory]
    [InlineData("", 0, 0, "Hello", "Hello")]
    [InlineData("One", 3, 0, "two", " two")]
    [InlineData("One\r\n", 5, 0, "Two", "Two")]
    [InlineData("One two.", 4, 3, "three", "three")]
    [InlineData("two", 0, 0, "One", "One ")]
    [InlineData("Wait", 4, 0, "!", "!")]
    public void FinalPhraseRespectsCaretAndSelection(string text, int start, int length, string phrase, string expected)
    {
        Assert.Equal(expected, ConsoleInput.Insert(text, start, length, phrase));
    }
}
