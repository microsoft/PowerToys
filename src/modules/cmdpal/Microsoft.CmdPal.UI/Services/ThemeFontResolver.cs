// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;

namespace Microsoft.CmdPal.UI.Services;

// Resolve each attribute separately. Null keeps the resource from the base theme.
internal readonly record struct ThemeFontResolver(string? Family, int? Size, int? Weight)
{
    public int? CaptionSize => Size is int size ? Math.Max(ThemeFontDefinition.MinimumSize, size - 2) : null;

    public static ThemeFontResolver ForSurface(ThemeFontDefinition font, Func<string, bool> installed) =>
        new(AvailableFamily(font.Family, installed), font.Size, font.Weight);

    public ThemeFontResolver ForElement(ThemeElementFontDefinition? element, Func<string, bool> installed, bool caption = false) =>
        new(AvailableFamily(element?.Family, installed) ?? Family, element?.Size ?? (caption ? CaptionSize : Size), element?.Weight ?? Weight);

    public static double RowHeight(ThemeFontResolver title, ThemeFontResolver subtitle, bool classic)
    {
        var size = Math.Max(title.Size ?? 0, subtitle.Size ?? 0);
        return Math.Max(classic ? 32 : 44, (size * 2) + 6);
    }

    private static string? AvailableFamily(string? name, Func<string, bool> installed) =>
        name is not null && installed(name) ? name : null;
}
