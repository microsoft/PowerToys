// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security;

using Microsoft.Win32;

namespace ManagedCommon
{
    // Based on https://stackoverflow.com/a/62811758/5001796
    public static class ThemeHelpers
    {
        private const uint SpiGetHighContrast = 0x0042;
        private const uint HcfHighContrastOn = 0x00000001;
        private const int ColorWindow = 5;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref HIGHCONTRAST pvParam, uint fWinIni);

        [DllImport("user32.dll")]
        private static extern uint GetSysColor(int nIndex);

        internal const string HKeyRoot = "HKEY_CURRENT_USER";
        internal const string HkeyWindowsTheme = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes";
        internal const string HkeyWindowsPersonalizeTheme = $@"{HkeyWindowsTheme}\Personalize";
        internal const string HValueAppTheme = "AppsUseLightTheme";
        internal const int DWMWAImmersiveDarkMode = 20;

        // based on https://stackoverflow.com/questions/51334674/how-to-detect-windows-10-light-dark-mode-in-win32-application
        public static AppTheme GetAppTheme()
        {
            try
            {
                object value = Registry.GetValue($"{HKeyRoot}\\{HkeyWindowsPersonalizeTheme}", HValueAppTheme, 1);
                return ParseAppTheme(value);
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                Logger.LogError("Failed to read Windows app theme; falling back to light theme. " + ex.Message);
                return AppTheme.Light;
            }
        }

        /// <summary>
        /// Resolves the effective Windows light or dark app theme, taking active High Contrast
        /// window background brightness into account and falling back to <see cref="AppTheme.Light"/>
        /// if the theme registry entry cannot be read.
        /// </summary>
        public static AppTheme GetEffectiveAppTheme()
        {
            return GetEffectiveAppTheme(TryGetHighContrastWindowColor, GetAppTheme);
        }

        internal static AppTheme GetEffectiveAppTheme(Func<AppTheme> getAppTheme)
        {
            return GetEffectiveAppTheme(() => null, getAppTheme);
        }

        internal static AppTheme GetEffectiveAppTheme(Func<uint?> getHighContrastWindowColor, Func<AppTheme> getAppTheme)
        {
            ArgumentNullException.ThrowIfNull(getHighContrastWindowColor);
            ArgumentNullException.ThrowIfNull(getAppTheme);

            if (getHighContrastWindowColor() is uint colorRef)
            {
                return IsLightColor(colorRef) ? AppTheme.Light : AppTheme.Dark;
            }

            try
            {
                return getAppTheme() == AppTheme.Dark ? AppTheme.Dark : AppTheme.Light;
            }
            catch (Exception ex) when (ex is NullReferenceException or InvalidCastException or SecurityException or UnauthorizedAccessException or IOException)
            {
                Logger.LogError("Failed to read Windows app theme; falling back to light theme. " + ex.Message);
                return AppTheme.Light;
            }
        }

        internal static AppTheme ParseAppTheme(object value)
        {
            return value is int intValue && intValue == 0 ? AppTheme.Dark : AppTheme.Light;
        }

        public static void SetImmersiveDarkMode(IntPtr window, bool enabled)
        {
            int useImmersiveDarkMode = enabled ? 1 : 0;
            _ = DwmSetWindowAttribute(window, DWMWAImmersiveDarkMode, ref useImmersiveDarkMode, sizeof(int));
        }

        private static bool IsLightColor(uint colorRef)
        {
            byte r = (byte)(colorRef & 0xFF);
            byte g = (byte)((colorRef >> 8) & 0xFF);
            byte b = (byte)((colorRef >> 16) & 0xFF);

            // Equivalent to System.Drawing.Color.GetBrightness() >= 0.5 used by ControlzEx.WindowsThemeHelper.
            int max = Math.Max(r, Math.Max(g, b));
            int min = Math.Min(r, Math.Min(g, b));
            return max + min >= 255;
        }

        private static uint? TryGetHighContrastWindowColor()
        {
            HIGHCONTRAST highContrast = new()
            {
                CbSize = (uint)Unsafe.SizeOf<HIGHCONTRAST>(),
            };

            if (!SystemParametersInfo(SpiGetHighContrast, highContrast.CbSize, ref highContrast, 0) ||
                (highContrast.DwFlags & HcfHighContrastOn) == 0)
            {
                return null;
            }

            return GetSysColor(ColorWindow);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIGHCONTRAST
        {
            public uint CbSize;
            public uint DwFlags;
            public IntPtr LpszDefaultScheme;
        }
    }
}
