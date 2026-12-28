// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Native
{
    /// <summary>
    /// Lets the menus of this process be dark when Windows is.
    /// </summary>
    /// <remarks>
    /// A menu is light unless its application has said that it can be dark as well. The functions
    /// of uxtheme.dll for that have no names, only the numbers below. On a Windows without them
    /// menus stay light.
    /// </remarks>
    internal static unsafe class MenuTheme
    {
        private const int RefreshImmersiveColorPolicyStateOrdinal = 104;
        private const int SetPreferredAppModeOrdinal = 135;
        private const int FlushMenuThemesOrdinal = 136;
        private const int AllowDarkAppMode = 1;

        private static delegate* unmanaged<void> _refreshColorPolicy;
        private static delegate* unmanaged<void> _flushMenuThemes;

        /// <summary>
        /// Gets a value indicating whether menus follow the colors of Windows.
        /// </summary>
        internal static bool IsActive => _flushMenuThemes != null;

        /// <summary>
        /// Says that menus can be dark.
        /// </summary>
        internal static void AllowDark()
        {
            nint theme;
            fixed (char* name = "uxtheme.dll")
            {
                theme = Bridge.LoadLibraryExW(name, 0, Constants.LOAD_LIBRARY_SEARCH_SYSTEM32);
            }

            if (theme == 0)
            {
                return;
            }

            delegate* unmanaged<void> refreshColorPolicy = (delegate* unmanaged<void>)Bridge.GetProcAddress(theme, (byte*)RefreshImmersiveColorPolicyStateOrdinal);
            delegate* unmanaged<int, int> setPreferredAppMode = (delegate* unmanaged<int, int>)Bridge.GetProcAddress(theme, (byte*)SetPreferredAppModeOrdinal);
            delegate* unmanaged<void> flushMenuThemes = (delegate* unmanaged<void>)Bridge.GetProcAddress(theme, (byte*)FlushMenuThemesOrdinal);

            if (refreshColorPolicy != null && setPreferredAppMode != null && flushMenuThemes != null)
            {
                _ = setPreferredAppMode(AllowDarkAppMode);
                flushMenuThemes();

                _refreshColorPolicy = refreshColorPolicy;
                _flushMenuThemes = flushMenuThemes;
            }
        }

        /// <summary>
        /// Has menus look again whether Windows is light or dark, and drop what they remember
        /// about their look. Only for when <see cref="IsActive"/> is true.
        /// </summary>
        internal static void Refresh()
        {
            _refreshColorPolicy();
            _flushMenuThemes();
        }
    }
}
