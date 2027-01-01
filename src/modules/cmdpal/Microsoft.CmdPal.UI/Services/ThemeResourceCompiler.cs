// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Microsoft.CmdPal.UI.Services;

internal sealed partial class ThemeResourceCompiler
{
    private readonly ThemeDefinitionValidator _validator;

    public ThemeResourceCompiler(ThemeDefinitionValidator validator)
    {
        _validator = validator;
    }

    public bool TryCompile(ThemeDefinition theme, ElementTheme mode, ResourceDictionary resources, out string? errorMessage)
        => TryCompileCore(theme, mode, resources, isEmbeddedPreview: false, out errorMessage);

    public bool TryCompilePreview(ThemeDefinition theme, out ResourceDictionary? resources, out string? errorMessage)
    {
        var preview = new ResourceDictionary();
        var success = TryCompileCore(theme, ElementTheme.Default, preview, isEmbeddedPreview: true, out errorMessage);
        resources = success ? preview : null;
        return success;
    }

    internal static ElementTheme ResolveMode(UserTheme preference, bool isSystemDark) => preference switch
    {
        UserTheme.Light => ElementTheme.Light,
        UserTheme.Dark => ElementTheme.Dark,
        _ => isSystemDark ? ElementTheme.Dark : ElementTheme.Light,
    };

    private bool TryCompileCore(
        ThemeDefinition theme,
        ElementTheme mode,
        ResourceDictionary resources,
        bool isEmbeddedPreview,
        out string? errorMessage)
    {
        var validation = _validator.ValidateTheme(theme);
        if (!validation.IsValid)
        {
            errorMessage = validation.FirstError;
            return false;
        }

        try
        {
            // A shared theme or editor preview supplies both variants. Separate selections
            // contribute only their own variant and leave the other mode untouched.
            var light = mode != ElementTheme.Dark ? CompileVariant(theme, isDark: false, isEmbeddedPreview) : null;
            var dark = mode != ElementTheme.Light ? CompileVariant(theme, isDark: true, isEmbeddedPreview) : null;
            if (light is not null)
            {
                resources.ThemeDictionaries.Add("Light", light);
            }

            if (dark is not null)
            {
                resources.ThemeDictionaries.Add("Dark", dark);
            }

            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = $"Theme resources could not be compiled: {ex.Message}";
            return false;
        }
    }

    private static ResourceDictionary CompileVariant(ThemeDefinition theme, bool isDark, bool isEmbeddedPreview)
    {
        var variant = isDark ? theme.Dark : theme.Light;
        var palette = theme.GetStyle(isDark, ThemeTarget.Palette);
        var dock = theme.GetStyle(isDark, ThemeTarget.Dock);
        var flyout = theme.GetStyle(isDark, ThemeTarget.Flyout);
        var resources = new ResourceDictionary();
        if (!palette.BuiltIn || isEmbeddedPreview)
        {
            CompileMainShell(resources, variant, new ThemeBrushResolver(palette.BasePreset, isDark, isEmbeddedPreview));
        }

        if (!dock.BuiltIn || isEmbeddedPreview)
        {
            CompileDock(resources, variant.Dock, variant.DockAppearance, new ThemeBrushResolver(dock.BasePreset, isDark, isEmbeddedPreview), dock.ClassicControls);
        }

        var brushes = new ThemeBrushResolver(flyout.BasePreset, isDark, isEmbeddedPreview);
        if (!flyout.BuiltIn || isEmbeddedPreview)
        {
            CompileDockFlyout(resources, variant.DockFlyout, brushes);
        }

        if (variant.FlyoutStyle is not null && variant.DockFlyout.Material == ThemeMaterialPreset.Inherit)
        {
            resources["CmdPal.Dock.Flyout.SurfaceBackgroundBrush"] = new SolidColorBrush(brushes.ResolveColor(ThemeBrushResources.PrimaryLayer));
        }

        return resources;
    }

    private static void CompileMainShell(ResourceDictionary resources, ThemeVariantDefinition variant, ThemeBrushResolver brushes)
    {
        var surface = variant.MainShell;
        var borderBrush = brushes.CreateBorder(surface.BorderColor, surface.BorderResource);
        var borderThickness = GetBorderThickness(surface);
        var cornerRadius = GetCornerRadius(surface.Shape);

        resources["CmdPal.MainShell.CornerRadius"] = cornerRadius;
        resources["CmdPal.MainShell.BorderThickness"] = borderThickness;
        resources["CmdPal.MainShell.SurfaceBorderBrush"] = borderBrush;
        resources["CmdPal.MainShell.SectionBorderBrush"] = borderBrush;

        // The preview may sit inside a different active theme. Always override its fill.
        var transparent = new SolidColorBrush(Colors.Transparent);
        resources["CmdPal.MainShell.SurfaceBackgroundBrush"] = surface.Material is ThemeMaterialPreset.Resource or ThemeMaterialPreset.LinearGradient
            ? brushes.CreateBackground(surface)
            : transparent;

        SetLayout("TopBar", variant.SearchBarLayout, ThemePaletteRegion.SearchBar, borderBrush);
        SetLayout("Content", variant.ResultsLayout, ThemePaletteRegion.Results);
        SetLayout("CommandBar", variant.CommandBarLayout, ThemePaletteRegion.CommandBar, borderBrush);
        SetLayout("Details", variant.DetailsLayout, ThemePaletteRegion.Details);

        // The card owns the desktop backdrop. The details pane keeps its card fill by default.
        var fallback = surface.Material == ThemeMaterialPreset.Inherit ? null : transparent;
        SetPanel("CmdPal.MainShell.TopBarBackgroundBrush", variant.SearchBarBackground, fallback);
        SetPanel("CmdPal.MainShell.QuickAccessBackgroundBrush", null, fallback);
        SetPanel("CmdPal.MainShell.ContentBackgroundBrush", variant.ResultsBackground, fallback);
        SetPanel("CmdPal.MainShell.DetailsBackgroundBrush", variant.DetailsBackground, null);
        var floating = variant.CommandBarMode == ThemeCommandBarMode.Floating;
        resources["CmdPal.MainShell.FloatingCommandBar"] = floating;
        var commandBarKey = floating
            ? "CmdPal.MainShell.FloatingCommandBarBackgroundBrush"
            : "CmdPal.MainShell.CommandBarBackgroundBrush";
        SetPanel(commandBarKey, variant.CommandBarBackground, fallback);

        void SetLayout(string name, ThemePanelLayoutDefinition? layout, ThemePaletteRegion region, Brush? defaultBorder = null)
        {
            var prefix = "CmdPal.MainShell." + name;
            if (layout?.Border is { } border)
            {
                var thickness = GetPanelBorderThickness(region, border);
                resources[prefix + "BorderBrush"] = brushes.CreatePanelBorder(region, border);
                resources[prefix + "BorderThickness"] = thickness;
                if (region == ThemePaletteRegion.CommandBar)
                {
                    resources["CmdPal.MainShell.FloatingCommandBarBorderThickness"] = thickness;
                }
            }
            else if (defaultBorder is not null)
            {
                resources[prefix + "BorderBrush"] = defaultBorder;
            }

            if (layout?.Margin is { } margin)
            {
                resources[prefix + "Margin"] = ToThickness(margin);
            }

            if (layout?.Padding is { } padding)
            {
                resources[prefix + "Padding"] = ToThickness(padding);
                if (region == ThemePaletteRegion.CommandBar)
                {
                    resources["CmdPal.MainShell.FloatingCommandBarPadding"] = ToThickness(padding);
                }
            }
        }

        void SetPanel(string key, ThemeBackgroundDefinition? background, Brush? defaultBrush)
        {
            if (brushes.CreateBackground(background) is { } brush)
            {
                resources[key] = brush;
            }
            else if (defaultBrush is not null)
            {
                resources[key] = defaultBrush;
            }
        }
    }

    private static void CompileDock(
        ResourceDictionary resources,
        ThemeSurfaceDefinition surface,
        ThemeDockAppearanceDefinition appearance,
        ThemeBrushResolver brushes,
        bool classicControls)
    {
        var islands = appearance.Enabled && appearance.Layout != ThemeDockLayoutPreset.FullWidth;
        CompileDockSurface(resources, surface, brushes, islands);
        if (!islands && surface.Material != ThemeMaterialPreset.Inherit)
        {
            resources["CmdPal.Dock.SurfaceBackgroundBrush"] = surface.Material == ThemeMaterialPreset.Acrylic && !brushes.IsEmbeddedPreview
                ? new SolidColorBrush(Colors.Transparent)
                : brushes.CreateBackground(surface);
        }

        resources["CmdPal.Dock.AnimateChanges"] = appearance.AnimateChanges;
        resources["CmdPal.Dock.AttachToEdge"] = IsEdgeAttached(appearance);
        if (appearance.Items.Enabled)
        {
            CompileDockItems(resources, appearance.Items, brushes, classicControls);
        }

        if (!appearance.Enabled)
        {
            return;
        }

        var transparent = new SolidColorBrush(Colors.Transparent);
        resources["CmdPal.Dock.IslandSpacing"] = islands ? (double)appearance.IslandSpacing : 0d;
        if (islands)
        {
            // The desktop must remain visible between islands, including at the screen corners.
            resources["CmdPal.Dock.SurfaceBackgroundBrush"] = transparent;
            resources["CmdPal.Dock.EdgeStripThickness"] = (double)appearance.EdgeStripThickness;
            resources["CmdPal.Dock.EdgeStripBrush"] = brushes.CreateBackground(surface) ?? transparent;
        }

        CompileIsland("Start", appearance.StartIsland);
        CompileIsland("Center", appearance.CenterIsland);
        CompileIsland("End", appearance.EndIsland);

        void CompileIsland(string region, ThemeSurfaceDefinition island)
        {
            var prefix = $"CmdPal.Dock.{region}Island";
            resources[prefix + "BorderBrush"] = islands ? brushes.CreateBorder(island.BorderColor, island.BorderResource) : transparent;
            resources[prefix + "BorderThickness"] = islands ? GetBorderThickness(island) : new Thickness(0);
            resources[prefix + "BackgroundBrush"] = islands
                ? brushes.CreateBackground(ResolveIslandMaterial(surface, island)) ?? transparent
                : transparent;
            if (!islands)
            {
                return;
            }

            var geometry = appearance.GetIslandGeometry(island);
            var contour = geometry.Contour != ThemeDockContourPreset.Inherit
                ? geometry.Contour
                : island.Shape switch
                {
                    ThemeShapePreset.Pill => ThemeDockContourPreset.Capsule,
                    ThemeShapePreset.Square => ThemeDockContourPreset.Rectangle,
                    ThemeShapePreset.Standard => ThemeDockContourPreset.Inherit,
                    _ => ThemeDockContourPreset.Rounded,
                };
            resources[prefix + "CornerRadius"] = new CornerRadius(0);
            resources[prefix + "ContourPreset"] = (int)contour;
            resources[prefix + "ShowDisplayEdgeBorder"] = ShowDisplayEdgeBorder(appearance, island, geometry);
            resources[prefix + "EdgeCornersPreset"] = (int)geometry.EdgeCorners;
            resources[prefix + "OpenCornersPreset"] = contour == ThemeDockContourPreset.Inherit
                ? (int)ThemeDockCornerPreset.Standard
                : (int)geometry.OpenCorners;
            resources[prefix + "SlantPreset"] = (int)geometry.Slant;
            resources[prefix + "SlantAngle"] = (double)geometry.SlantAngle;
            resources[prefix + "CustomPath"] = geometry.CustomPath ?? string.Empty;
        }
    }

    internal static bool ShowDisplayEdgeBorder(
        ThemeDockAppearanceDefinition appearance,
        ThemeSurfaceDefinition island,
        ThemeDockGeometryDefinition geometry)
    {
        if (appearance.ShowDisplayEdgeBorder is { } show)
        {
            return show;
        }

        // Preserve explicit edge settings and floating outlines. A tab or a mask
        // with a flat edge can instead flow into the display or connecting strip.
        if (island.Edges is not null)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(geometry.CustomPath))
        {
            return !IsAttached(geometry);
        }

        return ThemeDockPath.Parse(geometry.CustomPath) is not { } path || !HasDisplayEdge(path);
    }

    private static bool HasDisplayEdge(ThemeDockPath path)
    {
        var start = path.Start;
        foreach (var segment in path.Segments)
        {
            if (start.Y == 0 && segment.End.Y == 0 && start.X != segment.End.X &&
                (segment.Control1?.Y ?? 0) == 0 && (segment.Control2?.Y ?? 0) == 0)
            {
                return true;
            }

            start = segment.End;
        }

        // Z can close the outline along the edge too.
        return start.Y == 0 && path.Start.Y == 0 && start.X != path.Start.X;
    }

    internal static bool IsEdgeAttached(ThemeDockAppearanceDefinition appearance) =>
        appearance.Enabled && appearance.Layout != ThemeDockLayoutPreset.FullWidth &&
        (appearance.EdgeStripThickness > 0 ||
            IsAttached(appearance.GetIslandGeometry(appearance.StartIsland)) ||
            IsAttached(appearance.GetIslandGeometry(appearance.EndIsland)));

    private static bool IsAttached(ThemeDockGeometryDefinition geometry) =>
        string.IsNullOrWhiteSpace(geometry.CustomPath) &&
        geometry.Contour is ThemeDockContourPreset.EdgeIslandSCurve or ThemeDockContourPreset.Tab;

    internal static ThemeSurfaceDefinition ResolveIslandMaterial(ThemeSurfaceDefinition canvas, ThemeSurfaceDefinition island) =>
        island.Material == ThemeMaterialPreset.Inherit ? canvas : island;

    private static void CompileDockSurface(ResourceDictionary resources, ThemeSurfaceDefinition surface, ThemeBrushResolver brushes, bool islands)
    {
        var borderBrush = brushes.CreateBorder(surface.BorderColor, surface.BorderResource);
        var border = GetBorderThickness(surface);
        var cornerRadius = GetCornerRadius(surface.Shape);

        resources["CmdPal.Dock.SurfaceCornerRadius"] = islands ? new CornerRadius(0) : cornerRadius;
        resources["CmdPal.Dock.IslandCornerRadius"] = cornerRadius;
        resources["CmdPal.Dock.SurfaceBorderBrush"] = borderBrush;
        resources["CmdPal.Dock.TransparentSurfaceBorderBrush"] = borderBrush;
        resources["CmdPal.Dock.IslandBorderBrush"] = borderBrush;
        resources["CmdPal.Dock.IslandBorderThickness"] = border;
        resources["CmdPal.Dock.SurfaceBorderThicknessTop"] = GetDockBorderThickness(surface, DockSide.Top);
        resources["CmdPal.Dock.SurfaceBorderThicknessBottom"] = GetDockBorderThickness(surface, DockSide.Bottom);
        resources["CmdPal.Dock.SurfaceBorderThicknessLeft"] = GetDockBorderThickness(surface, DockSide.Left);
        resources["CmdPal.Dock.SurfaceBorderThicknessRight"] = GetDockBorderThickness(surface, DockSide.Right);
    }

    internal static Thickness GetDockBorderThickness(ThemeSurfaceDefinition surface, DockSide side)
    {
        if (surface.Edges is not null)
        {
            return GetBorderThickness(surface);
        }

        var edge = surface.BorderThickness;
        return side switch
        {
            DockSide.Top => new Thickness(0, 0, 0, edge),
            DockSide.Bottom => new Thickness(0, edge, 0, 0),
            DockSide.Left => new Thickness(0, 0, edge, 0),
            _ => new Thickness(edge, 0, 0, 0),
        };
    }

    private static void CompileDockItems(ResourceDictionary resources, ThemeDockItemDefinition items, ThemeBrushResolver brushes, bool classicControls)
    {
        var (borderThickness, horizontalPadding, iconLabelSpacing) = GetDockItemMetrics(items);
        resources["CmdPal.Dock.ItemBackgroundBrush"] = new SolidColorBrush(ParseColor(items.BackgroundColor));
        resources["CmdPal.Dock.ItemBackgroundPointerOverBrush"] = new SolidColorBrush(ParseColor(items.PointerOverColor));
        resources["CmdPal.Dock.ItemBackgroundPressedBrush"] = new SolidColorBrush(ParseColor(items.PressedColor));
        var border = brushes.CreateBorder(items.BorderColor, classicControls ? ThemeBrushResources.Raised : null);
        resources["CmdPal.Dock.ItemBorderBrush"] = border;
        resources["CmdPal.Dock.ItemBorderBrushPointerOver"] = border;
        resources["CmdPal.Dock.ItemBorderBrushPressed"] = classicControls ? brushes.CreateBorder(items.BorderColor, ThemeBrushResources.Inset) : border;
        resources["CmdPal.Dock.ItemBorderThickness"] = new Thickness(borderThickness);
        resources["CmdPal.Dock.ItemCornerRadius"] = GetCornerRadius(items.Shape);
        resources["CmdPal.Dock.ItemShapePreset"] = (int)items.Shape;
        resources["CmdPal.Dock.ItemPadding"] = new Thickness(horizontalPadding, 0, horizontalPadding, 0);
        resources["CmdPal.Dock.ItemIconLabelSpacing"] = iconLabelSpacing;
    }

    internal static (double BorderThickness, double HorizontalPadding, double IconLabelSpacing) GetDockItemMetrics(
        ThemeDockItemDefinition items) =>
        (items.BorderThickness, items.HorizontalPadding, items.IconLabelSpacing);

    private static void CompileDockFlyout(
        ResourceDictionary resources,
        ThemeSurfaceDefinition surface,
        ThemeBrushResolver brushes)
    {
        var borderBrush = brushes.CreateBorder(surface.BorderColor, surface.BorderResource);
        var cornerRadius = GetCornerRadius(surface.Shape);

        resources["CmdPal.Dock.Flyout.CornerRadius"] = cornerRadius;
        resources["CmdPal.Dock.Flyout.SurfaceCornerRadius"] = cornerRadius;
        resources["CmdPal.Dock.Flyout.BorderThickness"] = GetBorderThickness(surface);
        resources["CmdPal.Dock.Flyout.PresenterBorderBrush"] = borderBrush;
        resources["CmdPal.Dock.Flyout.SurfaceBorderBrush"] = borderBrush;
        resources["CmdPal.Dock.Flyout.ContentBorderBrush"] = borderBrush;
        resources["CmdPal.Dock.Flyout.TopBarBorderBrush"] = borderBrush;
        resources["CmdPal.Dock.Flyout.CommandBarBorderBrush"] = borderBrush;

        if (brushes.CreateBackground(surface) is { } brush)
        {
            // Paint one continuous gradient or translucent layer across the entire flyout.
            var childBrush = new SolidColorBrush(Colors.Transparent);
            resources["CmdPal.Dock.Flyout.SurfaceBackgroundBrush"] = brush;
            resources["CmdPal.Dock.Flyout.PresenterBackgroundBrush"] = childBrush;
            resources["CmdPal.Dock.Flyout.TopBarBackgroundBrush"] = childBrush;
            resources["CmdPal.Dock.Flyout.ContentBackgroundBrush"] = childBrush;
            resources["CmdPal.Dock.Flyout.CommandBarBackgroundBrush"] = childBrush;
        }
    }

    internal static CornerRadius GetCornerRadius(ThemeShapePreset shape)
    {
        return shape switch
        {
            ThemeShapePreset.Square => new CornerRadius(0),
            ThemeShapePreset.Rounded => new CornerRadius(16),
            ThemeShapePreset.Pill => new CornerRadius(24),
            _ => new CornerRadius(8),
        };
    }

    internal static Thickness GetPanelBorderThickness(ThemePaletteRegion region, ThemePanelBorderDefinition border) => region switch
    {
        ThemePaletteRegion.SearchBar => new Thickness(0, 0, 0, border.Thickness),
        ThemePaletteRegion.CommandBar => new Thickness(0, border.Thickness, 0, 0),
        ThemePaletteRegion.Details => border.Edges is { } edges ? ToThickness(edges) : new Thickness(border.Thickness),
        _ => new Thickness(0),
    };

    internal static Thickness GetBorderThickness(ThemeSurfaceDefinition surface) =>
        surface.Edges is { } edges ? ToThickness(edges) : new Thickness(surface.BorderThickness);

    private static Thickness ToThickness(ThemeEdgeDefinition edges) => new(edges.Left, edges.Top, edges.Right, edges.Bottom);

    private static Color ParseColor(string value)
    {
        var argb = int.Parse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromArgb(
            (byte)(argb >> 24),
            (byte)(argb >> 16),
            (byte)(argb >> 8),
            (byte)argb);
    }
}
