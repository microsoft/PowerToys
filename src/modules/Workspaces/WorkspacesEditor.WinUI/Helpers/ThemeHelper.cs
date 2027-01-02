// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using ManagedCommon;

namespace WorkspacesEditor.Helpers
{
    internal static class ThemeHelper
    {
        /// <summary>
        /// Returns true if the current effective app theme is dark, respecting live OS theme
        /// switches and High Contrast background luminance.
        /// </summary>
        internal static bool IsDarkTheme() => ThemeHelpers.GetEffectiveAppTheme() == AppTheme.Dark;
    }
}
