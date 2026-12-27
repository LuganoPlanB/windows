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
}
