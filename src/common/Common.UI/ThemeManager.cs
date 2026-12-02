// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.ComponentModel;
using System.IO;
using System.Security;
using System.Windows;

using ManagedCommon;
using Microsoft.Win32;

namespace Common.UI
{
    public partial class ThemeManager : IDisposable
    {
        private const string LightThemeUri = "pack://application:,,,/Themes/Light.xaml";
        private const string DarkThemeUri = "pack://application:,,,/Themes/Dark.xaml";
        private const string HighContrastOneThemeUri = "pack://application:,,,/Themes/HighContrast1.xaml";
        private const string HighContrastTwoThemeUri = "pack://application:,,,/Themes/HighContrast2.xaml";
        private const string HighContrastBlackThemeUri = "pack://application:,,,/Themes/HighContrastBlack.xaml";
        private const string HighContrastWhiteThemeUri = "pack://application:,,,/Themes/HighContrastWhite.xaml";

        private readonly Application _app;

        private ResourceDictionary _currentThemeDictionary;
        private Theme _currentTheme;
        private Theme _settingsTheme;
        private volatile bool _disposed;

        public event ThemeChangedHandler ThemeChanged;

        public ThemeManager(Application app)
        {
            ArgumentNullException.ThrowIfNull(app);
            _app = app;

            ResetTheme();
            SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
            SystemParameters.StaticPropertyChanged += SystemParameters_StaticPropertyChanged;
        }

        private void SystemParameters_StaticPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
            {
                ScheduleResetTheme();
            }
        }

        private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Accessibility)
            {
                ScheduleResetTheme();
            }
        }

        private void ScheduleResetTheme()
        {
            if (_disposed || _app.Dispatcher.HasShutdownStarted || _app.Dispatcher.HasShutdownFinished)
            {
                return;
            }

            _app.Dispatcher.BeginInvoke(() =>
            {
                if (_disposed || _app.Dispatcher.HasShutdownStarted || _app.Dispatcher.HasShutdownFinished)
                {
                    return;
                }

                ResetTheme();
            });
        }

        public Theme GetCurrentTheme()
        {
            return _currentTheme;
        }

        private static Theme GetHighContrastBaseType()
        {
            try
            {
                string registryKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes";
                string themePath = Registry.GetValue(registryKey, "CurrentTheme", string.Empty) as string;
                string theme = string.IsNullOrEmpty(themePath) ? string.Empty : Path.GetFileNameWithoutExtension(themePath);

                if (string.Equals(theme, "hc1", StringComparison.OrdinalIgnoreCase))
                {
                    return Theme.HighContrastOne;
                }

                if (string.Equals(theme, "hc2", StringComparison.OrdinalIgnoreCase))
                {
                    return Theme.HighContrastTwo;
                }

                if (string.Equals(theme, "hcwhite", StringComparison.OrdinalIgnoreCase))
                {
                    return Theme.HighContrastWhite;
                }

                if (string.Equals(theme, "hcblack", StringComparison.OrdinalIgnoreCase))
                {
                    return Theme.HighContrastBlack;
                }

                return Theme.HighContrastOne;
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                return Theme.HighContrastOne;
            }
        }

        private static Uri GetThemeUri(Theme theme)
        {
            string themeUri = theme switch
            {
                Theme.HighContrastOne => HighContrastOneThemeUri,
                Theme.HighContrastTwo => HighContrastTwoThemeUri,
                Theme.HighContrastBlack => HighContrastBlackThemeUri,
                Theme.HighContrastWhite => HighContrastWhiteThemeUri,
                Theme.Dark => DarkThemeUri,
                _ => LightThemeUri,
            };

            return new Uri(themeUri, UriKind.Absolute);
        }

        private static Theme ResolveTheme(Theme theme)
        {
            if (theme != Theme.System)
            {
                return theme;
            }

            if (SystemParameters.HighContrast)
            {
                return GetHighContrastBaseType();
            }

            return ThemeHelpers.GetAppTheme() == AppTheme.Dark ? Theme.Dark : Theme.Light;
        }

        private void ResetTheme()
        {
            ChangeTheme(_settingsTheme == Theme.System ? Theme.System : _currentTheme);
        }

        public static string GetWindowsBaseColor()
        {
            return ThemeHelpers.GetWindowsBaseColor();
        }

        public void ChangeTheme(Theme theme, bool fromSettings = false)
        {
            if (fromSettings)
            {
                _settingsTheme = theme;
            }

            Theme resolvedTheme = ResolveTheme(theme);
            if (_currentThemeDictionary != null && resolvedTheme == _currentTheme)
            {
                return;
            }

            var newThemeDictionary = new ResourceDictionary { Source = GetThemeUri(resolvedTheme) };
            var mergedDictionaries = _app.Resources.MergedDictionaries;
            if (_currentThemeDictionary != null)
            {
                int existingIndex = mergedDictionaries.IndexOf(_currentThemeDictionary);
                if (existingIndex >= 0)
                {
                    mergedDictionaries.Insert(existingIndex + 1, newThemeDictionary);
                    mergedDictionaries.RemoveAt(existingIndex);
                }
                else
                {
                    mergedDictionaries.Add(newThemeDictionary);
                }
            }
            else
            {
                mergedDictionaries.Add(newThemeDictionary);
            }

            Theme oldTheme = _currentTheme;
            _currentThemeDictionary = newThemeDictionary;
            _currentTheme = resolvedTheme;
            ThemeChanged?.Invoke(oldTheme, _currentTheme);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
                    SystemParameters.StaticPropertyChanged -= SystemParameters_StaticPropertyChanged;
                }

                _disposed = true;
            }
        }

        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }

    public delegate void ThemeChangedHandler(Theme oldTheme, Theme newTheme);
}
