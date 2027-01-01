// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using Microsoft.CmdPal.UI.ViewModels.Settings;

namespace Microsoft.CmdPal.UI.ViewModels.Services;

public static class ThemeComposition
{
    private static readonly ThemeSurfaceStyle BuiltIn = new() { BuiltIn = true };

    // Resolve references on each catalog refresh. Only the settings retain source IDs.
    public static ThemeDefinition? Resolve(ThemeSelection selection, Func<string, ThemeDefinition?> find)
    {
        var palette = selection.Palette is { } p ? find(p) : null;
        if (!selection.IsMixed)
        {
            return palette;
        }

        var dock = selection.Dock is { } d ? find(d) : null;
        var flyout = selection.Flyout is { } f ? find(f) : null;
        var source = palette ?? dock ?? flyout;
        return source is null ? null : source with
        {
            UnlinkedProperties = CombineLinks(palette, dock, flyout),
            Light = Combine(palette, dock, flyout, false),
            Dark = Combine(palette, dock, flyout, true),
        };
    }

    public static ThemeDefinition CreateCopy(string name, ThemeDefinition? light, ThemeDefinition? dark)
    {
        return new ThemeDefinition
        {
            Id = Guid.NewGuid().ToString("D"),
            Name = name.Trim(),
            UnlinkedProperties = light?.UnlinkedProperties?.Union(dark?.UnlinkedProperties ?? []) ?? dark?.UnlinkedProperties,
            Light = Combine(light, light, light, false),
            Dark = Combine(dark, dark, dark, true),
        };
    }

    private static ImmutableHashSet<string>? CombineLinks(ThemeDefinition? palette, ThemeDefinition? dock, ThemeDefinition? flyout)
    {
        ImmutableHashSet<string>? keys = null;
        Include(palette, ThemeTarget.Palette);
        Include(dock, ThemeTarget.Dock);
        Include(flyout, ThemeTarget.Flyout);
        return keys;

        void Include(ThemeDefinition? source, ThemeTarget target)
        {
            if (source?.UnlinkedProperties is { } properties)
            {
                foreach (var key in properties)
                {
                    if (ThemeStructuralProperty.All.TryGetValue(key, out var property) && property.Target == target)
                    {
                        keys = (keys ?? ImmutableHashSet<string>.Empty).Add(key);
                    }
                }
            }
        }
    }

    private static ThemeVariantDefinition Combine(ThemeDefinition? palette, ThemeDefinition? dock, ThemeDefinition? flyout, bool dark)
    {
        var main = palette?.Variant(dark) ?? new ThemeVariantDefinition();
        var bar = dock?.Variant(dark);
        var popup = flyout?.Variant(dark);
        return main with
        {
            SemanticColors = null,
            PaletteStyle = palette?.GetStyle(dark, ThemeTarget.Palette) ?? BuiltIn,
            DockStyle = dock?.GetStyle(dark, ThemeTarget.Dock) ?? BuiltIn,
            FlyoutStyle = flyout?.GetStyle(dark, ThemeTarget.Flyout) ?? BuiltIn,
            Dock = bar?.Dock ?? new ThemeSurfaceDefinition(),
            DockAppearance = bar?.DockAppearance ?? new ThemeDockAppearanceDefinition(),
            DockFont = bar?.DockFont,
            DockFlyout = popup?.DockFlyout ?? new ThemeSurfaceDefinition(),
            FlyoutFont = popup?.FlyoutFont,
        };
    }
}
