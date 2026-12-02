// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Security;

using ManagedCommon;
using Windows.Win32;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Peek.FilePreviewer.Previewers
{
    internal static class WebBrowserThemeHelper
    {
        internal static string GetWebBrowserThemeName()
        {
            return GetWebBrowserThemeName(TryGetHighContrastWindowColor, ThemeHelpers.GetAppTheme);
        }

        internal static string GetWebBrowserThemeName(Func<AppTheme> getAppTheme)
        {
            return GetWebBrowserThemeName(() => null, getAppTheme);
        }

        internal static string GetWebBrowserThemeName(Func<uint?> getHighContrastWindowColor, Func<AppTheme> getAppTheme)
        {
            ArgumentNullException.ThrowIfNull(getHighContrastWindowColor);
            ArgumentNullException.ThrowIfNull(getAppTheme);

            if (getHighContrastWindowColor() is uint colorRef)
            {
                return IsLightColor(colorRef) ? "light" : "dark";
            }

            try
            {
                return getAppTheme() == AppTheme.Dark ? "dark" : "light";
            }
            catch (Exception ex) when (ex is NullReferenceException or InvalidCastException or SecurityException or UnauthorizedAccessException or IOException)
            {
                Logger.LogError("Failed to read Windows app theme; falling back to light theme. " + ex.Message);
                return "light";
            }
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

        private static unsafe uint? TryGetHighContrastWindowColor()
        {
            HIGHCONTRASTW highContrast = new()
            {
                cbSize = (uint)sizeof(HIGHCONTRASTW),
            };

            if (!PInvoke_FilePreviewer.SystemParametersInfo(
                    SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETHIGHCONTRAST,
                    highContrast.cbSize,
                    &highContrast,
                    0) ||
                (highContrast.dwFlags & HIGHCONTRASTW_FLAGS.HCF_HIGHCONTRASTON) == 0)
            {
                return null;
            }

            return PInvoke_FilePreviewer.GetSysColor(SYS_COLOR_INDEX.COLOR_WINDOW);
        }
    }
}
