// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using PlanBDesktop.Common;
using PlanBDesktop.MenuBar;
using PlanBDesktop.MenuBar.Converters;
using PlanBDesktop.Infrastructure.Services;
using System;
using System.Windows.Media;
using System.Text.Json;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class ForegroundApplicationTests
    {
        [Fact]
        public void PreferencesSurviveSerializationAndUseVerifiedAppKeys()
        {
            var settings = new Settings();
            string key = ForegroundApplicationPreference.KeyFor(new AppNameInput(ExecutableLeaf: "msedge.exe"));
            Assert.Equal(key, ForegroundApplicationPreference.KeyFor(new AppNameInput("MSEdge.User.Default", "MSEDGE.EXE")));
            Assert.Equal(key, ForegroundApplicationPreference.KeyFor(new AppNameInput("MSEdge.User.Profile2", "msedge.exe")));
            Assert.Null(ForegroundApplicationPreference.KeyFor(new AppNameInput(ExecutableLeaf: "ApplicationFrameHost.exe")));
            var preference = new ForegroundApplicationPreference("Research", true);
            settings.ForegroundApplications = settings.ForegroundApplications.Add(key, preference);
            var restored = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings));
            Assert.Equal(preference, restored.ForegroundApplications[key]);
            Assert.Null(ForegroundApplicationPreference.CleanAlias("   "));
            Assert.Equal("Research", ForegroundApplicationPreference.CleanAlias(" Research "));
        }

        [Theory]
        [InlineData("仕事 👩🏽‍💻")]
        [InlineData("العربية ✨")]
        [InlineData("🏳️‍🌈")]
        [InlineData("\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F")]
        public void ForegroundAliasesPreserveUnicodeWhenSavedAndReloaded(string label)
        {
            var settings = new Settings();
            settings.ForegroundApplications = settings.ForegroundApplications.Add("exe:VIVALDI.EXE",
                new(ForegroundApplicationPreference.CleanAlias(label), false));
            var restored = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings));
            Assert.Equal(label, restored.ForegroundApplications["exe:VIVALDI.EXE"].Alias);
        }

        [Fact]
        public void ForegroundAliasLimitCountsWholeEmojiAndRejectsBrokenSequences()
        {
            string emoji = "👩🏽‍💻";
            string limit = new System.Text.StringBuilder().Insert(0, emoji, 64).ToString();
            Assert.Equal(limit, ForegroundApplicationPreference.CleanAlias(limit));
            Assert.Null(ForegroundApplicationPreference.CleanAlias(limit + emoji));
            Assert.Null(ForegroundApplicationPreference.CleanAlias("Work\ud800"));
            Assert.Null(ForegroundApplicationPreference.CleanAlias("Work\U000E0067"));
        }

        [Fact]
        public void ForegroundAliasUsesTheLiteralWindowIdAndTheFullExecutableIdentity()
        {
            const string id = "Vivaldi.5NPBRNNBKRJQVULT7SZJ3TM.UserData.Profile";
            const string path = @"C:\Apps\Vivaldi\vivaldi.exe";
            var input = new AppNameInput(id, "vivaldi.exe");
            string Key(string windowId, string imagePath = path) =>
                ForegroundApplicationPreference.AliasKeyFor(input, windowId, imagePath);

            var settings = new Settings();
            settings.ForegroundApplications = settings.ForegroundApplications
                .Add(Key(id), new("Work", false))
                .Add(Key(id.ToLowerInvariant()), new("Personal", false))
                .Add(Key(null), new("App-wide", true));
            var restored = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings));

            Assert.EndsWith(id, Key(id), StringComparison.Ordinal);
            Assert.Equal("Work", restored.ForegroundApplications[Key(id, path.ToUpperInvariant())].Alias);
            Assert.Equal("Personal", restored.ForegroundApplications[Key(id.ToLowerInvariant())].Alias);
            Assert.Equal("App-wide", restored.ForegroundApplications[Key(null)].Alias);
            Assert.DoesNotContain(Key(id + " "), restored.ForegroundApplications.Keys);
            Assert.DoesNotContain(Key(id, @"C:\Other\vivaldi.exe"), restored.ForegroundApplications.Keys);
        }

        [Fact]
        public void ForegroundAliasDistinguishesAWindowIdFromAnIdenticalProcessId()
        {
            const string id = "Vivaldi.UserData.Profile";
            const string path = @"C:\Apps\Vivaldi\vivaldi.exe";
            var input = new AppNameInput(id, "vivaldi.exe");
            var state = new ApplicationNameState();
            var resolver = new AppNameResolver();
            var window = new WindowMetadataCapture((IntPtr)1, 42, 0, id, id, path, null, null);

            void Publish(WindowMetadataCapture identity) =>
                state.Commit(state.Generation, state.Reserve(state.Generation), resolver.Resolve(input),
                    identity, input, resolver)?.Invoke();

            Publish(window);
            string windowKey = state.ForegroundAliasKey;
            Assert.Equal(ForegroundApplicationPreference.AliasKeyFor(input, id, path), windowKey);
            Publish(window with { WindowAumid = null });
            Assert.Equal("exe:VIVALDI.EXE", state.ForegroundAliasKey);
            Assert.NotEqual(windowKey, state.ForegroundAliasKey);
            Publish(window with { WindowAumid = null, WindowAumidUnavailable = true });
            Assert.Null(state.ForegroundAliasKey);
        }

        [Theory]
        [InlineData("Work profile, Sign in", true, "Work")]
        [InlineData("Profilo 2 profilo, Accedi per favore", true, "Profilo 2")]
        [InlineData("Personal", false, "Personal")]
        [InlineData("Sign in", false, null)]
        [InlineData("Profiles", true, null)]
        public void IdentifiesBrowserProfileFromItsAvatarButton(string name, bool edge, string expected) =>
            Assert.Equal(expected, BrowserProfileLookup.FromAccessibilityName(name, edge)?.Name);

        [Fact]
        public void FocusedApplicationMenuKeepsReadableTextAcrossThemes()
        {
            Assert.Same(Brushes.White, MenuContrastConverter.ChooseForeground(Brushes.Black, 0.01, 0.08));
            Assert.Same(Brushes.Black, MenuContrastConverter.ChooseForeground(Brushes.White, 0.8, 0.99));
            Assert.Same(Brushes.LightBlue, MenuContrastConverter.ChooseForeground(Brushes.LightBlue, 0, 0.02));
        }

        [Fact]
        public void PrivateAndGuestWindowsUseModeInsteadOfProfile()
        {
            Assert.True(BrowserProfileLookup.FromAccessibilityName("InPrivate", true).Private);
            Assert.True(BrowserProfileLookup.FromAccessibilityName("Guest", false).Guest);
        }

        [Fact]
        public void AppInfoKeepsWindowIdentityAndBrowserProfileEvidenceSeparate()
        {
            var identity = new WindowIdentityDetails(new AppNameInput("MSEdge.User.Profile2", "msedge.exe"), 42,
                0, "MSEdge.User.Profile2", "MSEdge", null, null, null, false);
            var profile = new BrowserProfileCaption("Work")
            {
                AccessibilityName = "Work profile, Sign in",
                AutomationId = "view_1009",
                ControlClass = "EdgeAvatarToolbarButton"
            };

            var report = ForegroundAppInfoWindow.FormatDetails(new IntPtr(123), 42, "Dashboard", "Chrome_WidgetWin_1",
                "Edge · Work", new AppNameResult("Edge", AppNameSource.ShippedExecutableAlias),
                "exe:msedge.exe", identity, profile);

            Assert.Contains("window.appUserModelId = MSEdge.User.Profile2", report);
            Assert.Contains("process.appUserModelId = MSEdge", report);
            Assert.Contains("planb.preferenceKey = exe:msedge.exe", report);
            Assert.Contains("browser.profileName = Work", report);
            Assert.Contains("browser.profileButton.name = Work profile, Sign in", report);
            Assert.Contains("browser.profileButton.automationId = view_1009", report);
        }
    }
}
