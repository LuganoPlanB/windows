// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PlanBDesktop.Common;
using PlanBDesktop.Testing;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public class SearchScenarioProtocolTests
    {
        [Fact]
        public async Task PresentationReadinessWaitsWithoutFocusingActivatingOrInjectingInput()
        {
            var reasons = new Queue<string>(new[] { "foreground-or-presentation", "target-hit-mismatch", null });
            var observed = new List<string>(); int waits = 0, admitted = 0;
            await SearchScenarioProtocol.WaitForInput(() => reasons.Dequeue(), observed.Add, delay: _ => { waits++; return Task.CompletedTask; });
            admitted++;
            Assert.Equal(2, waits); Assert.Equal(1, admitted);
            Assert.Equal(new[] { "foreground-or-presentation", "target-hit-mismatch", null }, observed);
        }
        [Theory]
        [InlineData("foreground-or-presentation")] [InlineData("foreign-provider")] [InlineData("occluded-provider")]
        [InlineData("target-hit-mismatch")] [InlineData("pointer-unavailable")] [InlineData("pointer-outside-target")] [InlineData("pointer-hit-mismatch")]
        public async Task EveryNativeGuardFailureRemainsARejectionAtTheDeadline(string reason)
        {
            string observed = null; int admitted = 0;
            await Assert.ThrowsAsync<TimeoutException>(async () => {
                await SearchScenarioProtocol.WaitForInput(() => reason, value => observed = value, TimeSpan.Zero);
                admitted++;
            });
            Assert.Equal(0, admitted); Assert.Equal(reason, observed);
        }
        [Fact]
        public async Task UnknownReadinessAndExceptionDetailsAreBoundedAndSanitized()
        {
            const string privateValue = @"C:\Private\Budget-private-2026.xlsx CANARY";
            string observed = null;
            await Assert.ThrowsAsync<TimeoutException>(() => SearchScenarioProtocol.WaitForInput(() => privateValue, value => observed = value, TimeSpan.Zero));
            Assert.Equal("unrecognized-readiness", observed);
            string json = JsonSerializer.Serialize(SearchScenarioProtocol.Failure(privateValue, new PrivateFixtureException(privateValue), privateValue));
            Assert.DoesNotContain("Private", json); Assert.DoesNotContain("CANARY", json); Assert.DoesNotContain("Budget", json);
            Assert.Contains("search-unknown-stage", json); Assert.Contains("unrecognized-readiness", json);
            Assert.True(System.Text.Encoding.UTF8.GetByteCount(json) < 256);
        }
        [Fact]
        public Task AppearanceResourcesReleaseBeforeCloseAndShutdownEvenWhenAnotherCleanupFails() => MenuSourcesTests.OnSta(() =>
        {
            var resources = new ResourceDictionary();
            using var appearance = new AppearanceRuntime(resources, Dispatcher.CurrentDispatcher, () => { },
                textScale: () => 1, contrast: () => false, observeSystem: false);
            appearance.Refresh(); Assert.Contains(appearance.Overlay, resources.MergedDictionaries);
            var calls = new List<string>(); var failures = new List<object>(); var cleanup = new SearchScenarioCleanup();
            var steps = new (string, Action)[] {
                ("search-stop", () => { calls.Add("stop"); throw new InvalidOperationException("private failure CANARY"); }),
                ("search-appearance-dispose", () => { Assert.False(Dispatcher.CurrentDispatcher.HasShutdownStarted); appearance.Dispose(); calls.Add("appearance"); })
            };
            void Close() { Assert.DoesNotContain(appearance.Overlay, resources.MergedDictionaries); calls.Add("close"); }
            void Shutdown() { Assert.Equal("close", calls[^1]); calls.Add("shutdown"); }
            void Failed(string id, Exception error) => failures.Add(SearchScenarioProtocol.Failure(id, error));
            cleanup.Run(steps, Close, Shutdown, Failed); cleanup.Run(steps, Close, Shutdown, Failed);
            Assert.Equal(new[] { "stop", "appearance", "close", "shutdown" }, calls);
            string json = JsonSerializer.Serialize(Assert.Single(failures));
            Assert.Contains("search-stop", json); Assert.Contains("InvalidOperationException", json); Assert.DoesNotContain("CANARY", json);
            return Task.CompletedTask;
        });
        private sealed class PrivateFixtureException(string message) : Exception(message);
        [Fact]
        public void GeometryUsesTheSameNineIntegerSamplesAsTheNativePredicate()
        {
            var points = new List<(int, int)>();
            var samples = SearchSurfaceGeometry.Samples(new[] { 20, 40, 100, 120 }, new[] { 20, 40, 100, 120 }, (x, y) => { points.Add((x, y)); return "source"; });
            Assert.Equal(9, samples.Length); Assert.All(samples, sample => { Assert.True(sample.InsideBody); Assert.Equal("source", sample.Hit); });
            Assert.Equal(new[] { (30, 50), (30, 80), (30, 110), (60, 50), (60, 80), (60, 110), (90, 50), (90, 80), (90, 110) }, points);
        }
        [Fact]
        public void HeaderSizedOwnerAvoidsThePopupAtTheBottomSampleRow()
        {
            int[] popup = { 28, 64, 460, 240 };
            string Hit(int x, int y) => x >= popup[0] && x < popup[2] && y >= popup[1] && y < popup[3] ? "source" : "owner";
            Assert.Contains(SearchSurfaceGeometry.Samples(new[] { 20, 20, 600, 92 }, new[] { 20, 20, 600, 92 }, Hit), p => p.Hit == "source");
            Assert.All(SearchSurfaceGeometry.Samples(new[] { 20, 20, 600, 64 }, new[] { 20, 20, 600, 64 }, Hit), p => Assert.Equal("owner", p.Hit));
            Assert.False(SearchSurfaceGeometry.Overlap(new[] { 20, 20, 600, 64 }, popup));
        }
        [Fact]
        public void GeometryKeepsOwnedOtherAndTransparentMarginSamplesDistinct()
        {
            var samples = SearchSurfaceGeometry.Samples(new[] { 0, 0, 80, 80 }, new[] { 20, 20, 60, 60 }, (x, _) => x == 10 ? "owner" : x == 40 ? "other-owned" : "other-process");
            Assert.Contains(samples, p => p.Hit == "owner" && !p.InsideBody);
            Assert.Contains(samples, p => p.Hit == "other-owned" && p.InsideBody);
            Assert.Contains(samples, p => p.Hit == "other-process" && !p.InsideBody);
        }
        [Fact]
        public void GeometryDoesNotPublishArbitraryHitLabelsOrInvalidRectangles()
        {
            var samples = SearchSurfaceGeometry.Samples(new[] { 0, 0, 80, 80 }, new[] { 0, 0, 80, 80 }, (_, _) => "Private CANARY");
            Assert.DoesNotContain("CANARY", JsonSerializer.Serialize(samples)); Assert.All(samples, p => Assert.Equal("unknown", p.Hit));
            Assert.Throws<ArgumentException>(() => SearchSurfaceGeometry.Samples(new[] { 0, 0, 0, 0 }, new[] { 0, 0, 80, 80 }, (_, _) => "source"));
        }
    }
}
