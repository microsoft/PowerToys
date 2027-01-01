// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemeVariantDefinition
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSurfaceStyle? PaletteStyle { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSurfaceStyle? DockStyle { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSurfaceStyle? FlyoutStyle { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSemanticColorsDefinition? SemanticColors { get; init; }

    public ThemeSurfaceDefinition MainShell { get; init; } = new();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeFontDefinition? PaletteFont { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeBackgroundDefinition? SearchBarBackground { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeBackgroundDefinition? FilterButtonBackground { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeBackgroundDefinition? FilterPopupBackground { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeBackgroundDefinition? ResultsBackground { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeBackgroundDefinition? CommandBarBackground { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeBackgroundDefinition? DetailsBackground { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemePanelLayoutDefinition? SearchBarLayout { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemePanelLayoutDefinition? FilterButtonLayout { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemePanelLayoutDefinition? FilterPopupLayout { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemePanelLayoutDefinition? ResultsLayout { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemePanelLayoutDefinition? CommandBarLayout { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemePanelLayoutDefinition? DetailsLayout { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ThemeCommandBarMode CommandBarMode { get; init; }

    // Older catalogs and theme packages stored a flag. Only the mode is written on save.
    [JsonInclude]
    [JsonPropertyName("FloatingCommandBar")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    internal bool LegacyFloatingCommandBar
    {
        get => CommandBarMode == ThemeCommandBarMode.Floating;
        init
        {
            if (value && CommandBarMode == ThemeCommandBarMode.Standard)
            {
                CommandBarMode = ThemeCommandBarMode.Floating;
            }
        }
    }

    public ThemeSurfaceDefinition Dock { get; init; } = new();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeFontDefinition? DockFont { get; init; }

    public ThemeDockAppearanceDefinition DockAppearance { get; init; } = new();

    public ThemeSurfaceDefinition DockFlyout { get; init; } = new();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeFontDefinition? FlyoutFont { get; init; }

    public ThemeSurfaceStyle? GetStyle(ThemeTarget target) => target switch
    {
        ThemeTarget.Palette => PaletteStyle,
        ThemeTarget.Dock => DockStyle,
        ThemeTarget.Flyout => FlyoutStyle,
        _ => null,
    };

    public ThemeVariantDefinition WithStyle(ThemeTarget target, ThemeSurfaceStyle style) => target switch
    {
        ThemeTarget.Palette => this with { PaletteStyle = style },
        ThemeTarget.Dock => this with { DockStyle = style },
        ThemeTarget.Flyout => this with { FlyoutStyle = style },
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };
}
