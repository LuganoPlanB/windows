// SPDX-License-Identifier: GPL-3.0-or-later
// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using PlanBDesktop.Common;
using PlanBDesktop.MenuBar;
using PlanBDesktop.MenuBar.Converters;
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
    }
}
