// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Microsoft.CmdPal.UI.Services;

internal static class ThemeMaterialResolver
{
    internal static Brush CreateSurfaceBrush(BackdropParameters backdrop, bool isEmbeddedPreview)
    {
        var kind = BackdropStyles.Get(backdrop.Style).ControllerKind;
        if (kind is BackdropControllerKind.Acrylic or BackdropControllerKind.AcrylicThin)
        {
            // Embedded acrylic samples the wallpaper beneath the card in the same window.
            return new AcrylicBrush
            {
                TintColor = backdrop.TintColor,
                TintOpacity = backdrop.EffectiveOpacity,
                TintLuminosityOpacity = backdrop.EffectiveLuminosityOpacity,

                // An embedded preview can still show the wallpaper and tint strength
                // when the system has disabled acrylic. Keep live fallbacks opaque.
                FallbackColor = isEmbeddedPreview ? GetTintColor(backdrop) : backdrop.FallbackColor,
            };
        }

        return new SolidColorBrush(GetBackdropFallbackColor(backdrop, kind));
    }

    internal static Color GetBackdropFallbackColor(
        BackdropParameters backdrop,
        BackdropControllerKind kind)
        => kind == BackdropControllerKind.Solid ? GetTintColor(backdrop) : backdrop.FallbackColor;

    private static Color GetTintColor(BackdropParameters backdrop) =>
        Color.FromArgb(
            (byte)(backdrop.EffectiveOpacity * 255),
            backdrop.TintColor.R,
            backdrop.TintColor.G,
            backdrop.TintColor.B);

    internal static Color GetPreviewSurfaceColor(ThemeBackgroundDefinition surface)
    {
        var color = ParseColor(surface.BackgroundColor);
        return Color.FromArgb(
            (byte)(color.A * (surface.MaterialOpacity / 100d)),
            color.R,
            color.G,
            color.B);
    }

    internal static Color ResolveForeground(ThemeBackgroundDefinition? surface, ThemeBrushResolver brushes) =>
        surface switch
        {
            { ForegroundResource: { } key } => brushes.ResolveColor(key),
            { ForegroundColor: { } color } => ParseColor(color),
            _ => default,
        };

    internal static bool HasLowContrast(ThemeBackgroundDefinition surface, ThemeBackgroundDefinition? parent, bool isDark, ThemeBrushResolver brushes)
    {
        var foreground = ResolveForeground(surface, brushes);
        if (foreground.A == 0)
        {
            return false;
        }

        // This is advisory. Acrylic depends on the desktop and a gradient may vary across a row.
        var underlay = GetBackground(parent, null, isDark, brushes);
        var fill = GetBackground(surface, underlay, isDark, brushes);
        return fill is { } color && ColorContrast.Ratio(foreground, color) < 4.5;
    }

    internal static (ThemeFilterAppearance Button, ThemeFilterAppearance Popup) ResolveFilters(
        ThemeVariantDefinition variant,
        bool isDark,
        ThemeBrushResolver brushes)
    {
        if (variant.FilterButtonBackground is null && variant.FilterButtonLayout is null &&
            variant.FilterPopupBackground is null && variant.FilterPopupLayout is null)
        {
            return default;
        }

        var shell = GetBackground(variant.MainShell, null, isDark, brushes);
        return (
            Resolve(variant.FilterButtonBackground, variant.FilterButtonLayout?.Border, variant.SearchBarBackground),
            Resolve(variant.FilterPopupBackground, variant.FilterPopupLayout?.Border, variant.ResultsBackground));

        ThemeFilterAppearance Resolve(ThemeBackgroundDefinition? background, ThemePanelBorderDefinition? border, ThemeBackgroundDefinition? panel)
        {
            var fill = brushes.CreateBackground(background);
            var stroke = border is null ? null : brushes.CreateBorder(border.Color, border.BorderResource);
            var parent = GetBackground(panel, shell, isDark, brushes);
            return new(fill, stroke, border?.Thickness, GetFilterTextColor(background, parent, isDark, brushes));
        }
    }

    internal static Color GetFilterTextColor(ThemeBackgroundDefinition? background, Color? parent, bool isDark, ThemeBrushResolver brushes)
    {
        var foreground = ResolveForeground(background, brushes);
        if (foreground.A != 0 || background is null or { Material: ThemeMaterialPreset.Inherit })
        {
            return foreground;
        }

        // Even a native-polarity foreground must mask a conflicting search bar override.
        var color = GetBackground(background, parent, isDark, brushes);
        var black = color is { } fill ? ColorContrast.PreferBlack(fill.R, fill.G, fill.B) : !isDark;
        return black ? Color.FromArgb(255, 0, 0, 0) : Color.FromArgb(255, 255, 255, 255);
    }

    internal static ThemePaletteTextColors GetPaletteTextColors(
        ThemeVariantDefinition variant,
        ThemeSurfaceStyle style,
        bool isDark,
        ThemeBrushResolver brushes)
    {
        if (style.BuiltIn)
        {
            return default;
        }

        var palette = ResolveForeground(variant.MainShell, brushes);
        var shell = GetBackground(variant.MainShell, null, isDark, brushes);
        var results = GetBackground(variant.ResultsBackground, shell, isDark, brushes);
        var contentText = PanelForeground(variant.ResultsBackground, results);
        var detailsText = PanelForeground(variant.DetailsBackground, null);
        if (detailsText.A == 0 && !style.ClassicControls)
        {
            var details = variant.DetailsBackground is null or { Material: ThemeMaterialPreset.Inherit }
                ? Composite(brushes.ResolveColor("CardBackgroundFillColorDefaultBrush"), results, isDark)
                : GetBackground(variant.DetailsBackground, results, isDark, brushes);
            detailsText = TextOn(details, isDark);
        }

        if (contentText.A != 0 && detailsText.A == 0)
        {
            // Mask the parent override when the inner pane needs the original polarity.
            detailsText = isDark ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 0, 0, 0);
        }

        return new ThemePaletteTextColors(
            PanelForeground(variant.SearchBarBackground, GetBackground(variant.SearchBarBackground, shell, isDark, brushes)),
            contentText,
            PanelForeground(variant.CommandBarBackground, GetBackground(variant.CommandBarBackground, shell, isDark, brushes)),
            detailsText);

        Color PanelForeground(ThemeBackgroundDefinition? panel, Color? background)
        {
            var foreground = ResolveForeground(panel, brushes);
            if (foreground.A != 0)
            {
                return foreground;
            }

            return palette.A != 0 || style.ClassicControls ? palette : TextOn(background, isDark);
        }
    }

    internal static Color GetPaletteTextColor(ThemeBackgroundDefinition? background, Color? parent, bool isDark, ThemeBrushResolver? brushes = null) =>
        TextOn(GetBackground(background, parent, isDark, brushes), isDark);

    private static Color TextOn(Color? background, bool isDark)
    {
        if (background is not { } fill || ColorContrast.PreferBlack(fill.R, fill.G, fill.B) != isDark)
        {
            // A transparent value leaves the native foreground and state brushes intact.
            return default;
        }

        return isDark ? Color.FromArgb(255, 0, 0, 0) : Color.FromArgb(255, 255, 255, 255);
    }

    private static Color? GetBackground(ThemeBackgroundDefinition? background, Color? parent, bool isDark, ThemeBrushResolver? brushes)
    {
        if (background is null or { Material: ThemeMaterialPreset.Transparent or ThemeMaterialPreset.Inherit })
        {
            return parent;
        }

        var color = background.Material == ThemeMaterialPreset.Resource && brushes is not null
            ? brushes.ResolveColor(background.BrushResource!)
            : ParseColor(background.BackgroundColor);
        if (background.Material == ThemeMaterialPreset.LinearGradient)
        {
            var end = ParseColor(background.GradientEndColor!);
            color = Color.FromArgb(
                (byte)((color.A + end.A) / 2),
                (byte)((color.R + end.R) / 2),
                (byte)((color.G + end.G) / 2),
                (byte)((color.B + end.B) / 2));
        }

        var alpha = (byte)(color.A * background.MaterialOpacity / 100);
        if (alpha == 0)
        {
            return parent;
        }

        // Desktop acrylic has no stable sample. Estimate a dominant tint over a dark
        // desktop so a light variant can still use light text on translucent colors.
        if (parent is null && background.Material == ThemeMaterialPreset.Acrylic && alpha < 128)
        {
            return null;
        }

        color.A = alpha;
        return Composite(color, parent, isDark || background.Material == ThemeMaterialPreset.Acrylic);
    }

    private static Color Composite(Color color, Color? parent, bool dark)
    {
        var underlay = parent ?? (dark
            ? Color.FromArgb(255, 32, 32, 32)
            : Color.FromArgb(255, 255, 255, 255));
        return Color.FromArgb(
            255,
            ColorContrast.Composite(color.R, color.A, underlay.R),
            ColorContrast.Composite(color.G, color.A, underlay.G),
            ColorContrast.Composite(color.B, color.A, underlay.B));
    }

    internal static bool ShouldUseFlyoutSystemBackdrop(ThemeMaterialPreset material) =>
        material == ThemeMaterialPreset.Inherit;

    public static ThemeMaterialResolution ResolveDock(
        ThemeSurfaceDefinition surface,
        ThemeDockAppearanceDefinition appearance,
        BackdropParameters inherited)
    {
        if (appearance.Enabled && appearance.Layout != ThemeDockLayoutPreset.FullWidth)
        {
            return new(
                ThemeMaterialPreset.Transparent,
                new BackdropParameters(
                    Color.FromArgb(0, 0, 0, 0),
                    Color.FromArgb(0, 0, 0, 0),
                    0,
                    0,
                    BackdropStyle.Clear),
                true);
        }

        return Resolve(surface, inherited);
    }

    public static ThemeMaterialResolution Resolve(
        ThemeSurfaceDefinition surface,
        BackdropParameters inherited)
    {
        return surface.Material switch
        {
            ThemeMaterialPreset.Inherit => new(surface.Material, inherited, false),
            ThemeMaterialPreset.Solid => new(surface.Material, ResolveSolid(surface), true),
            ThemeMaterialPreset.Transparent or ThemeMaterialPreset.Resource or ThemeMaterialPreset.LinearGradient => new(
                surface.Material,
                new BackdropParameters(
                    Color.FromArgb(0, 0, 0, 0),
                    Color.FromArgb(0, 0, 0, 0),
                    0,
                    0,
                    BackdropStyle.Clear),
                true),
            _ => new(ThemeMaterialPreset.Acrylic, ResolveAcrylic(surface), true),
        };
    }

    private static BackdropParameters ResolveSolid(ThemeSurfaceDefinition surface)
    {
        var color = ParseColor(surface.BackgroundColor);
        var opacity = GetMaterialOpacity(surface, color);
        return new BackdropParameters(color, color, opacity, opacity, BackdropStyle.Clear);
    }

    internal static BackdropParameters ResolveAcrylic(ThemeBackgroundDefinition surface)
    {
        var color = ParseColor(surface.BackgroundColor);
        var opacity = GetMaterialOpacity(surface, color);
        var acrylic = BackdropStyles.Get(BackdropStyle.Acrylic);

        // Alpha is already included in the material opacity. Use the same tint and
        // luminosity scales as the palette so full-strength acrylic still shows blur.
        var tint = Color.FromArgb(255, color.R, color.G, color.B);
        return new BackdropParameters(
            tint,
            tint,
            acrylic.ComputeEffectiveOpacity(opacity),
            acrylic.BaseLuminosityOpacity * opacity,
            BackdropStyle.Acrylic);
    }

    private static float GetMaterialOpacity(ThemeBackgroundDefinition surface, Color color) =>
        Math.Clamp((color.A / 255f) * (surface.MaterialOpacity / 100f), 0, 1);

    internal static Color ParseColor(string value)
    {
        var argb = int.Parse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromArgb(
            (byte)(argb >> 24),
            (byte)(argb >> 16),
            (byte)(argb >> 8),
            (byte)argb);
    }
}

internal readonly record struct ThemeMaterialResolution(
    ThemeMaterialPreset Material,
    BackdropParameters Backdrop,
    bool IsExplicit);
