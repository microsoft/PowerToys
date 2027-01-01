// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Concurrent;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace Microsoft.CmdPal.UI.Services;

internal sealed class ThemeBrushResolver(ThemeBasePreset preset, bool isDark, bool isEmbeddedPreview)
{
    // Cache only literal preset colors. Never retain thread-affine brushes or system colors.
    private static readonly ConcurrentDictionary<(ThemeBasePreset Preset, bool Dark, string Key), Color> LayerColors = new();

    private ResourceDictionary? _controls;

    public bool IsEmbeddedPreview => isEmbeddedPreview;

    internal Color SemanticDefault(ThemeSemanticRole role, bool background)
    {
        var fill = ThemeSemanticResources.FillName(role);
        if (!background && role == ThemeSemanticRole.Info)
        {
            return ((SolidColorBrush)Controls[$"{fill}Brush"]).Color;
        }

        return (Color)Controls[background ? $"{fill}Background" : fill];
    }

    public Brush CreateBorder(string color, string? resource) => resource switch
    {
        ThemeBrushResources.Raised or ThemeBrushResources.Inset => (Brush)Application.Current.Resources[resource],
        null => new SolidColorBrush(ThemeMaterialResolver.ParseColor(color)),
        _ => new SolidColorBrush(ResolveColor(resource)),
    };

    public Brush CreatePanelBorder(ThemePaletteRegion region, ThemePanelBorderDefinition border)
    {
        if (region is not (ThemePaletteRegion.SearchBar or ThemePaletteRegion.CommandBar) ||
            border.BorderResource is not (ThemeBrushResources.Inset or ThemeBrushResources.Raised))
        {
            return CreateBorder(border.Color, border.BorderResource);
        }

        // A divider has only one edge. Split its thickness into two horizontal bands
        // instead of using the diagonal brush that bevels a four-sided frame.
        var (top, bottom) = GetDividerColors(isDark, border.BorderResource == ThemeBrushResources.Inset);
        if (border.Thickness < 2)
        {
            return new SolidColorBrush(top);
        }

        // Absolute coordinates start at the top of the grid. Mirror the search
        // divider onto its bottom edge, keeping the visible bands in the same order.
        var mirror = region == ThemePaletteRegion.SearchBar;
        var split = Math.Ceiling(border.Thickness / 2d) / border.Thickness;
        var offset = mirror ? 1 - split : split;
        return new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, border.Thickness),
            RelativeTransform = mirror ? new ScaleTransform { CenterY = 0.5, ScaleY = -1 } : null,
            GradientStops =
            {
                new GradientStop { Offset = offset, Color = mirror ? bottom : top },
                new GradientStop { Offset = offset, Color = mirror ? top : bottom },
            },
        };
    }

    internal static (Color Top, Color Bottom) GetDividerColors(bool dark, bool inset)
    {
        var shadow = dark ? Color.FromArgb(255, 32, 41, 53) : Color.FromArgb(255, 128, 128, 128);
        var highlight = dark ? Color.FromArgb(255, 135, 148, 165) : Color.FromArgb(255, 255, 255, 255);
        return inset ? (shadow, highlight) : (highlight, shadow);
    }

    public Brush? CreateBackground(ThemeBackgroundDefinition? background) => background?.Material switch
    {
        null or ThemeMaterialPreset.Inherit => null,
        ThemeMaterialPreset.Transparent => new SolidColorBrush(Colors.Transparent),
        ThemeMaterialPreset.Acrylic => ThemeMaterialResolver.CreateSurfaceBrush(ThemeMaterialResolver.ResolveAcrylic(background), isEmbeddedPreview),
        ThemeMaterialPreset.Resource => new SolidColorBrush(ResolveColor(background.BrushResource!)) { Opacity = background.MaterialOpacity / 100d },
        ThemeMaterialPreset.LinearGradient => CreateGradient(background),
        _ => new SolidColorBrush(ThemeMaterialResolver.GetPreviewSurfaceColor(background)),
    };

    internal static LinearGradientBrush CreateGradient(ThemeBackgroundDefinition background)
    {
        var (start, end) = GetGradientPoints(background.GradientAngle);
        return new LinearGradientBrush
        {
            StartPoint = start,
            EndPoint = end,
            Opacity = background.MaterialOpacity / 100d,
            GradientStops =
            {
                new GradientStop { Offset = 0, Color = ThemeMaterialResolver.ParseColor(background.BackgroundColor) },
                new GradientStop { Offset = 1, Color = ThemeMaterialResolver.ParseColor(background.GradientEndColor!) },
            },
        };
    }

    internal static (Point Start, Point End) GetGradientPoints(int angle)
    {
        // Project the corners onto the gradient axis so both stops reach the edges.
        var (sin, cos) = Math.SinCos(angle * (Math.PI / 180));
        var extent = (Math.Abs(cos) + Math.Abs(sin)) / 2;
        return (new Point(0.5 - (cos * extent), 0.5 - (sin * extent)), new Point(0.5 + (cos * extent), 0.5 + (sin * extent)));
    }

    internal Color ResolveColor(string key)
    {
        // Only validated brush names reach this point. The draft's variant can differ
        // from both the app theme and the currently active CmdPal preset.
        if (key is ThemeBrushResources.PrimaryLayer or ThemeBrushResources.SecondaryLayer)
        {
            if (preset == ThemeBasePreset.Colorful && isDark && key == ThemeBrushResources.PrimaryLayer)
            {
                return (Color)Controls["LayerOnAccentAcrylicFillColorDefault"];
            }

            return LayerColors.GetOrAdd((preset, isDark, key), static layer =>
            {
                var resources = new ResourceDictionary
                {
                    Source = new Uri(layer.Preset == ThemeBasePreset.Colorful
                        ? "ms-appx:///Styles/Theme.Colorful.xaml"
                        : "ms-appx:///Styles/Theme.Normal.xaml"),
                };
                var variant = (ResourceDictionary)resources.ThemeDictionaries[layer.Dark ? "Dark" : "Light"];
                return ((SolidColorBrush)variant[layer.Key]).Color;
            });
        }

        // Most WinUI brushes reference a ThemeResource color that follows the host
        // even on an explicit dictionary lookup. Read that variant's color directly.
        // The accent brush instead references a variant-specific system accent.
        return key is ThemeBrushResources.Accent or "AccentTextFillColorPrimaryBrush"
            ? ((SolidColorBrush)Controls[key]).Color
            : (Color)Controls[key[..^"Brush".Length]];
    }

    private ResourceDictionary Controls => _controls ??= (ResourceDictionary)Application.Current.Resources.MergedDictionaries
        .OfType<XamlControlsResources>().First().ThemeDictionaries[isDark ? "Default" : "Light"];
}
