// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public class ThemeDefinitionValidatorTests
{
    private readonly ThemeDefinitionValidator _validator = new();

    [TestMethod]
    public void ValidTheme_Passes()
    {
        Assert.IsTrue(_validator.ValidateTheme(CreateTheme()).IsValid);
    }

    [TestMethod]
    public void Foregrounds_RequireOneVisibleColorOrSupportedTextBrush()
    {
        var theme = CreateTheme() with
        {
            Light = new()
            {
                ResultsBackground = new() { ForegroundColor = "#80112233" },
                FilterButtonBackground = new() { ForegroundResource = "TextFillColorSecondaryBrush" },
            },
            Dark = new()
            {
                DockFlyout = new() { ForegroundResource = "AccentTextFillColorPrimaryBrush" },
                DockAppearance = new() { CenterIsland = new() { ForegroundResource = "TextOnAccentFillColorPrimaryBrush" } },
            },
        };
        Assert.IsTrue(_validator.ValidateTheme(theme).IsValid);

        var invalid = theme with
        {
            Light = new()
            {
                MainShell = new() { ForegroundColor = "#112233" },
                FilterPopupBackground = new() { ForegroundColor = "#00FFFFFF" },
                DetailsBackground = new() { ForegroundColor = "#FFFFFFFF", ForegroundResource = "TextFillColorPrimaryBrush" },
            },
            Dark = new()
            {
                Dock = new() { ForegroundResource = ThemeBrushResources.PrimaryLayer },
                DockAppearance = new() { StartIsland = new() { ForegroundResource = "UnknownBrush" } },
            },
        };
        Assert.HasCount(5, _validator.ValidateTheme(invalid).Errors);
    }

    [TestMethod]
    public void SemanticColors_RequireEightHexDigitsPerOverrideInBothVariants()
    {
        var theme = CreateTheme() with
        {
            Light = new()
            {
                SemanticColors = new()
                {
                    Info = new() { Foreground = "# FFFFFF0" },
                    Warning = new() { Background = "#FFEECC" },
                    Neutral = new() { Foreground = "#ff000000", Background = "#00000000" },
                },
            },
            Dark = new()
            {
                SemanticColors = new()
                {
                    Success = new() { Foreground = "#FF0Z8800" },
                    Error = new() { Background = "red" },
                    Neutral = new() { Background = string.Empty },
                },
            },
        };

        var errors = _validator.ValidateTheme(theme).Errors;
        Assert.HasCount(5, errors);
        Assert.IsTrue(errors.Any(error => error.Contains("Light Info foreground", StringComparison.Ordinal)));
        Assert.IsTrue(errors.Any(error => error.Contains("Light Warning background", StringComparison.Ordinal)));
        Assert.IsTrue(errors.Any(error => error.Contains("Dark Success foreground", StringComparison.Ordinal)));
        Assert.IsTrue(errors.Any(error => error.Contains("Dark Error background", StringComparison.Ordinal)));
        Assert.IsTrue(errors.Any(error => error.Contains("Dark Neutral background", StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow("UD デジタル 教科書体 N-R", true)]
    [DataRow("Me\u0301tro (Text) 2", true)]
    [DataRow("Future Uninstalled Family", true)]
    [DataRow("", false)]
    [DataRow(" ", false)]
    [DataRow("Segoe UI, Arial", false)]
    [DataRow("Arial#Bold", false)]
    [DataRow("Segoe\nUI", false)]
    [DataRow("https://example.com/font.ttf", false)]
    [DataRow("ms-appx:font.ttf", false)]
    [DataRow("..\\font.ttf", false)]
    [DataRow("Fonts/font.ttf", false)]
    public void FontFamily_AcceptsPlainLocalizedNamesWithoutFontSourceSyntax(string family, bool valid)
    {
        var theme = CreateTheme() with { Dark = new() { FlyoutFont = new() { Family = family } } };
        Assert.AreEqual(valid, ThemeDefinitionValidator.IsValidFontFamily(family));
        Assert.AreEqual(valid, _validator.ValidateTheme(theme).IsValid);
    }

    [TestMethod]
    public void FontOverrides_EnforceLimitsOnBothVariantsAndTheSmallerDock()
    {
        Assert.IsFalse(ThemeDefinitionValidator.IsValidFontFamily(null));
        var theme = CreateTheme() with
        {
            Light = new()
            {
                PaletteFont = new() { Family = new string('A', ThemeFontDefinition.MaximumFamilyLength), Size = 22, Weight = 700 },
                DockFont = new() { Size = 10, Weight = 400 },
            },
            Dark = new()
            {
                FlyoutFont = new() { Size = 22, Weight = 500 },
                DockFont = new() { Size = 14, Weight = 600 },
            },
        };
        Assert.IsTrue(_validator.ValidateTheme(theme).IsValid);

        var invalid = theme with
        {
            Light = theme.Light with { PaletteFont = new() { Family = new string('A', ThemeFontDefinition.MaximumFamilyLength + 1), Size = 9 } },
            Dark = theme.Dark with { DockFont = new() { Size = 15 }, FlyoutFont = new() { Weight = 450, Size = 23 } },
        };
        Assert.HasCount(5, _validator.ValidateTheme(invalid).Errors);
    }

    [TestMethod]
    public void ElementFonts_ValidateFamilySizeAndWeightInBothVariants()
    {
        var theme = CreateTheme() with
        {
            Light = new()
            {
                PaletteFont = new()
                {
                    SearchBox = new() { Family = "Example 書体" },
                    ItemTitle = new() { Weight = 500 },
                    ItemSubtitle = new() { Size = 10 },
                    Details = new() { Size = 22 },
                    CommandBar = new() { Family = "Tahoma", Weight = 700 },
                },
                DockFont = new() { ItemTitle = new() { Size = 14 }, ItemSubtitle = new() { Size = 10 } },
            },
            Dark = new() { FlyoutFont = new() { SearchBox = new() { Size = 22 } } },
        };
        Assert.IsTrue(_validator.ValidateTheme(theme).IsValid);

        var invalid = theme with
        {
            Light = theme.Light with { DockFont = new() { ItemTitle = new() { Size = 15 }, ItemSubtitle = new() { Size = 9 } } },
            Dark = new()
            {
                PaletteFont = new() { Details = new() { Family = "ms-appx:///font.ttf#Custom" } },
                FlyoutFont = new() { SearchBox = new() { Size = 23 }, CommandBar = new() { Weight = 750 } },
            },
        };
        Assert.HasCount(5, _validator.ValidateTheme(invalid).Errors);
    }

    [TestMethod]
    [DataRow(ThemeFontElement.SearchBox)]
    [DataRow(ThemeFontElement.Details)]
    [DataRow(ThemeFontElement.CommandBar)]
    public void DockFont_RejectsUnsupportedElementOverrides(ThemeFontElement element)
    {
        var font = new ThemeFontDefinition().WithElementFont(element, new() { Family = "Arial" });
        var theme = CreateTheme() with { Dark = new() { DockFont = font } };
        Assert.IsFalse(_validator.ValidateTheme(theme).IsValid);
    }

    [TestMethod]
    public void InvalidSurfaceValues_AreRejected()
    {
        var theme = CreateTheme() with
        {
            Light = CreateTheme().Light with
            {
                MainShell = CreateTheme().Light.MainShell with
                {
                    BackgroundColor = "not-a-color",
                    BorderThickness = 5,
                    MaterialOpacity = 101,
                },
            },
        };

        var result = _validator.ValidateTheme(theme);

        Assert.IsFalse(result.IsValid);
        Assert.IsTrue(result.Errors.Any(error => error.Contains("background color", StringComparison.OrdinalIgnoreCase)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("border thickness", StringComparison.OrdinalIgnoreCase)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("opacity", StringComparison.OrdinalIgnoreCase)));
    }

    [TestMethod]
    public void InvalidPanelBackgrounds_AreRejectedAcrossBothVariants()
    {
        var theme = CreateTheme() with
        {
            Light = new ThemeVariantDefinition
            {
                SearchBarBackground = new() { Material = (ThemeMaterialPreset)99 },
                ResultsBackground = new() { BackgroundColor = "#blue" },
            },
            Dark = new ThemeVariantDefinition
            {
                CommandBarBackground = new() { MaterialOpacity = -1 },
                DetailsBackground = new() { MaterialOpacity = 101 },
            },
        };

        var result = _validator.ValidateTheme(theme);

        Assert.AreEqual(4, result.Errors.Count);
        Assert.IsTrue(result.Errors.Any(error => error.Contains("Light search bar material", StringComparison.Ordinal)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("Light results background color", StringComparison.Ordinal)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("Dark command bar material opacity", StringComparison.Ordinal)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("Dark details pane material opacity", StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow("LayerOnAcrylicPrimaryBackgroundBrush", true)]
    [DataRow("CardBackgroundFillColorDefaultBrush", true)]
    [DataRow(null, false)]
    [DataRow("", false)]
    [DataRow("CmdPal.MainShell.ContentBackgroundBrush", false)]
    public void ResourceBackground_RequiresAnAllowedBrush(string? resource, bool valid)
    {
        var theme = CreateTheme() with
        {
            Light = new ThemeVariantDefinition
            {
                SearchBarBackground = new() { Material = ThemeMaterialPreset.Resource, BrushResource = resource },
            },
        };

        Assert.AreEqual(valid, _validator.ValidateTheme(theme).IsValid);
    }

    [TestMethod]
    [DataRow("DividerStrokeColorDefaultBrush", true)]
    [DataRow("AccentFillColorDefaultBrush", true)]
    [DataRow("LayerOnAcrylicPrimaryBackgroundBrush", false)]
    [DataRow("UnrecognizedBrush", false)]
    public void BordersOnlyAcceptStrokeResources(string resource, bool valid)
    {
        var theme = CreateTheme() with
        {
            Dark = new ThemeVariantDefinition
            {
                MainShell = new() { BorderResource = resource },
                DetailsLayout = new() { Border = new() { BorderResource = resource } },
            },
        };

        Assert.AreEqual(valid, _validator.ValidateTheme(theme).IsValid);
    }

    [TestMethod]
    [DataRow("#00FFFFFF", 0, true)]
    [DataRow("#FF172635", 360, true)]
    [DataRow("#FF172635", -1, false)]
    [DataRow("#FF172635", 361, false)]
    [DataRow(null, 90, false)]
    [DataRow("#123456", 90, false)]
    [DataRow("#FF12GG34", 90, false)]
    public void GradientSurface_RequiresAnArgbEndColorAndValidAngle(string? endColor, int angle, bool valid)
    {
        var theme = CreateTheme() with
        {
            Dark = new ThemeVariantDefinition
            {
                MainShell = new()
                {
                    Material = ThemeMaterialPreset.LinearGradient,
                    GradientEndColor = endColor,
                    GradientAngle = angle,
                },
            },
        };

        Assert.AreEqual(valid, _validator.ValidateTheme(theme).IsValid);
    }

    [TestMethod]
    public void FilterPanels_ValidateBackgroundsAndOnlyAcceptUniformBorders()
    {
        var theme = CreateTheme() with
        {
            Light = new ThemeVariantDefinition
            {
                FilterButtonBackground = new() { BackgroundColor = "#bad" },
                FilterPopupLayout = new() { Padding = new() { Top = 4 }, Border = new() { Edges = new() } },
            },
            Dark = new ThemeVariantDefinition
            {
                FilterPopupBackground = new() { MaterialOpacity = 101 },
                FilterButtonLayout = new() { Margin = new() { Right = 4 }, Border = new() { Thickness = 5 } },
            },
        };

        var result = _validator.ValidateTheme(theme);

        Assert.AreEqual(6, result.Errors.Count);
        Assert.IsTrue(result.Errors.Any(error => error.Contains("Light filter button background color", StringComparison.Ordinal)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("Dark filter popup material opacity", StringComparison.Ordinal)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("Light filter popup does not support these border edges", StringComparison.Ordinal)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("Dark filter button border thickness", StringComparison.Ordinal)));
        Assert.AreEqual(2, result.Errors.Count(error => error.Contains("does not support margin or padding", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void InvalidPanelLayout_IsRejectedAcrossBothVariants()
    {
        var theme = CreateTheme() with
        {
            Light = new ThemeVariantDefinition
            {
                SearchBarLayout = new() { Border = new() { Thickness = 5, Color = "orange" } },
                ResultsLayout = new() { Margin = new() { Bottom = -1 }, Border = new() },
            },
            Dark = new ThemeVariantDefinition
            {
                CommandBarLayout = new() { Border = new() { Edges = new() } },
                DetailsLayout = new()
                {
                    Padding = new() { Left = ThemePanelLayoutDefinition.MaximumSpacing + 1 },
                    Border = new() { Edges = new() { Right = -1 } },
                },
            },
        };

        var result = _validator.ValidateTheme(theme);
        Assert.AreEqual(7, result.Errors.Count);
        Assert.IsTrue(result.Errors.Any(error => error.Contains("Dark details pane edge border", StringComparison.Ordinal)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("Light results margin", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Catalog_DuplicateIdsAndNames_AreRejected()
    {
        var theme = CreateTheme();
        var duplicate = theme with { Id = theme.Id.ToUpperInvariant() };

        var result = _validator.ValidateCatalog(new ThemeCatalog
        {
            Themes = [theme, duplicate],
        });

        Assert.IsFalse(result.IsValid);
        Assert.IsTrue(result.Errors.Any(error => error.Contains("duplicated", StringComparison.OrdinalIgnoreCase)));
    }

    [TestMethod]
    public void InvalidGeometry_IsRejectedForBothCanvasAndIsland()
    {
        var theme = CreateTheme() with
        {
            Dark = new ThemeVariantDefinition
            {
                DockAppearance = new ThemeDockAppearanceDefinition
                {
                    Slant = (ThemeDockSlantPreset)99,
                    SlantAngle = -1,
                    EdgeStripThickness = 7,
                    EndIsland = new ThemeSurfaceDefinition
                    {
                        IslandGeometry = new ThemeDockGeometryDefinition
                        {
                            Contour = (ThemeDockContourPreset)99,
                            Slant = (ThemeDockSlantPreset)99,
                            SlantAngle = 31,
                            OpenCorners = (ThemeDockCornerPreset)99,
                        },
                    },
                },
            },
        };

        var result = _validator.ValidateTheme(theme);

        Assert.IsFalse(result.IsValid);
        Assert.AreEqual(2, result.Errors.Count(error => error.Contains("slant is not supported", StringComparison.Ordinal)));
        Assert.AreEqual(2, result.Errors.Count(error => error.Contains("slant angle", StringComparison.Ordinal)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("edge strip thickness", StringComparison.Ordinal)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("end island contour", StringComparison.Ordinal)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("end island corner preset", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void InvalidDockPresetValues_AreRejected()
    {
        var theme = CreateTheme();
        theme = theme with
        {
            Light = theme.Light with
            {
                DockAppearance = theme.Light.DockAppearance with
                {
                    Layout = (ThemeDockLayoutPreset)999,
                    Contour = (ThemeDockContourPreset)999,
                    EdgeCorners = (ThemeDockCornerPreset)999,
                    IslandSpacing = 17,
                    StartIsland = theme.Light.DockAppearance.StartIsland with
                    {
                        Edges = new ThemeEdgeDefinition { Left = 5 },
                    },
                    Items = theme.Light.DockAppearance.Items with
                    {
                        HorizontalPadding = 17,
                        IconLabelSpacing = 17,
                        PointerOverColor = "invalid",
                    },
                },
            },
        };

        var result = _validator.ValidateTheme(theme);

        Assert.IsFalse(result.IsValid);
        Assert.IsTrue(result.Errors.Any(error => error.Contains("layout", StringComparison.OrdinalIgnoreCase)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("contour", StringComparison.OrdinalIgnoreCase)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("corner preset", StringComparison.OrdinalIgnoreCase)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("island spacing", StringComparison.OrdinalIgnoreCase)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("edge border", StringComparison.OrdinalIgnoreCase)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("horizontal padding", StringComparison.OrdinalIgnoreCase)));
        Assert.IsTrue(result.Errors.Any(error => error.Contains("pointer over color", StringComparison.OrdinalIgnoreCase)));
    }

    private static ThemeDefinition CreateTheme()
    {
        return new ThemeDefinition
        {
            Id = Guid.NewGuid().ToString("D"),
            Name = "Test theme",
        };
    }
}
