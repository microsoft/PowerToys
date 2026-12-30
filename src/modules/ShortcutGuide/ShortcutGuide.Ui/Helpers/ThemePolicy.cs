// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml;

namespace ShortcutGuide.Helpers;

internal static class ThemePolicy
{
    /// <summary>
    /// Maps the theme setting to a XAML theme, or null when the value isn't recognized.
    /// </summary>
    internal static ElementTheme? GetRequestedTheme(string? theme) => theme switch
    {
        "dark" => ElementTheme.Dark,
        "light" => ElementTheme.Light,

        // Default follows Windows and clears a theme that was set earlier.
        "system" => ElementTheme.Default,
        _ => null,
    };
}
