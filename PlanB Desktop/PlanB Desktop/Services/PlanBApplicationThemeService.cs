// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Markup;
using Microsoft.Extensions.Logging;
using System.Management;
using PlanBDesktop.SupportingClasses;

namespace PlanBDesktop.Services
{
    public sealed class PlanBApplicationThemeService : IThemeService, IDisposable
    {
        private const string THEME_DEFAULT_URI = "pack://application:,,,/PlanBDesktop;component/Themes/PlanB.xaml";
        private const string THEME_DEFAULT = "Default";
        private const string THEME_FOLDER = "Themes";
        private const string THEME_EXT = ".xaml";
        private static readonly StringComparer ThemeNames = StringComparer.OrdinalIgnoreCase;
        private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();
        private static readonly HashSet<string> ReservedNames = new(ThemeNames)
        {
            "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"
        };

        private static readonly string[] THEME_LOCATIONS = {
            AppDomain.CurrentDomain.BaseDirectory,
            PlanBApplication.PlanBApplicationDataFolder
        };
        private readonly ILogger<PlanBApplicationThemeService> _logger;
        private readonly Settings _settings;
        private readonly string[] _themeLocations;
        private readonly Func<string, Stream> _openTheme;
        private RegistryEventWatcher _watcher;
        private bool _colorWatcherUnavailable;
        private AppearanceRuntime _appearance;
        private (bool Active, DesktopFontPreference Font) _menuBarFontPreview;

        public PlanBApplicationThemeService(ILogger<PlanBApplicationThemeService> logger, Settings settings)
            : this(logger, settings, THEME_LOCATIONS, OpenThemeFile)
        {
        }

        internal PlanBApplicationThemeService(ILogger<PlanBApplicationThemeService> logger, Settings settings,
            string[] themeLocations, Func<string, Stream> openTheme)
        {
            _logger = logger;
            _settings = settings;
            _themeLocations = themeLocations;
            _openTheme = openTheme;
            MigrateSettings();
            _settings.PropertyChanged += Settings_PropertyChanged;
        }

        private void MigrateSettings()
        {
            if (_settings.Theme?.EndsWith(THEME_EXT, StringComparison.OrdinalIgnoreCase) == true &&
                NormalizeName(_settings.Theme) is { } name)
                _settings.Theme = ThemeNames.Equals(name, THEME_DEFAULT) ? THEME_DEFAULT : name;
        }

        public void SetThemeFromSettings()
        {
            SetTheme(THEME_DEFAULT);

            if (LifecycleRecovery.Current?.IsRecovery != true &&
                !ThemeNames.Equals(NormalizeName(_settings.Theme), THEME_DEFAULT))
                SetTheme(_settings.Theme, defaultActive: true);

            SetDarkMode();
            RefreshAppearance();
            RefreshDesktopFont();
        }

        public void SetTheme(string theme) => SetTheme(theme, defaultActive: false);

        private void SetTheme(string theme, bool defaultActive)
        {
            string name = NormalizeName(theme);
            bool useDefault = ThemeNames.Equals(name, THEME_DEFAULT);
            if (LifecycleRecovery.Current?.IsRecovery == true && !useDefault) return;
            ResourceDictionary[] previous = null;
            try
            {
                ResourceDictionary dictionary = useDefault || name == null ? null : LoadCustomTheme(name);
                if (!useDefault && dictionary == null)
                {
                    _logger.LogWarning("Custom theme was unavailable or rejected. Using Default.");
                    if (defaultActive) return;
                    useDefault = true;
                }
                dictionary ??= new ResourceDictionary { Source = new Uri(THEME_DEFAULT_URI) };
                previous = PlanBApplication.Current.Resources.MergedDictionaries.ToArray();
                if (useDefault) PlanBApplication.Current.Resources.MergedDictionaries.Clear();
                PlanBApplication.Current.Resources.MergedDictionaries.Add(dictionary);
                bool followColors = false;
                foreach (var merged in PlanBApplication.Current.Resources.MergedDictionaries)
                    if (merged.Contains("FollowThemeColors")) followColors |= (bool)merged["FollowThemeColors"];
                RefreshAppearance();
                SetDynamicColorWatcher(followColors);
            }
            catch (Exception e)
            {
                if (previous != null)
                {
                    PlanBApplication.Current.Resources.MergedDictionaries.Clear();
                    foreach (var retained in previous) PlanBApplication.Current.Resources.MergedDictionaries.Add(retained);
                }
                LifecycleRecovery.Current?.RequireRecovery("theme load failed: " + (name ?? THEME_DEFAULT));
                _logger.LogError("Unable to load theme {Theme}: {ErrorType}: {Message}", name ?? THEME_DEFAULT, e.GetType().Name, e.Message);
            }
        }

        private ResourceDictionary LoadCustomTheme(string name)
        {
            foreach (var (_, path, stream) in EnumerateThemes(name))
            {
                // The enumerator pins the approved path while WPF reads the theme.
                // Custom XAML is trusted and can load relative resources via BaseUri.
                return XamlReader.Load(stream, new ParserContext { BaseUri = new Uri(path) }) as ResourceDictionary
                    ?? throw new InvalidDataException("A theme must contain a resource dictionary.");
            }
            return null;
        }

        internal static Stream OpenThemeFile(string path)
        {
            try { return DesktopConfigurationFiles.OpenOptionalSingleLinkRead(path); }
            // A file that cannot be opened and checked is not an approved parser input.
            catch (Exception error) when (error is IOException or Win32Exception) { return null; }
        }

        private static string NormalizeName(string name)
        {
            if (name?.EndsWith(THEME_EXT, StringComparison.OrdinalIgnoreCase) == true)
                name = name[..^THEME_EXT.Length];
            return IsThemeName(name) ? name : null;
        }

        private static bool IsThemeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name[^1] is ' ' or '.' ||
                name.IndexOfAny(InvalidNameChars) >= 0 ||
                name.EndsWith(THEME_EXT, StringComparison.OrdinalIgnoreCase))
                return false;
            int dot = name.IndexOf('.');
            string firstPart = dot < 0 ? name : name[..dot];
            return !ReservedNames.Contains(firstPart.TrimEnd(' '));
        }

        private void SetDynamicColorWatcher(bool followColors)
        {
            if (!followColors)
            {
                var previous = _watcher;
                _watcher = null;
                DisposeColorWatcher(previous);
                return;
            }
            if (_watcher != null || _colorWatcherUnavailable) return;

            RegistryEventWatcher watcher = null;
            try
            {
                watcher = new RegistryEventWatcher(RegistryChangedEvent);
                watcher.StartWatcher();
                _watcher = watcher;
            }
            catch (Exception error) when (error is ManagementException or UnauthorizedAccessException or COMException)
            {
                // WMI can take seconds to deny a subscription. Keep the loaded
                // colors and avoid retrying during theme changes in this session.
                _colorWatcherUnavailable = true;
                DisposeColorWatcher(watcher);
                _logger.LogWarning("Unable to follow Windows accent changes: {Message}", error.Message);
            }
        }

        private void DisposeColorWatcher(RegistryEventWatcher watcher)
        {
            try { watcher?.Dispose(); }
            catch (Exception error) when (error is ManagementException or UnauthorizedAccessException or COMException)
            {
                _logger.LogWarning("Unable to stop watching Windows accent changes: {Message}", error.Message);
            }
        }

        /// <summary>
        /// Raised by the RegistryEventWatcher.<br/>
        /// Reloads the theme to update the color
        /// </summary>
        /// <param name="sender">The object responsible for raising the event</param>
        /// <param name="e">Additional arguments passed by the event</param>
        private void RegistryChangedEvent(object sender, EventArrivedEventArgs e)
        {
            if (_isDisposed || PlanBApplication.Current?.IsShuttingDown == true) return;
            PlanBApplication.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_isDisposed && PlanBApplication.Current?.IsShuttingDown != true) SetThemeFromSettings();
            }));
        }

        private void RefreshAppearance()
        {
            var application = System.Windows.Application.Current;
            if (application == null) return;
            _appearance ??= new AppearanceRuntime(application.Resources, application.Dispatcher, () =>
            {
                foreach (Window window in application.Windows)
                {
                    if (window is PlanBDesktop.Infrastructure.ObjectModel.PlanBAppBarWindow bar) bar.ApplyAppearanceMetrics();
                    window.InvalidateMeasure();
                }
            }, barColors: () => (_settings.MenuBarColors, _settings.DockColors));
            _appearance.Refresh();
        }

        public List<string> GetThemes()
        {
            var themes = new List<string> { THEME_DEFAULT };
            themes.AddRange(EnumerateThemes(null).Select(entry => entry.Name).OrderBy(name => name, ThemeNames));
            return themes;
        }

        private IEnumerable<(string Name, string Path, Stream Stream)> EnumerateThemes(string selected)
        {
            var seen = new HashSet<string>(ThemeNames) { THEME_DEFAULT };
            foreach (string location in _themeLocations)
            {
                using var pins = ReadThemeDirectory(location, out var files);
                foreach (string path in files.OrderBy(path => path, StringComparer.Ordinal))
                {
                    if (!ThemeNames.Equals(Path.GetExtension(path), THEME_EXT)) continue;
                    string name = Path.GetFileNameWithoutExtension(path);
                    if (!IsThemeName(name) || seen.Contains(name) || (selected != null && !ThemeNames.Equals(name, selected)))
                        continue;
                    using var stream = selected == null ? OpenThemeFile(path) : _openTheme(path);
                    if (stream == null) continue;
                    seen.Add(name);
                    yield return (name, path, stream);
                }
            }
        }

        private static IDisposable ReadThemeDirectory(string location, out string[] files)
        {
            files = Array.Empty<string>();
            IDisposable pins = null;
            try
            {
                var root = Path.GetFullPath(Path.Combine(location, THEME_FOLDER));
                pins = new DesktopConfigurationFiles(root).PinExistingRoot();
                if (pins != null)
                    files = Directory.GetFiles(root, "*", new System.IO.EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint });
                return pins;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
            {
                pins?.Dispose();
                return null;
            }
        }

        private void SetDarkMode()
        {
            // Enable dark mode support if specified by theme

            if (!EnvironmentHelper.IsWindows10DarkModeSupported)
            {
                return;
            }

            // Unfortunately, the dark mode API does not allow setting this more than once,
            // so once we go dark, there's no going back. As such, there's no reason to
            // specify light mode here for now (as that's the default).
            bool? darkMode = PlanBApplication.Current.FindResource("EnableDarkMode") as bool?;
            if (darkMode == true)
            {
                WindowHelper.SetDarkModePreference(NativeMethods.PreferredAppMode.ForceDark);
            }
        }

        internal void PreviewMenuBarFont(DesktopFontPreference font)
        {
            _menuBarFontPreview = (true, font);
            SetFontResources("MenuBarFont", font);
        }

        internal void EndMenuBarFontPreview()
        {
            if (!_menuBarFontPreview.Active) return;
            _menuBarFontPreview = default;
            SetFontResources("MenuBarFont", _settings.DesktopFont);
        }

        private void RefreshDesktopFont()
        {
            SetFontResources("DesktopFont", _settings.DesktopFont);
            SetFontResources("MenuBarFont", _menuBarFontPreview.Active ? _menuBarFontPreview.Font : _settings.DesktopFont);
        }

        private static void SetFontResources(string prefix, DesktopFontPreference preference)
        {
            var resources = PlanBApplication.Current.Resources;
            var family = string.IsNullOrWhiteSpace(preference?.Family) ? null :
                System.Windows.Media.Fonts.SystemFontFamilies.FirstOrDefault(font =>
                    string.Equals(font.Source, preference.Family, StringComparison.OrdinalIgnoreCase));
            if (family == null)
            {
                resources.Remove(prefix + "Family");
                resources.Remove(prefix + "Weight");
                resources.Remove(prefix + "Style");
                return;
            }

            resources[prefix + "Family"] = family;
            resources[prefix + "Weight"] = preference.Bold ? FontWeights.Bold : FontWeights.Normal;
            resources[prefix + "Style"] = preference.Italic ? FontStyles.Italic : FontStyles.Normal;
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e?.PropertyName)
            {
                case nameof(Settings.Theme):
                    SetThemeFromSettings();
                    break;
                case nameof(Settings.MenuBarColors):
                case nameof(Settings.DockColors):
                    RefreshAppearance();
                    break;
                case nameof(Settings.DesktopFont):
                    RefreshDesktopFont();
                    break;
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        // The bulk of the clean-up code is implemented in Dispose(bool)
        private bool _isDisposed;

        private void Dispose(bool disposing)
        {
            if (_isDisposed)
            {
                return;
            }

            if (disposing)
            {
                // free managed resources
                _settings.PropertyChanged -= Settings_PropertyChanged;
                SetDynamicColorWatcher(false);
                _appearance?.Dispose();
            }

            // free native resources if there are any.

            _isDisposed = true;
        }

        ~PlanBApplicationThemeService()
        {
            // Finalizer calls Dispose(false)
            Dispose(false);
        }
    }
}
