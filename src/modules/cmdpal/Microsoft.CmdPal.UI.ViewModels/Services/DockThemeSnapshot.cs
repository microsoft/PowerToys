// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Microsoft.CmdPal.UI.ViewModels.Services;

/// <summary>
/// Represents a snapshot of dock theme-related visual settings, including accent color, theme preference,
/// backdrop, and background image configuration, for use in rendering the Dock UI.
/// </summary>
public sealed class DockThemeSnapshot
{
    public ThemeBasePreset? BasePreset { get; init; }

    public ThemeSurfaceDefinition? Surface { get; init; }

    public ThemeDockAppearanceDefinition? Appearance { get; init; }

    public string? BackgroundImagePath { get; init; }

    public ThemeMaterialPreset Material { get; init; } = ThemeMaterialPreset.Inherit;

    public bool ClassicControls { get; init; }

    public ThemeSemanticColorsDefinition? SemanticColors { get; init; }

    public ThemeFontDefinition? DockFont { get; init; }

    public ThemeFontDefinition? FlyoutFont { get; init; }

    public bool FlyoutClassicControls { get; init; }

    public ThemeSemanticColorsDefinition? FlyoutSemanticColors { get; init; }

    public Color FlyoutForeground { get; init; }

    public bool UseFlyoutSystemBackdrop { get; init; } = true;

    /// <summary>
    /// Gets the accent tint color used by the Dock visuals.
    /// </summary>
    public required Color Tint { get; init; }

    /// <summary>
    /// Gets the intensity of the accent tint color (0-1 range).
    /// </summary>
    public required float TintIntensity { get; init; }

    /// <summary>
    /// Gets the configured application theme preference for the Dock.
    /// </summary>
    public required ElementTheme Theme { get; init; }

    /// <summary>
    /// Gets the backdrop type for the Dock.
    /// </summary>
    public required DockBackdrop Backdrop { get; init; }

    /// <summary>
    /// Gets the image source to render as the background, if any.
    /// </summary>
    /// <remarks>
    /// Returns <see langword="null"/> when no background image is configured.
    /// </remarks>
    public required ImageSource? BackgroundImageSource { get; init; }

    /// <summary>
    /// Gets the stretch mode used to lay out the background image.
    /// </summary>
    public required Stretch BackgroundImageStretch { get; init; }

    /// <summary>
    /// Gets the opacity applied to the background image.
    /// </summary>
    /// <value>
    /// A value in the range [0, 1], where 0 is fully transparent and 1 is fully opaque.
    /// </value>
    public required double BackgroundImageOpacity { get; init; }

    /// <summary>
    /// Gets the effective acrylic backdrop parameters based on current settings and theme.
    /// </summary>
    public required BackdropParameters BackdropParameters { get; init; }

    /// <summary>
    /// Gets the blur amount for the background image.
    /// </summary>
    public required int BlurAmount { get; init; }

    /// <summary>
    /// Gets the brightness adjustment for the background (0-1 range).
    /// </summary>
    public required float BackgroundBrightness { get; init; }

    // Reloads also occur for unrelated settings and flyout-only edits. Images may be
    // recreated by a reload, so compare their source rather than the XAML instances.
    public bool HasSameAppearance(DockThemeSnapshot other) =>
        Theme == other.Theme &&
        BasePreset == other.BasePreset &&
        Surface == other.Surface &&
        Appearance == other.Appearance &&
        Material == other.Material &&
        ClassicControls == other.ClassicControls &&
        SemanticColors == other.SemanticColors &&
        DockFont == other.DockFont &&
        Backdrop == other.Backdrop &&
        BackdropParameters == other.BackdropParameters &&
        Tint == other.Tint &&
        TintIntensity == other.TintIntensity &&
        BackgroundImagePath == other.BackgroundImagePath &&
        BackgroundImageStretch == other.BackgroundImageStretch &&
        BackgroundImageOpacity == other.BackgroundImageOpacity &&
        BlurAmount == other.BlurAmount &&
        BackgroundBrightness == other.BackgroundBrightness;
}
