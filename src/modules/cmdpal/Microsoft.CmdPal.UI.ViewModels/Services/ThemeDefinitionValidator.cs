// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Text;
using Microsoft.CmdPal.UI.ViewModels.Settings;

namespace Microsoft.CmdPal.UI.ViewModels.Services;

public sealed class ThemeDefinitionValidator
{
    public const int MaximumThemes = 100;
    public const int MaximumNameLength = 64;

    public ThemeValidationResult ValidateCatalog(ThemeCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var errors = new List<string>();
        if (catalog.SchemaVersion != ThemeCatalog.CurrentSchemaVersion)
        {
            errors.Add($"Unsupported catalog schema version '{catalog.SchemaVersion}'.");
        }

        if (catalog.Themes.Count > MaximumThemes)
        {
            errors.Add($"A catalog can contain at most {MaximumThemes} themes.");
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var theme in catalog.Themes)
        {
            foreach (var error in ValidateTheme(theme).Errors)
            {
                errors.Add(error);
            }

            if (!ids.Add(theme.Id))
            {
                errors.Add($"Theme ID '{theme.Id}' is duplicated.");
            }

            if (!names.Add(theme.Name.Trim()))
            {
                errors.Add($"Theme name '{theme.Name}' is duplicated.");
            }
        }

        return new(errors);
    }

    public ThemeValidationResult ValidateTheme(ThemeDefinition theme)
    {
        ArgumentNullException.ThrowIfNull(theme);

        var errors = new List<string>();
        if (theme.SchemaVersion != ThemeDefinition.CurrentSchemaVersion)
        {
            errors.Add($"Theme '{theme.Name}' uses an unsupported schema version.");
        }

        if (!Guid.TryParseExact(theme.Id, "D", out _))
        {
            errors.Add("Theme ID must be a GUID.");
        }

        if (string.IsNullOrWhiteSpace(theme.Name) || theme.Name.Trim().Length > MaximumNameLength)
        {
            errors.Add($"Theme name must be between 1 and {MaximumNameLength} characters.");
        }

        if (theme.Metadata is { } metadata)
        {
            if (metadata.Author is null || metadata.Author.Length > ThemeMetadata.MaximumAuthorLength || metadata.Author.Any(char.IsControl))
            {
                errors.Add($"Theme author must be a single line of up to {ThemeMetadata.MaximumAuthorLength} characters.");
            }

            if (metadata.Description is null || metadata.Description.Length > ThemeMetadata.MaximumDescriptionLength ||
                metadata.Description.Any(c => char.IsControl(c) && c is not ('\r' or '\n')))
            {
                errors.Add($"Theme description must be up to {ThemeMetadata.MaximumDescriptionLength} characters.");
            }
        }

        if (!Enum.IsDefined(theme.BasePreset))
        {
            errors.Add("The base theme preset is not supported.");
        }

        if (theme.UnlinkedProperties?.Any(key => string.IsNullOrEmpty(key) || !ThemeStructuralProperty.All.ContainsKey(key)) == true)
        {
            errors.Add("The theme contains an unknown unlinked property.");
        }

        ValidateVariant("Light", theme.Light, errors);
        ValidateVariant("Dark", theme.Dark, errors);
        return new(errors);
    }

    private static void ValidateVariant(string variantName, ThemeVariantDefinition variant, List<string> errors)
    {
        ValidateSemanticColors(variantName, variant.SemanticColors, errors);
        foreach (var style in new[] { variant.PaletteStyle, variant.DockStyle, variant.FlyoutStyle })
        {
            if (style is not null)
            {
                if (!Enum.IsDefined(style.BasePreset))
                {
                    errors.Add($"The {variantName} surface preset is not supported.");
                }

                ValidateSemanticColors(variantName, style.SemanticColors, errors);
            }
        }

        if (!Enum.IsDefined(variant.CommandBarMode))
        {
            errors.Add($"The {variantName} command bar mode is not supported.");
        }

        ValidateSurface($"{variantName} main palette", variant.MainShell, errors);
        ValidateFont($"{variantName} main palette", variant.PaletteFont, errors);
        ValidateBackground($"{variantName} search bar", variant.SearchBarBackground, errors);
        ValidateBackground($"{variantName} filter button", variant.FilterButtonBackground, errors);
        ValidateBackground($"{variantName} filter popup", variant.FilterPopupBackground, errors);
        ValidateBackground($"{variantName} results", variant.ResultsBackground, errors);
        ValidateBackground($"{variantName} command bar", variant.CommandBarBackground, errors);
        ValidateBackground($"{variantName} details pane", variant.DetailsBackground, errors);
        ValidatePanelLayout($"{variantName} search bar", variant.SearchBarLayout, ThemePaletteRegion.SearchBar, errors);
        ValidatePanelLayout($"{variantName} filter button", variant.FilterButtonLayout, ThemePaletteRegion.FilterButton, errors);
        ValidatePanelLayout($"{variantName} filter popup", variant.FilterPopupLayout, ThemePaletteRegion.FilterPopup, errors);
        ValidatePanelLayout($"{variantName} results", variant.ResultsLayout, ThemePaletteRegion.Results, errors);
        ValidatePanelLayout($"{variantName} command bar", variant.CommandBarLayout, ThemePaletteRegion.CommandBar, errors);
        ValidatePanelLayout($"{variantName} details pane", variant.DetailsLayout, ThemePaletteRegion.Details, errors);
        ValidateSurface($"{variantName} dock", variant.Dock, errors);
        ValidateFont($"{variantName} dock", variant.DockFont, errors, isDock: true);
        ValidateDockAppearance($"{variantName} dock appearance", variant.DockAppearance, errors);
        ValidateSurface($"{variantName} dock flyout", variant.DockFlyout, errors);
        ValidateFont($"{variantName} dock flyout", variant.FlyoutFont, errors);
    }

    private static void ValidateSemanticColors(string variant, ThemeSemanticColorsDefinition? colors, List<string> errors)
    {
        if (colors is null)
        {
            return;
        }

        foreach (var role in Enum.GetValues<ThemeSemanticRole>())
        {
            var pair = colors.Get(role);
            if (pair?.Foreground is { } foreground && !TryParseColor(foreground))
            {
                errors.Add($"{variant} {role} foreground color must use #AARRGGBB.");
            }

            if (pair?.Background is { } background && !TryParseColor(background))
            {
                errors.Add($"{variant} {role} background color must use #AARRGGBB.");
            }
        }
    }

    private static void ValidateFont(string name, ThemeFontDefinition? font, List<string> errors, bool isDock = false)
    {
        if (font is null)
        {
            return;
        }

        var maximumSize = isDock ? ThemeFontDefinition.MaximumDockSize : ThemeFontDefinition.MaximumSize;
        ValidateFontValues(name, font.Family, font.Size, font.Weight, maximumSize, errors);
        ValidateElement("item title", font.ItemTitle);
        ValidateElement("item subtitle", font.ItemSubtitle);
        if (isDock)
        {
            if (font.SearchBox is not null || font.Details is not null || font.CommandBar is not null)
            {
                errors.Add($"{name} only supports font overrides for item titles and subtitles.");
            }
        }
        else
        {
            ValidateElement("search box", font.SearchBox);
            ValidateElement("details", font.Details);
            ValidateElement("command bar", font.CommandBar);
        }

        void ValidateElement(string label, ThemeElementFontDefinition? element)
        {
            if (element is not null)
            {
                ValidateFontValues($"{name} {label}", element.Family, element.Size, element.Weight, maximumSize, errors);
            }
        }
    }

    private static void ValidateFontValues(string name, string? family, int? size, int? weight, int maximumSize, List<string> errors)
    {
        if (family is not null && !IsValidFontFamily(family))
        {
            errors.Add($"{name} font must be a single family name of up to {ThemeFontDefinition.MaximumFamilyLength} characters.");
        }

        if (size < ThemeFontDefinition.MinimumSize || size > maximumSize)
        {
            errors.Add($"{name} font size must be between {ThemeFontDefinition.MinimumSize} and {maximumSize}.");
        }

        if (weight is not (null or 300 or 400 or 500 or 600 or 700))
        {
            errors.Add($"{name} font weight must be 300, 400, 500, 600 or 700.");
        }
    }

    public static bool IsValidFontFamily(string? family)
    {
        // A portable theme can name a family absent on this device. Exclude XAML font source
        // syntax (paths, URIs and fallback lists) while allowing localized family names.
        if (string.IsNullOrEmpty(family) || family.Length > ThemeFontDefinition.MaximumFamilyLength || family != family.Trim())
        {
            return false;
        }

        var hasName = false;
        foreach (var rune in family.EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune))
            {
                hasName = true;
            }
            else if (rune.Value is not (' ' or '-' or '_' or '.' or '+' or '&' or '\'' or '’' or '(' or ')') &&
                     Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.SpaceSeparator))
            {
                return false;
            }
        }

        return hasName;
    }

    private static void ValidateBackground(string name, ThemeBackgroundDefinition? background, List<string> errors)
    {
        if (background is null)
        {
            return;
        }

        if (!Enum.IsDefined(background.Material))
        {
            errors.Add($"{name} material is not supported.");
        }

        if (background.MaterialOpacity is < 0 or > 100)
        {
            errors.Add($"{name} material opacity must be between 0 and 100.");
        }

        if (!TryParseColor(background.BackgroundColor))
        {
            errors.Add($"{name} background color must use #AARRGGBB.");
        }

        if (background.ForegroundColor is { } foreground && (!TryParseColor(foreground) || foreground.StartsWith("#00", StringComparison.Ordinal)))
        {
            errors.Add($"{name} foreground color must use #AARRGGBB with nonzero opacity.");
        }

        if (background.ForegroundResource is { } resource)
        {
            if (!ThemeBrushResources.Foregrounds.Contains(resource))
            {
                errors.Add($"{name} foreground brush is not supported.");
            }

            if (background.ForegroundColor is not null)
            {
                errors.Add($"{name} cannot specify both a foreground color and a foreground brush.");
            }
        }

        if (background.Material == ThemeMaterialPreset.Resource
            ? background.BrushResource is null || !ThemeBrushResources.Fills.Contains(background.BrushResource)
            : background.BrushResource is not null)
        {
            errors.Add($"{name} requires a supported background brush for the selected material.");
        }

        if (background.Material == ThemeMaterialPreset.LinearGradient)
        {
            if (background.GradientEndColor is null || !TryParseColor(background.GradientEndColor))
            {
                errors.Add($"{name} gradient end color must use #AARRGGBB.");
            }

            if (background.GradientAngle is < 0 or > 360)
            {
                errors.Add($"{name} gradient angle must be between 0 and 360 degrees.");
            }
        }
        else if (background.GradientEndColor is not null || background.GradientAngle != 0)
        {
            errors.Add($"{name} gradient properties require a linear gradient.");
        }
    }

    private static void ValidatePanelLayout(string name, ThemePanelLayoutDefinition? layout, ThemePaletteRegion region, List<string> errors)
    {
        const int maximum = ThemePanelLayoutDefinition.MaximumSpacing;
        if (region is ThemePaletteRegion.FilterButton or ThemePaletteRegion.FilterPopup && (layout?.Margin is not null || layout?.Padding is not null))
        {
            errors.Add($"{name} does not support margin or padding.");
        }
        else if (layout?.Margin?.IsWithin(maximum) == false || layout?.Padding?.IsWithin(maximum) == false)
        {
            errors.Add($"{name} margin and padding must be between 0 and {maximum}.");
        }

        if (layout?.Border is not { } border)
        {
            return;
        }

        if (region == ThemePaletteRegion.Results || (region != ThemePaletteRegion.Details && border.Edges is not null))
        {
            errors.Add($"{name} does not support these border edges.");
        }

        ValidateBorder(name, border.Color, border.BorderResource, border.Thickness, border.Edges, errors);
    }

    private static void ValidateSurface(string name, ThemeSurfaceDefinition surface, List<string> errors)
    {
        ValidateBackground(name, surface, errors);

        if (!Enum.IsDefined(surface.Shape))
        {
            errors.Add($"{name} shape is not supported.");
        }

        ValidateBorder(name, surface.BorderColor, surface.BorderResource, surface.BorderThickness, surface.Edges, errors);

        if (surface.IslandGeometry is { } geometry)
        {
            ValidateDockGeometry(name, geometry, errors);
        }
    }

    private static void ValidateBorder(string name, string color, string? resource, int thickness, ThemeEdgeDefinition? edges, List<string> errors)
    {
        if (resource is not null && !ThemeBrushResources.Strokes.Contains(resource))
        {
            errors.Add($"{name} border brush is not supported.");
        }

        if (thickness is < 0 or > 4)
        {
            errors.Add($"{name} border thickness must be between 0 and 4.");
        }

        if (edges?.IsWithin(4) == false)
        {
            errors.Add($"{name} edge border thickness must be between 0 and 4.");
        }

        if (!TryParseColor(color))
        {
            errors.Add($"{name} border color must use #AARRGGBB.");
        }
    }

    private static void ValidateDockGeometry(string name, ThemeDockGeometryDefinition geometry, List<string> errors)
    {
        if (!Enum.IsDefined(geometry.Contour))
        {
            errors.Add($"{name} contour is not supported.");
        }

        if (!Enum.IsDefined(geometry.Slant))
        {
            errors.Add($"{name} slant is not supported.");
        }

        if (geometry.SlantAngle is < 0 or > ThemeDockGeometryDefinition.MaximumSlantAngle)
        {
            errors.Add($"{name} slant angle must be between 0 and {ThemeDockGeometryDefinition.MaximumSlantAngle} degrees.");
        }

        if (!ThemeDockPath.IsValid(geometry.CustomPath))
        {
            errors.Add($"{name} custom path is invalid.");
        }

        if (!Enum.IsDefined(geometry.EdgeCorners) || !Enum.IsDefined(geometry.OpenCorners))
        {
            errors.Add($"{name} corner preset is not supported.");
        }
    }

    private static void ValidateDockAppearance(string name, ThemeDockAppearanceDefinition appearance, List<string> errors)
    {
        ValidateDockGeometry(name, appearance, errors);

        if (!Enum.IsDefined(appearance.Layout))
        {
            errors.Add($"{name} layout is not supported.");
        }

        if (appearance.EdgeStripThickness is < 0 or > ThemeDockAppearanceDefinition.MaximumEdgeStripThickness)
        {
            errors.Add($"{name} edge strip thickness must be between 0 and {ThemeDockAppearanceDefinition.MaximumEdgeStripThickness}.");
        }

        if (!Enum.IsDefined(appearance.Density))
        {
            errors.Add($"{name} density is not supported.");
        }

        if (appearance.IslandSpacing is < 0 or > 16)
        {
            errors.Add($"{name} island spacing must be between 0 and 16.");
        }

        ValidateSurface($"{name} start island", appearance.StartIsland, errors);
        ValidateSurface($"{name} center island", appearance.CenterIsland, errors);
        ValidateSurface($"{name} end island", appearance.EndIsland, errors);
        ValidateDockItems($"{name} items", appearance.Items, errors);
    }

    private static void ValidateDockItems(string name, ThemeDockItemDefinition items, List<string> errors)
    {
        if (!Enum.IsDefined(items.Shape))
        {
            errors.Add($"{name} shape is not supported.");
        }

        if (items.BorderThickness is < 0 or > 4)
        {
            errors.Add($"{name} border thickness must be between 0 and 4.");
        }

        if (items.HorizontalPadding is < 0 or > 16)
        {
            errors.Add($"{name} horizontal padding must be between 0 and 16.");
        }

        if (items.IconLabelSpacing is < 0 or > 16)
        {
            errors.Add($"{name} icon and label spacing must be between 0 and 16.");
        }

        if (!TryParseColor(items.BackgroundColor))
        {
            errors.Add($"{name} background color must use #AARRGGBB.");
        }

        if (!TryParseColor(items.PointerOverColor))
        {
            errors.Add($"{name} pointer over color must use #AARRGGBB.");
        }

        if (!TryParseColor(items.PressedColor))
        {
            errors.Add($"{name} pressed color must use #AARRGGBB.");
        }

        if (!TryParseColor(items.BorderColor))
        {
            errors.Add($"{name} border color must use #AARRGGBB.");
        }
    }

    public static bool TryParseColor(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 9 || value[0] != '#')
        {
            return false;
        }

        return int.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);
    }
}
