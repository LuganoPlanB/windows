// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace PlanBDesktop.Testing
{
    // Shared with console regressions. Readiness observes the existing native
    // guards; it never activates a window, focuses a control or sends input.
    internal static class SearchScenarioProtocol
    {
        internal static string ReadinessReason(string reason) => reason switch
        {
            null => null,
            "foreground-or-presentation" or "foreign-provider" or "occluded-provider" or "target-hit-mismatch" or
            "pointer-unavailable" or "pointer-outside-target" or "pointer-hit-mismatch" => reason,
            _ => "unrecognized-readiness"
        };
        internal static async Task WaitForInput(Func<string> readiness, Action<string> observe,
            TimeSpan? timeout = null, Func<TimeSpan, Task> delay = null)
        {
            var elapsed = Stopwatch.StartNew();
            TimeSpan budget = timeout ?? TimeSpan.FromSeconds(15);
            while (true)
            {
                string reason = readiness(); observe(ReadinessReason(reason));
                if (reason == null) return;
                if (elapsed.Elapsed >= budget) throw new TimeoutException("Search input readiness deadline.");
                await (delay ?? Task.Delay)(TimeSpan.FromMilliseconds(20));
            }
        }
        internal static object Failure(string stage, Exception error, string readiness = null) => new
        {
            stage = SafeStage(stage),
            type = error switch
            {
                TaskCanceledException => nameof(TaskCanceledException), OperationCanceledException => nameof(OperationCanceledException),
                TimeoutException => nameof(TimeoutException), ObjectDisposedException => nameof(ObjectDisposedException),
                InvalidOperationException => nameof(InvalidOperationException), UnauthorizedAccessException => nameof(UnauthorizedAccessException),
                IOException => nameof(IOException), ArgumentException => nameof(ArgumentException), _ => nameof(Exception)
            },
            hresult = error.HResult.ToString("X8"),
            readiness = ReadinessReason(readiness)
        };
        private static string SafeStage(string stage)
        {
            if (stage == null || stage.Length > 96) return "search-unknown-stage";
            foreach (char c in stage) if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) return "search-unknown-stage";
            return stage;
        }
    }
    internal sealed class SearchScenarioCleanup
    {
        private bool completed;
        internal void Run(IEnumerable<(string Id, Action Release)> owned, Action close, Action shutdown, Action<string, Exception> failed)
        {
            if (completed) return;
            completed = true;
            void Attempt(string id, Action action) { try { action(); } catch (Exception error) { failed(id, error); } }
            foreach (var item in owned) Attempt(item.Id, item.Release);
            Attempt("search-window-close", close);
            Attempt("search-application-shutdown", shutdown);
        }
    }
}
