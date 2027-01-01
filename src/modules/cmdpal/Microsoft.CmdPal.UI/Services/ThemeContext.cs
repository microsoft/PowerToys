// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Microsoft.CmdPal.UI.Services;

/// <summary>
/// Input parameters for theme computation, passed to theme providers.
/// </summary>
internal sealed record ThemeContext
{
    public ElementTheme Theme { get; init; }

    public Color Tint { get; init; }

    public ImageSource? BackgroundImageSource { get; init; }

    public Stretch BackgroundImageStretch { get; init; }

    public double BackgroundImageOpacity { get; init; }

    public int? ColorIntensity { get; init; }

    public BackdropStyle? BackdropStyle { get; init; }

    public float BackdropOpacity { get; init; } = 1.0f;

    public bool UseColorful { get; init; }

    public static ThemeContext ForPalette(SettingsModel settings, ElementTheme mode, ThemeSurfaceStyle? style, Color accent, ImageSource? image = null)
    {
        var intensity = settings.ColorizationMode == ColorizationMode.Image
            ? settings.BackgroundImageTintIntensity
            : settings.CustomThemeColorIntensity;
        intensity = Math.Clamp(intensity, 0, 100);
        var colorful = settings.ColorizationMode == ColorizationMode.Image ||
            (intensity > 0 && settings.ColorizationMode is ColorizationMode.CustomColor or ColorizationMode.WindowsAccentColor);
        return new ThemeContext
        {
            Theme = mode,
            UseColorful = UseColorfulProvider(style, colorful),
            Tint = GetTint(settings.ColorizationMode, settings.CustomThemeColor, accent),
            ColorIntensity = intensity,
            BackgroundImageSource = image,
            BackgroundImageStretch = settings.BackgroundImageFit == BackgroundImageFit.Fill ? Stretch.Fill : Stretch.UniformToFill,
            BackgroundImageOpacity = Math.Clamp(settings.BackgroundImageOpacity, 0, 100) / 100.0,
            BackdropStyle = settings.BackdropStyle,
            BackdropOpacity = Math.Clamp(settings.BackdropOpacity, 0, 100) / 100f,
        };
    }

    public static ThemeContext ForDock(DockSettings settings, ElementTheme mode, ThemeSurfaceStyle? style, Color accent, ImageSource? image = null)
    {
        var mica = settings.Backdrop is DockBackdrop.Mica or DockBackdrop.MicaAlt;
        var intensity = mica ? 0 : Math.Clamp(settings.CustomThemeColorIntensity, 0, 100);
        var colorful = intensity > 0 &&
            settings.ColorizationMode is ColorizationMode.CustomColor or ColorizationMode.WindowsAccentColor or ColorizationMode.Image;
        return new ThemeContext
        {
            Theme = mode,
            UseColorful = UseColorfulProvider(style, colorful),
            Tint = GetTint(settings.ColorizationMode, settings.CustomThemeColor, accent),
            ColorIntensity = intensity,
            BackgroundImageSource = image,
            BackgroundImageStretch = settings.BackgroundImageFit == BackgroundImageFit.Fill ? Stretch.Fill : Stretch.UniformToFill,
            BackgroundImageOpacity = Math.Clamp(settings.BackgroundImageOpacity, 0, 100) / 100.0,

            // Mica uses system defaults. Keep acrylic parameters ready for its fallback.
            BackdropStyle = ViewModels.BackdropStyle.Acrylic,
        };
    }

    private static bool UseColorfulProvider(ThemeSurfaceStyle? style, bool defaultValue) =>
        style is null or { BuiltIn: true } ? defaultValue : style.BasePreset == ThemeBasePreset.Colorful;

    private static Color GetTint(ColorizationMode mode, Color custom, Color accent) => mode switch
    {
        ColorizationMode.CustomColor or ColorizationMode.Image => custom,
        ColorizationMode.WindowsAccentColor => accent,
        _ => Color.FromArgb(0, 255, 255, 255),
    };
}
