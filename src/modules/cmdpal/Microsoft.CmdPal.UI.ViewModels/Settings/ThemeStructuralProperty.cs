// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

// Each entry describes one independently editable value. Reading the same value for both
// comparison and copying keeps appearance data (for example border brushes) out of layout edits.
internal sealed class ThemeStructuralProperty(
    string key,
    ThemeTarget target,
    Func<ThemeVariantDefinition, ThemeVariantDefinition, bool> equal,
    Func<ThemeVariantDefinition, ThemeVariantDefinition, ThemeVariantDefinition> copy)
{
    private static readonly ThemePanelLayoutDefinition EmptyPanel = new();
    private static readonly ThemeFontDefinition EmptyFont = new();

    internal static IReadOnlyDictionary<string, ThemeStructuralProperty> All { get; } = CreateProperties();

    internal string Key { get; } = key;

    internal ThemeTarget Target { get; } = target;

    internal Func<ThemeVariantDefinition, ThemeVariantDefinition, bool> Equal { get; } = equal;

    internal Func<ThemeVariantDefinition, ThemeVariantDefinition, ThemeVariantDefinition> Copy { get; } = copy;

    private static Dictionary<string, ThemeStructuralProperty> CreateProperties()
    {
        var properties = new Dictionary<string, ThemeStructuralProperty>(StringComparer.Ordinal);

        Add("Palette.CommandBarMode", ThemeTarget.Palette, v => v.CommandBarMode, (v, mode) => v with { CommandBarMode = mode });
        Panel(ThemePaletteRegion.SearchBar, v => v.SearchBarLayout, (v, p) => v with { SearchBarLayout = p });
        Panel(ThemePaletteRegion.FilterButton, v => v.FilterButtonLayout, (v, p) => v with { FilterButtonLayout = p });
        Panel(ThemePaletteRegion.FilterPopup, v => v.FilterPopupLayout, (v, p) => v with { FilterPopupLayout = p });
        Panel(ThemePaletteRegion.Results, v => v.ResultsLayout, (v, p) => v with { ResultsLayout = p });
        Panel(ThemePaletteRegion.CommandBar, v => v.CommandBarLayout, (v, p) => v with { CommandBarLayout = p });
        Panel(ThemePaletteRegion.Details, v => v.DetailsLayout, (v, p) => v with { DetailsLayout = p });

        Font(ThemeTarget.Palette, v => v.PaletteFont, (v, f) => v with { PaletteFont = f });
        Font(ThemeTarget.Dock, v => v.DockFont, (v, f) => v with { DockFont = f });
        Font(ThemeTarget.Flyout, v => v.FlyoutFont, (v, f) => v with { FlyoutFont = f });

        Surface("Palette", ThemeTarget.Palette, v => v.MainShell, (v, s) => v with { MainShell = s });
        Surface("Flyout", ThemeTarget.Flyout, v => v.DockFlyout, (v, s) => v with { DockFlyout = s });
        Surface("Dock", ThemeTarget.Dock, v => v.Dock, (v, s) => v with { Dock = s });
        Island("Dock.Start", d => d.StartIsland, (d, s) => d with { StartIsland = s });
        Island("Dock.Center", d => d.CenterIsland, (d, s) => d with { CenterIsland = s });
        Island("Dock.End", d => d.EndIsland, (d, s) => d with { EndIsland = s });

        Dock("Dock.Enabled", d => d.Enabled, (d, x) => d with { Enabled = x });
        Dock("Dock.AnimateChanges", d => d.AnimateChanges, (d, x) => d with { AnimateChanges = x });
        Dock("Dock.Layout", d => d.Layout, (d, x) => d with { Layout = x });
        Dock("Dock.Density", d => d.Density, (d, x) => d with { Density = x });
        Dock("Dock.IslandSpacing", d => d.IslandSpacing, (d, x) => d with { IslandSpacing = x });
        Dock("Dock.EdgeStripThickness", d => d.EdgeStripThickness, (d, x) => d with { EdgeStripThickness = x });
        Dock("Dock.ShowDisplayEdgeBorder", d => d.ShowDisplayEdgeBorder, (d, x) => d with { ShowDisplayEdgeBorder = x });
        Dock("Dock.Contour", d => d.Contour, (d, x) => d with { Contour = x });
        Dock("Dock.Slant", d => d.Slant, (d, x) => d with { Slant = x });
        Dock("Dock.SlantAngle", d => d.SlantAngle, (d, x) => d with { SlantAngle = x });
        Dock("Dock.EdgeCorners", d => d.EdgeCorners, (d, x) => d with { EdgeCorners = x });
        Dock("Dock.OpenCorners", d => d.OpenCorners, (d, x) => d with { OpenCorners = x });
        Dock("Dock.CustomPath", d => d.CustomPath, (d, x) => d with { CustomPath = x });
        Item("Dock.Items.Enabled", i => i.Enabled, (i, x) => i with { Enabled = x });
        Item("Dock.Items.Shape", i => i.Shape, (i, x) => i with { Shape = x });
        Item("Dock.Items.Border", i => i.BorderThickness, (i, x) => i with { BorderThickness = x });
        Item("Dock.Items.HorizontalPadding", i => i.HorizontalPadding, (i, x) => i with { HorizontalPadding = x });
        Item("Dock.Items.IconLabelSpacing", i => i.IconLabelSpacing, (i, x) => i with { IconLabelSpacing = x });

        return properties;

        void Add<T>(
            string name,
            ThemeTarget surface,
            Func<ThemeVariantDefinition, T> read,
            Func<ThemeVariantDefinition, T, ThemeVariantDefinition> write)
        {
            properties.Add(name, new ThemeStructuralProperty(
                name,
                surface,
                (light, dark) => EqualityComparer<T>.Default.Equals(read(light), read(dark)),
                (source, destination) => write(destination, read(source))));
        }

        void Dock<T>(
            string name,
            Func<ThemeDockAppearanceDefinition, T> read,
            Func<ThemeDockAppearanceDefinition, T, ThemeDockAppearanceDefinition> write)
        {
            Add(name, ThemeTarget.Dock, v => read(v.DockAppearance), (v, x) => v with { DockAppearance = write(v.DockAppearance, x) });
        }

        void Item<T>(
            string name,
            Func<ThemeDockItemDefinition, T> read,
            Func<ThemeDockItemDefinition, T, ThemeDockItemDefinition> write)
        {
            Dock(name, d => read(d.Items), (d, x) => d with { Items = write(d.Items, x) });
        }

        void Surface(
            string prefix,
            ThemeTarget surface,
            Func<ThemeVariantDefinition, ThemeSurfaceDefinition> read,
            Func<ThemeVariantDefinition, ThemeSurfaceDefinition, ThemeVariantDefinition> write)
        {
            Add($"{prefix}.Shape", surface, v => read(v).Shape, (v, shape) => write(v, read(v) with { Shape = shape }));
            Add(
                $"{prefix}.Border",
                surface,
                v => (read(v).BorderThickness, read(v).Edges),
                (v, border) => write(v, read(v) with { BorderThickness = border.BorderThickness, Edges = border.Edges }));
        }

        void Island(
            string prefix,
            Func<ThemeDockAppearanceDefinition, ThemeSurfaceDefinition> read,
            Func<ThemeDockAppearanceDefinition, ThemeSurfaceDefinition, ThemeDockAppearanceDefinition> write)
        {
            Surface(prefix, ThemeTarget.Dock, v => read(v.DockAppearance), (v, s) => v with { DockAppearance = write(v.DockAppearance, s) });

            // A null override inherits from the destination canvas, even when the two canvases differ.
            Dock($"{prefix}.Geometry", d => read(d).IslandGeometry, (d, geometry) => write(d, read(d) with { IslandGeometry = geometry }));
        }

        void Panel(
            ThemePaletteRegion region,
            Func<ThemeVariantDefinition, ThemePanelLayoutDefinition?> read,
            Func<ThemeVariantDefinition, ThemePanelLayoutDefinition?, ThemeVariantDefinition> write)
        {
            var prefix = $"Palette.{region}";
            if (region is not (ThemePaletteRegion.FilterButton or ThemePaletteRegion.FilterPopup))
            {
                Add($"{prefix}.Margin", ThemeTarget.Palette, v => read(v)?.Margin, (v, margin) => Set(v, (read(v) ?? EmptyPanel) with { Margin = margin }));
                Add($"{prefix}.Padding", ThemeTarget.Palette, v => read(v)?.Padding, (v, padding) => Set(v, (read(v) ?? EmptyPanel) with { Padding = padding }));
            }

            if (region != ThemePaletteRegion.Results)
            {
                Add($"{prefix}.Border", ThemeTarget.Palette, v => BorderLayout(read(v)?.Border), (v, layout) =>
                {
                    var panel = read(v) ?? EmptyPanel;
                    var border = panel.Border ?? new ThemePanelBorderDefinition
                    {
                        Color = v.MainShell.BorderColor,
                        BorderResource = v.MainShell.BorderResource,
                    };
                    return Set(v, panel with { Border = layout is { } value ? border with { Thickness = value.Thickness, Edges = value.Edges } : null });
                });
            }

            ThemeVariantDefinition Set(ThemeVariantDefinition v, ThemePanelLayoutDefinition panel) => write(v, panel == EmptyPanel ? null : panel);

            static (int Thickness, ThemeEdgeDefinition? Edges)? BorderLayout(ThemePanelBorderDefinition? border) =>
                border is null ? null : (border.Thickness, border.Edges);
        }

        void Font(
            ThemeTarget surface,
            Func<ThemeVariantDefinition, ThemeFontDefinition?> read,
            Func<ThemeVariantDefinition, ThemeFontDefinition?, ThemeVariantDefinition> write)
        {
            var prefix = $"{surface}.Font";
            Add($"{prefix}.Family", surface, v => read(v)?.Family, (v, family) => Set(v, (read(v) ?? EmptyFont) with { Family = family }));
            Add($"{prefix}.Size", surface, v => read(v)?.Size, (v, size) => Set(v, (read(v) ?? EmptyFont) with { Size = size }));
            Add($"{prefix}.Weight", surface, v => read(v)?.Weight, (v, weight) => Set(v, (read(v) ?? EmptyFont) with { Weight = weight }));
            foreach (var element in Enum.GetValues<ThemeFontElement>())
            {
                if (surface != ThemeTarget.Dock || element is ThemeFontElement.ItemTitle or ThemeFontElement.ItemSubtitle)
                {
                    Add(
                        $"{prefix}.{element}",
                        surface,
                        v => read(v)?.GetElementFont(element),
                        (v, font) => Set(v, (read(v) ?? EmptyFont).WithElementFont(element, font)));
                }
            }

            ThemeVariantDefinition Set(ThemeVariantDefinition v, ThemeFontDefinition font) => write(v, font.IsEmpty ? null : font);
        }
    }
}
