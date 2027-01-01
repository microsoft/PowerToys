// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Windows.Foundation;
using Windows.UI;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public class ThemeBuilderViewModelTests
{
    private static readonly string[] SavedThemeNames = ["Built-in", "Forest", "Ocean"];
    private static readonly string[] BuiltInOnly = ["Built-in"];

    [TestMethod]
    public void Search_FindsAllWordsAcrossNameAndAuthorWithoutChangingOrderOrIdentity()
    {
        var themes = Enumerable.Range(1, ThemeDefinitionValidator.MaximumThemes)
            .Select(index => new ThemeDefinition
            {
                Id = Guid.NewGuid().ToString("D"),
                Name = $"Harbor {index}",
                Metadata = index % 2 == 0 ? new ThemeMetadata { Author = "North Studio" } : null,
            }).ToArray();

        Assert.AreSame(themes, ThemeSearch.Filter(themes, "  "));
        var results = ThemeSearch.Filter(themes, "  nORTH   harBOR ");
        Assert.AreEqual(themes.Length / 2, results.Count);
        Assert.AreSame(themes[1], results[0]);
        Assert.AreSame(themes[^1], results[^1]);
        Assert.AreSame(themes[^1], ThemeSearch.Filter(themes, "studio " + themes.Length).Single());
    }

    [TestMethod]
    public void Search_KeepsTheDraftAndSelectsTheCorrectSavedThemeAfterFiltering()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var forest = editor.Draft;
        editor.ThemeFilter = "ocean";
        Assert.IsNull(editor.SelectedSavedTheme);
        Assert.AreSame(forest, editor.Draft);
        Assert.IsFalse(editor.NoMatchingThemes);
        var ocean = editor.VisibleThemes.Single();
        editor.SelectTheme(editor.Themes.IndexOf(ocean));
        Assert.AreSame(ocean, editor.Draft);
        Assert.AreEqual(1, editor.SelectedThemeIndex);

        editor.ThemeFilter = "missing";
        Assert.IsTrue(editor.NoMatchingThemes);
        Assert.IsNull(editor.SelectedSavedTheme);
        Assert.AreSame(ocean, editor.Draft);
        editor.ThemeFilter = string.Empty;
        Assert.AreSame(ocean, editor.SelectedSavedTheme);
        Assert.AreSame(editor.Themes, editor.VisibleThemes);
        Assert.IsFalse(editor.IsDirty);
    }

    [TestMethod]
    public void Search_RevealsSavedThemeAfterRenamingItOutsideTheFilter()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        editor.ThemeFilter = "forest";
        editor.ThemeName = "Evergreen";
        Assert.IsTrue(editor.TrySave());
        Assert.IsFalse(editor.NoMatchingThemes);
        Assert.AreEqual(string.Empty, editor.ThemeFilter);
        Assert.AreEqual("Evergreen", editor.SelectedSavedTheme?.Name);
        Assert.AreEqual(2, editor.VisibleThemes.Count);
    }

    [TestMethod]
    public void FullLibrary_AllowsEditingAndReenablesCreationAfterDeletion()
    {
        var catalog = new TestThemeCatalogService();
        var themes = Enumerable.Range(1, ThemeDefinitionValidator.MaximumThemes)
            .Select(i => new ThemeDefinition { Id = Guid.NewGuid().ToString("D"), Name = $"Theme {i}" });
        Assert.IsTrue(catalog.TrySave(new ThemeCatalog { Themes = [.. themes] }, out _));
        var editor = new ThemeBuilderViewModel(catalog, new TestSettingsService(), new ThemeDefinitionValidator());
        var original = editor.Draft;
        editor.ThemeFilter = "Theme 42";
        Assert.IsTrue(editor.IsCatalogFull);
        Assert.IsFalse(editor.CanAddTheme);
        Assert.IsFalse(editor.CanDuplicateTheme);
        editor.CreateTheme();
        editor.DuplicateTheme();
        Assert.IsFalse(editor.TryImportTheme(original));
        Assert.AreSame(original, editor.Draft);
        editor.ThemeName = "Renamed";
        Assert.IsTrue(editor.TrySave());
        Assert.IsTrue(editor.TryDeleteSelected());
        Assert.IsFalse(editor.IsCatalogFull);
        Assert.IsTrue(editor.CanAddTheme);
        Assert.IsTrue(editor.CanDuplicateTheme);
    }

    [TestMethod]
    public void Duplicate_LongNameKeepsUnicodeIntactAndReservesSpaceForUniqueSuffix()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var stem = new string('A', ThemeDefinitionValidator.MaximumNameLength - " copy".Length - 1);
        editor.ThemeName = stem + "\U0001F332ZZZZ";
        Assert.IsTrue(editor.TrySave());
        editor.DuplicateTheme();
        Assert.AreEqual(stem + " copy", editor.ThemeName);
        Assert.IsTrue(editor.TrySave());
        editor.SelectTheme(0);
        editor.DuplicateTheme();
        Assert.AreEqual(stem[..^1] + " copy 2", editor.ThemeName);
        Assert.IsTrue(editor.TrySave());
    }

    [TestMethod]
    [DataRow(ThemeSemanticRole.Info)]
    [DataRow(ThemeSemanticRole.Warning)]
    [DataRow(ThemeSemanticRole.Error)]
    [DataRow(ThemeSemanticRole.Success)]
    [DataRow(ThemeSemanticRole.Neutral)]
    public void SemanticColors_AreSharedAcrossSurfacesButSeparateByVariant(ThemeSemanticRole role)
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var saved = editor.Draft;
        var light = new ThemeSemanticColorDefinition { Foreground = "#FF224466" };
        var dark = new ThemeSemanticColorDefinition { Background = "#80223344" };
        var notified = false;
        editor.PropertyChanged += (_, args) => notified |= args.PropertyName == nameof(ThemeBuilderViewModel.SemanticColors);

        editor.SetSemanticColor(role, light);
        Assert.IsTrue(notified);
        Assert.IsTrue(editor.IsDirty);
        editor.SetSurface(1);
        Assert.AreEqual(light, editor.SemanticColors?.Get(role));
        notified = false;
        editor.SetVariant(1);
        Assert.IsTrue(notified);
        Assert.IsNull(editor.SemanticColors);

        editor.SetSemanticColor(role, dark);
        editor.SetSurface(2);
        Assert.AreEqual(dark, editor.SemanticColors?.Get(role));
        Assert.AreEqual(light, editor.Draft.Light.SemanticColors?.Get(role));
        editor.SetSemanticColor(role, new());
        Assert.IsNull(editor.Draft.Dark.SemanticColors);
        editor.SetVariant(0);
        Assert.AreEqual(light, editor.SemanticColors?.Get(role));
        editor.SetSemanticColor(role, null);
        Assert.AreEqual(saved, editor.Draft);
        Assert.IsFalse(editor.IsDirty);
    }

    [TestMethod]
    public void SemanticColors_ClearingAnInvalidRolePreservesOtherOverrides()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var neutral = new ThemeSemanticColorDefinition { Foreground = "#FF646464", Background = "#00000000" };
        editor.SetSemanticColor(ThemeSemanticRole.Neutral, neutral);
        editor.SetSemanticColor(ThemeSemanticRole.Warning, new() { Foreground = "yellow" });
        Assert.IsFalse(editor.IsDraftValid);
        Assert.IsFalse(editor.CanSave);
        editor.SetSemanticColor(ThemeSemanticRole.Warning, null);
        Assert.AreEqual(new ThemeSemanticColorsDefinition { Neutral = neutral }, editor.SemanticColors);
        Assert.IsTrue(editor.IsDraftValid);
        Assert.IsTrue(editor.CanSave);
    }

    [TestMethod]
    public void LinkedProperties_EditBothVariantsWithoutCopyingColorsOrOtherSurfaces()
    {
        var editor = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        var original = editor.Draft;
        Assert.IsTrue(editor.IsLinked("Palette.Font.Size"));
        editor.FontSize = 17;
        editor.SetElementFont(ThemeFontElement.ItemTitle, new() { Weight = 600 });
        editor.SetVariant(1);
        Assert.AreEqual(17, editor.FontSize);
        Assert.AreEqual(600, editor.GetElementFont(ThemeFontElement.ItemTitle)?.Weight);

        editor.SetSurface(1);
        Assert.IsTrue(editor.IsLinked("Dock.IslandSpacing"));
        editor.DockIslandSpacing = 11;
        editor.SetDockRegion(2);
        editor.DockContourIndex = (int)ThemeDockContourPreset.Tab;
        editor.BorderColor = "#FFFF00FF";
        editor.BorderThicknessIndex = 3;

        var light = editor.Draft.Light.DockAppearance;
        Assert.AreEqual(11, light.IslandSpacing);
        Assert.AreEqual(ThemeDockContourPreset.Tab, light.CenterIsland.IslandGeometry?.Contour);
        Assert.AreEqual(3, light.CenterIsland.BorderThickness);
        Assert.AreEqual(original.Light.DockAppearance.CenterIsland.BorderColor, light.CenterIsland.BorderColor);
        Assert.AreEqual("#FFFF00FF", editor.Draft.Dark.DockAppearance.CenterIsland.BorderColor);
        Assert.AreEqual(original.Light.DockAppearance.StartIsland, light.StartIsland);
        Assert.AreEqual(original.Light.DockAppearance.EndIsland, light.EndIsland);
        Assert.AreEqual(original.Light.DockFont, editor.Draft.Light.DockFont);
        Assert.AreEqual(original.Dark.FlyoutFont, editor.Draft.Dark.FlyoutFont);
    }

    [TestMethod]
    [DataRow(false, 5)]
    [DataRow(true, 13)]
    public void LinkFrom_CopiesOnlyTheSelectedValueAndResumesSharing(bool dark, int expected)
    {
        const string key = "Dock.IslandSpacing";
        var editor = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        editor.SetSurface(1);
        editor.Unlink(key);
        editor.Unlink("Dock.EdgeStripThickness");
        editor.DockIslandSpacing = 5;
        editor.DockEdgeStripThickness = 2;
        editor.SetVariant(1);
        editor.DockIslandSpacing = 13;
        editor.DockEdgeStripThickness = 4;
        Assert.AreEqual(5, editor.Draft.Light.DockAppearance.IslandSpacing);
        Assert.IsFalse(editor.IsLinked(key));

        editor.LinkFrom(key, dark);
        Assert.IsTrue(editor.IsLinked(key));
        Assert.AreEqual(expected, editor.DockIslandSpacing);
        Assert.AreEqual(expected, editor.Draft.Light.DockAppearance.IslandSpacing);
        Assert.AreEqual(expected, editor.Draft.Dark.DockAppearance.IslandSpacing);
        Assert.IsFalse(editor.IsLinked("Dock.EdgeStripThickness"));
        Assert.AreEqual(2, editor.Draft.Light.DockAppearance.EdgeStripThickness);
        Assert.AreEqual(4, editor.Draft.Dark.DockAppearance.EdgeStripThickness);

        editor.DockIslandSpacing = 9;
        editor.SetVariant(0);
        Assert.AreEqual(9, editor.DockIslandSpacing);
    }

    [TestMethod]
    public async Task Unlink_EqualValuesRemainIndependentAfterSaveAndPackageImport()
    {
        const string key = "Palette.CommandBarMode";
        var catalog = CreateCatalogWithTwoThemes();
        var settings = new TestSettingsService();
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        var saved = editor.Draft;
        editor.Unlink(key);
        Assert.IsTrue(editor.IsDirty);
        Assert.AreEqual(saved.Light, editor.Draft.Light);
        Assert.AreEqual(saved.Dark, editor.Draft.Dark);
        editor.CancelChanges();
        Assert.IsFalse(editor.IsDirty);
        Assert.IsTrue(editor.IsLinked(key));

        editor.Unlink(key);
        Assert.IsTrue(editor.TrySave(), editor.ValidationMessage);
        var reopened = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        Assert.IsFalse(reopened.IsLinked(key));
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}{ThemePackage.FileExtension}");
        try
        {
            await reopened.ExportPackageAsync(path, new ThemeMetadata());
            var imported = await reopened.ReadPackageAsync(path);
            Assert.IsTrue(reopened.TryImportTheme(imported));
            Assert.IsFalse(reopened.IsLinked(key));
            reopened.CommandBarModeIndex = (int)ThemeCommandBarMode.Floating;
            Assert.AreEqual(ThemeCommandBarMode.Standard, reopened.Draft.Dark.CommandBarMode);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void LegacyTheme_UnequalPropertiesRemainIndependentEvenWhenTheirValuesConverge()
    {
        const string key = "Dock.IslandSpacing";
        var catalog = CreateCatalogWithTwoThemes();
        var theme = catalog.Catalog.Themes[0];
        var legacy = theme with
        {
            Dark = theme.Dark with { DockAppearance = theme.Dark.DockAppearance with { IslandSpacing = 13 } },
        };
        var settings = new TestSettingsService();
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        Assert.IsTrue(editor.TryImportTheme(legacy));
        editor.SetSurface(1);
        Assert.IsFalse(editor.IsLinked(key));
        Assert.IsTrue(editor.IsLinked("Dock.EdgeStripThickness"));
        editor.DockIslandSpacing = 13;
        Assert.IsFalse(editor.IsLinked(key));
        Assert.IsTrue(editor.TrySave(), editor.ValidationMessage);

        var reopened = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        reopened.SetSurface(1);
        Assert.IsFalse(reopened.IsLinked(key));
        reopened.DockIslandSpacing = 7;
        Assert.AreEqual(13, reopened.Draft.Dark.DockAppearance.IslandSpacing);
    }

    [TestMethod]
    public void FontOverrides_AreIndependentByVariantAndSurfaceAndSharedAcrossDockRegions()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var settings = new TestSettingsService();
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        editor.Unlink("Palette.Font.Family");
        editor.Unlink("Palette.Font.Size");
        editor.Unlink("Palette.Font.Weight");
        editor.FontFamilyName = "Segoe UI";
        editor.FontSize = 18;
        editor.FontWeight = 600;
        Assert.IsTrue(editor.HasCustomFont);

        editor.SetSurface(1);
        Assert.IsFalse(editor.HasCustomFont);
        editor.SetDockRegion(1);
        editor.FontSize = 14;
        editor.SetDockRegion(4);
        Assert.AreEqual(14, editor.FontSize);
        Assert.IsNull(editor.FontFamilyName);
        Assert.IsNull(editor.FontWeight);

        editor.SetSurface(2);
        editor.Unlink("Flyout.Font.Weight");
        editor.Unlink("Flyout.Font.Family");
        editor.FontWeight = 300;
        editor.SetVariant(1);
        Assert.IsFalse(editor.HasCustomFont);
        editor.FontFamilyName = "Tahoma";
        Assert.IsTrue(editor.TrySave(), editor.ValidationMessage);

        var reopened = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        Assert.AreEqual("Segoe UI", reopened.FontFamilyName);
        Assert.AreEqual(18, reopened.FontSize);
        Assert.AreEqual(600, reopened.FontWeight);
        Assert.AreEqual(new ThemeFontDefinition { Size = 14 }, reopened.Draft.Light.DockFont);
        Assert.AreEqual(new ThemeFontDefinition { Weight = 300 }, reopened.Draft.Light.FlyoutFont);
        reopened.SetVariant(1);
        Assert.IsFalse(reopened.HasCustomFont);
        reopened.SetSurface(2);
        Assert.AreEqual("Tahoma", reopened.FontFamilyName);
        Assert.IsFalse(reopened.IsDirty);
    }

    [TestMethod]
    public void FontOverrides_LastClearAndResetRestoreInheritedValuesWithoutDirtyingTheTheme()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var saved = editor.Draft;
        editor.FontFamilyName = "Tahoma";
        editor.FontSize = 15;
        editor.FontFamilyName = null;
        Assert.IsTrue(editor.HasCustomFont);
        Assert.AreEqual(new ThemeFontDefinition { Size = 15 }, editor.Draft.Light.PaletteFont);
        editor.FontSize = null;
        Assert.IsFalse(editor.HasCustomFont);
        Assert.IsNull(editor.Draft.Light.PaletteFont);
        Assert.IsFalse(editor.IsDirty);

        editor.SetSurface(1);
        editor.FontSize = 15;
        Assert.IsFalse(editor.IsDraftValid);
        Assert.IsFalse(editor.CanSave);
        editor.ResetFont();
        Assert.IsTrue(editor.IsDraftValid);
        Assert.IsFalse(editor.HasCustomFont);
        Assert.AreEqual(saved, editor.Draft);
        Assert.IsFalse(editor.IsDirty);
    }

    [TestMethod]
    [DataRow(ThemeFontElement.SearchBox)]
    [DataRow(ThemeFontElement.ItemTitle)]
    [DataRow(ThemeFontElement.ItemSubtitle)]
    [DataRow(ThemeFontElement.Details)]
    [DataRow(ThemeFontElement.CommandBar)]
    public void ElementFont_InheritsUnspecifiedFieldsAndSurvivesBaseEdits(ThemeFontElement element)
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var saved = editor.Draft;
        editor.FontFamilyName = "Tahoma";
        editor.FontSize = 14;
        editor.FontWeight = 400;
        Assert.IsNull(editor.GetElementFont(element));
        editor.SetElementFont(element, new() { Weight = 700 });
        editor.FontFamilyName = "Consolas";
        editor.FontSize = 16;
        Assert.AreEqual(new ThemeElementFontDefinition { Weight = 700 }, editor.GetElementFont(element));
        Assert.AreEqual(400, editor.FontWeight);

        editor.FontFamilyName = null;
        editor.FontSize = null;
        editor.FontWeight = null;
        Assert.IsTrue(editor.HasCustomFont);
        Assert.AreEqual(700, editor.Draft.Light.PaletteFont?.GetElementFont(element)?.Weight);
        editor.SetElementFont(element, new());
        Assert.IsNull(editor.GetElementFont(element));
        Assert.IsNull(editor.Draft.Light.PaletteFont);
        Assert.IsFalse(editor.HasCustomFont);
        Assert.AreEqual(saved, editor.Draft);
        Assert.IsFalse(editor.IsDirty);
    }

    [TestMethod]
    public void ElementFonts_ScopeResetsToOneVariantAndShareTheDockAcrossRegions()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        editor.SetSurface(1);
        editor.SetDockRegion(1);
        editor.SetElementFont(ThemeFontElement.SearchBox, new() { Size = 12 });
        Assert.IsFalse(editor.IsDirty);
        editor.SetElementFont(ThemeFontElement.ItemTitle, new() { Size = 13 });
        editor.SetElementFont(ThemeFontElement.ItemSubtitle, new() { Size = 10 });
        editor.SetDockRegion(3);
        Assert.AreEqual(13, editor.GetElementFont(ThemeFontElement.ItemTitle)?.Size);
        editor.SetElementFont(ThemeFontElement.ItemTitle, null);
        Assert.IsNull(editor.GetElementFont(ThemeFontElement.ItemTitle));
        Assert.AreEqual(10, editor.GetElementFont(ThemeFontElement.ItemSubtitle)?.Size);

        editor.SetSurface(2);
        Assert.IsFalse(editor.HasCustomFont);
        editor.Unlink("Flyout.Font.ItemSubtitle");
        editor.SetElementFont(ThemeFontElement.ItemSubtitle, new() { Size = 18 });
        editor.SetVariant(1);
        Assert.IsFalse(editor.HasCustomFont);
        editor.FontFamilyName = "Tahoma";
        editor.SetElementFont(ThemeFontElement.CommandBar, new() { Weight = 600 });
        editor.SetElementFont(ThemeFontElement.Details, new() { Size = 16 });
        editor.ResetFont();
        Assert.IsNull(editor.Draft.Dark.FlyoutFont);
        Assert.AreEqual(18, editor.Draft.Light.FlyoutFont?.ItemSubtitle?.Size);
        Assert.AreEqual(10, editor.Draft.Light.DockFont?.ItemSubtitle?.Size);
        Assert.IsTrue(editor.CanSave);
    }

    [TestMethod]
    public void CreateEditSaveAndCancel_KeepDraftIsolated()
    {
        var catalog = new TestThemeCatalogService();
        var settings = new TestSettingsService();
        var viewModel = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());

        Assert.IsFalse(viewModel.IsDirty);
        Assert.IsTrue(viewModel.IsCatalogEmpty);
        Assert.IsFalse(viewModel.CanModifySavedSelection);
        viewModel.CreateTheme();
        viewModel.ThemeName = "Ocean";
        Assert.IsTrue(viewModel.IsDirty);
        Assert.IsTrue(viewModel.CanSave);
        Assert.AreEqual(0, catalog.Catalog.Themes.Count);

        Assert.IsTrue(viewModel.TrySave());
        Assert.AreEqual(1, catalog.Catalog.Themes.Count);
        Assert.AreEqual("Ocean", catalog.Catalog.Themes[0].Name);
        Assert.AreEqual(catalog.Catalog.Themes[0].Id, settings.Settings.ActiveCustomThemeId);
        Assert.IsFalse(viewModel.IsDirty);
        Assert.IsFalse(viewModel.IsCatalogEmpty);
        Assert.IsTrue(viewModel.CanModifySavedSelection);

        viewModel.SurfaceBackground.BackgroundColor = "#FF123456";
        Assert.IsTrue(viewModel.IsDirty);
        Assert.IsFalse(viewModel.CanModifySavedSelection);
        Assert.AreNotEqual("#FF123456", catalog.Catalog.Themes[0].Light.MainShell.BackgroundColor);
        viewModel.CancelChanges();
        Assert.IsFalse(viewModel.IsDirty);
        Assert.AreNotEqual("#FF123456", viewModel.SurfaceBackground.BackgroundColor);
    }

    [TestMethod]
    public void SuccessfulSave_ClearsCatalogLoadError()
    {
        var catalog = new TestThemeCatalogService("The catalog is invalid.");
        var viewModel = new ThemeBuilderViewModel(catalog, new TestSettingsService(), new ThemeDefinitionValidator());

        Assert.IsTrue(viewModel.HasCatalogError);
        viewModel.CreateTheme();
        Assert.IsTrue(viewModel.TrySave());
        Assert.IsFalse(viewModel.HasCatalogError);
        Assert.IsTrue(string.IsNullOrEmpty(viewModel.CatalogError));
    }

    [TestMethod]
    public void MissingActiveTheme_IsNotRemovedWhenBuilderLoads()
    {
        var catalog = new TestThemeCatalogService();
        var settings = new TestSettingsService(new SettingsModel { ActiveCustomThemeId = Guid.NewGuid().ToString("D") });
        var viewModel = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());

        Assert.IsTrue(viewModel.HasActiveCustomTheme);
        Assert.IsNull(viewModel.ActiveThemeName);
        Assert.IsFalse(viewModel.CanApply);
        Assert.IsFalse(viewModel.TrySave());
        viewModel.ApplySelectedTheme();
        Assert.AreEqual(0, catalog.Catalog.Themes.Count);
        Assert.IsNotNull(settings.Settings.ActiveCustomThemeId);
    }

    [TestMethod]
    public void OpenAndApplySavedTheme_SelectsActiveThemeAndSwitchesWithoutSaving()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var savedCatalog = catalog.Catalog;
        var settings = new TestSettingsService(new SettingsModel { ActiveCustomThemeId = savedCatalog.Themes[1].Id });
        var viewModel = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());

        Assert.AreEqual(1, viewModel.SelectedThemeIndex);
        Assert.AreEqual("Ocean", viewModel.ThemeName);
        Assert.IsTrue(viewModel.IsActive);
        Assert.IsFalse(viewModel.CanApply);

        viewModel.SelectTheme(0);
        Assert.IsTrue(viewModel.CanApply);
        Assert.IsFalse(viewModel.TrySave());
        Assert.AreEqual("Ocean", viewModel.ActiveThemeName);

        viewModel.ApplySelectedTheme();
        Assert.AreSame(savedCatalog, catalog.Catalog);
        Assert.AreEqual(savedCatalog.Themes[0].Id, settings.Settings.ActiveCustomThemeId);
        Assert.AreEqual("Forest", viewModel.ActiveThemeName);
        Assert.IsTrue(viewModel.IsActive);
        Assert.IsFalse(viewModel.CanApply);

        viewModel.UseBuiltInAppearance();
        Assert.IsFalse(viewModel.HasActiveCustomTheme);
        Assert.IsNull(viewModel.ActiveThemeName);
        Assert.IsTrue(viewModel.CanApply);
    }

    [TestMethod]
    public void EditingSavedTheme_KeepsAppliedNameAndBlocksApplyingDraft()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var settings = new TestSettingsService(new SettingsModel { ActiveCustomThemeId = catalog.Catalog.Themes[0].Id });
        var viewModel = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());

        viewModel.ThemeName = "Autumn";
        Assert.AreEqual("Forest", viewModel.ActiveThemeName);
        Assert.IsTrue(viewModel.TrySave());
        Assert.AreEqual("Autumn", viewModel.ActiveThemeName);

        viewModel.SelectTheme(1);
        viewModel.ThemeName = "Sea";
        Assert.IsFalse(viewModel.CanApply);
        viewModel.ApplySelectedTheme();
        Assert.AreEqual("Autumn", viewModel.ActiveThemeName);

        viewModel.ApplyAfterSave = false;
        Assert.IsTrue(viewModel.TrySave());
        Assert.AreEqual("Autumn", viewModel.ActiveThemeName);
        Assert.IsTrue(viewModel.CanApply);
        Assert.IsTrue(viewModel.TryDeleteSelected());
        Assert.AreEqual("Autumn", viewModel.ActiveThemeName);
        Assert.IsTrue(viewModel.TryDeleteSelected());
        Assert.IsFalse(viewModel.HasActiveCustomTheme);
        Assert.IsFalse(viewModel.CanApply);
    }

    [TestMethod]
    public void DiscardNewOrDuplicate_RestoresPreviousSelection()
    {
        var viewModel = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.SelectTheme(1);

        viewModel.CreateTheme();
        Assert.AreEqual(-1, viewModel.SelectedThemeIndex);
        Assert.IsTrue(viewModel.CanSave);
        viewModel.CancelChanges();
        Assert.AreEqual(1, viewModel.SelectedThemeIndex);
        Assert.AreEqual("Ocean", viewModel.ThemeName);

        viewModel.DuplicateTheme();
        Assert.IsFalse(viewModel.HasStatusMessage);
        Assert.IsFalse(viewModel.CanApply);
        viewModel.CancelChanges();
        Assert.AreEqual(1, viewModel.SelectedThemeIndex);
        Assert.AreEqual("Ocean", viewModel.ThemeName);
        Assert.IsFalse(viewModel.IsDirty);
    }

    [TestMethod]
    public void CatalogWriteErrors_ClearOnEditDiscardOrSuccessfulRetry()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var editor = new ThemeBuilderViewModel(catalog, new TestSettingsService(), new ThemeDefinitionValidator());
        catalog.WriteError = "Could not write themes.";
        editor.ThemeName = "Evergreen";
        Assert.IsFalse(editor.TrySave());
        Assert.IsTrue(editor.IsStatusError);
        Assert.AreEqual(catalog.WriteError, editor.StatusMessage);
        Assert.IsTrue(editor.IsDirty);

        editor.ThemeName = "Maple";
        Assert.IsFalse(editor.IsStatusError);
        Assert.IsFalse(editor.TrySave());
        Assert.IsTrue(editor.IsStatusError);
        editor.CancelChanges();
        Assert.IsFalse(editor.IsStatusError);

        editor.ThemeName = "Willow";
        Assert.IsFalse(editor.TrySave());
        catalog.WriteError = null;
        Assert.IsTrue(editor.TrySave());
        Assert.IsFalse(editor.IsStatusError);
        Assert.IsTrue(editor.HasStatusMessage);

        catalog.WriteError = "Could not delete the theme.";
        Assert.IsFalse(editor.TryDeleteSelected());
        Assert.IsTrue(editor.IsStatusError);
        Assert.AreEqual(catalog.WriteError, editor.StatusMessage);
        Assert.AreEqual(2, editor.Themes.Count);

        catalog.WriteError = null;
        Assert.IsTrue(editor.TryDeleteSelected());
        Assert.IsFalse(editor.IsStatusError);
        Assert.AreEqual(1, editor.Themes.Count);
    }

    [TestMethod]
    public void DiscardInvalidFirstDraft_ClearsValidationAndAllowsSavingNewTheme()
    {
        var viewModel = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.ThemeName = string.Empty;
        Assert.IsTrue(viewModel.HasValidationMessage);
        Assert.IsFalse(viewModel.TrySave());

        viewModel.CancelChanges();
        Assert.IsFalse(viewModel.HasValidationMessage);
        Assert.IsFalse(viewModel.CanSave);
        viewModel.CreateTheme();
        Assert.IsTrue(viewModel.CanSave);
        Assert.IsTrue(viewModel.TrySave());
        Assert.IsTrue(viewModel.HasStatusMessage);

        viewModel.ThemeName = "Daylight";
        Assert.IsFalse(viewModel.HasStatusMessage);
    }

    [TestMethod]
    public void CommandBarMode_IsIndependentPerVariantAndSurvivesSaving()
    {
        var catalog = new TestThemeCatalogService();
        var settings = new TestSettingsService();
        var viewModel = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());

        Assert.AreEqual((int)ThemeCommandBarMode.Standard, viewModel.CommandBarModeIndex);
        viewModel.CommandBarModeIndex = -1;
        Assert.IsFalse(viewModel.IsDirty);
        viewModel.Unlink("Palette.CommandBarMode");
        viewModel.SetVariant(1);
        viewModel.CommandBarModeIndex = (int)ThemeCommandBarMode.Floating;
        Assert.AreEqual(ThemeCommandBarMode.Standard, viewModel.Draft.Light.CommandBarMode);
        Assert.AreEqual(ThemeCommandBarMode.Floating, viewModel.Draft.Dark.CommandBarMode);
        Assert.IsTrue(viewModel.IsDirty);
        Assert.IsTrue(viewModel.TrySave());

        var reopened = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        Assert.AreEqual((int)ThemeCommandBarMode.Standard, reopened.CommandBarModeIndex);
        reopened.SetVariant(1);
        Assert.AreEqual((int)ThemeCommandBarMode.Floating, reopened.CommandBarModeIndex);
        reopened.CommandBarModeIndex = (int)ThemeCommandBarMode.Standard;
        reopened.CancelChanges();
        Assert.AreEqual((int)ThemeCommandBarMode.Floating, reopened.CommandBarModeIndex);
    }

    [TestMethod]
    public void PalettePanels_SaveIndependentlyAndKeepTheShellAndOtherVariant()
    {
        var catalog = new TestThemeCatalogService();
        var settings = new TestSettingsService();
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        var original = editor.Draft;
        editor.SetVariant(1);
        Assert.IsFalse(editor.IsDirty);
        Assert.AreEqual((int)ThemeMaterialPreset.Inherit, editor.SearchBarBackground.MaterialIndex);
        editor.SearchBarBackground.MaterialIndex = (int)ThemeMaterialPreset.Solid;
        editor.SearchBarBackground.BackgroundColor = "#FF343654";
        editor.ResultsBackground.MaterialIndex = (int)ThemeMaterialPreset.Acrylic;
        editor.ResultsBackground.MaterialOpacity = 58;
        editor.CommandBarBackground.MaterialIndex = (int)ThemeMaterialPreset.Transparent;
        editor.Unlink("Palette.CommandBarMode");
        editor.CommandBarModeIndex = (int)ThemeCommandBarMode.Floating;
        editor.DetailsBackground.MaterialIndex = (int)ThemeMaterialPreset.Solid;
        editor.DetailsBackground.BackgroundColorValue = Color.FromArgb(128, 0, 120, 212);
        editor.SetSurface(1);
        Assert.AreEqual(original.Dark.Dock.BackgroundColor, editor.SurfaceBackground.BackgroundColor);
        editor.SetSurface(0);
        Assert.AreEqual("#800078D4", editor.DetailsBackground.BackgroundColor);

        Assert.IsTrue(editor.TrySave());
        var saved = catalog.Catalog.Themes.Single();
        Assert.AreEqual(original.Light, saved.Light);
        Assert.AreEqual(original.Dark.MainShell, saved.Dark.MainShell);
        Assert.AreEqual(original.Dark.Dock, saved.Dark.Dock);
        Assert.AreEqual("#FF343654", saved.Dark.SearchBarBackground?.BackgroundColor);
        Assert.AreEqual(ThemeMaterialPreset.Acrylic, saved.Dark.ResultsBackground?.Material);
        Assert.AreEqual(58, saved.Dark.ResultsBackground?.MaterialOpacity);
        Assert.AreEqual(ThemeMaterialPreset.Transparent, saved.Dark.CommandBarBackground?.Material);
        Assert.AreEqual("#800078D4", saved.Dark.DetailsBackground?.BackgroundColor);

        var reopened = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        reopened.SetVariant(1);
        reopened.CommandBarModeIndex = (int)ThemeCommandBarMode.Standard;
        Assert.AreEqual((int)ThemeMaterialPreset.Transparent, reopened.CommandBarBackground.MaterialIndex);
        reopened.CommandBarBackground.MaterialIndex = (int)ThemeMaterialPreset.Inherit;
        Assert.IsNull(reopened.Draft.Dark.CommandBarBackground);
        Assert.AreEqual(saved.Dark.ResultsBackground, reopened.Draft.Dark.ResultsBackground);
        reopened.CancelChanges();
        Assert.AreEqual(saved, reopened.Draft);
    }

    [TestMethod]
    public void Foreground_AddedRowsStayLocalAndShareTheMorePropertiesMenuWithSpacing()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var results = editor.ResultsBackground;
        Assert.AreEqual(0, results.ForegroundModeIndex);
        Assert.IsFalse(results.IsForegroundVisible);
        results.AddForegroundCommand.Execute(null);
        Assert.IsTrue(results.IsForegroundVisible);
        Assert.IsTrue(results.HasMoreProperties);
        var layout = results.Layout!;
        layout.Margin.ShowCommand.Execute(null);
        var notified = false;
        results.PropertyChanged += (_, args) => notified |= args.PropertyName == nameof(ThemeBackgroundViewModel.HasMoreProperties);
        layout.Padding.ShowCommand.Execute(null);
        Assert.IsTrue(notified);
        Assert.IsFalse(results.HasMoreProperties);
        results.ResetForegroundCommand.Execute(null);
        Assert.IsFalse(results.IsForegroundVisible);
        Assert.IsTrue(results.HasMoreProperties);

        var popup = editor.FilterPopupBackground;
        popup.AddForegroundCommand.Execute(null);
        Assert.IsFalse(popup.HasMoreProperties);
        editor.SetVariant(1);
        Assert.IsFalse(popup.IsForegroundVisible);
        Assert.IsTrue(popup.HasMoreProperties);
        var surface = editor.SurfaceBackground;
        surface.AddForegroundCommand.Execute(null);
        Assert.IsFalse(surface.HasMoreProperties);
        editor.SetSurface(1);
        Assert.IsFalse(surface.IsForegroundVisible);
        surface.AddForegroundCommand.Execute(null);
        editor.SetDockRegion(1);
        Assert.IsFalse(surface.IsForegroundVisible);
        Assert.IsFalse(editor.IsDirty);
    }

    [TestMethod]
    public void Foreground_ResetsIndependentlyAndIgnoresInactiveEditors()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var original = editor.Draft;
        var filter = editor.FilterButtonBackground;
        filter.ForegroundModeIndex = 1;
        filter.ForegroundColor = "#123";
        Assert.IsFalse(editor.CanSave);
        filter.ForegroundModeIndex = 2;
        filter.ForegroundResourceIndex = 2;
        filter.ForegroundColor = "#123";
        Assert.IsTrue(editor.CanSave);
        Assert.AreEqual(ThemeMaterialPreset.Inherit, editor.Draft.Light.FilterButtonBackground?.Material);
        Assert.AreEqual("AccentTextFillColorPrimaryBrush", editor.Draft.Light.FilterButtonBackground?.ForegroundResource);

        filter.MaterialIndex = (int)ThemeMaterialPreset.Solid;
        filter.BackgroundColor = "#FF224466";
        filter.ResetForegroundCommand.Execute(null);
        filter.ForegroundResourceIndex = 1;
        Assert.IsFalse(filter.IsForegroundVisible);
        Assert.IsNull(editor.Draft.Light.FilterButtonBackground?.ForegroundResource);
        Assert.AreEqual("#FF224466", editor.Draft.Light.FilterButtonBackground?.BackgroundColor);
        filter.ForegroundModeIndex = 1;
        filter.ForegroundColorValue = Color.FromArgb(128, 0, 120, 212);
        filter.MaterialIndex = (int)ThemeMaterialPreset.Inherit;
        Assert.AreEqual("#800078D4", editor.Draft.Light.FilterButtonBackground?.ForegroundColor);
        filter.ForegroundModeIndex = 0;
        Assert.AreEqual(original, editor.Draft);
        Assert.IsFalse(editor.IsDirty);
    }

    [TestMethod]
    public void Foreground_SavedOverridesReopenForTheCorrectSurfaceAndVariant()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var settings = new TestSettingsService();
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        editor.SurfaceBackground.ForegroundModeIndex = 1;
        editor.SurfaceBackground.ForegroundColor = "#FF224466";
        editor.CommandBarBackground.ForegroundModeIndex = 2;
        editor.CommandBarBackground.ForegroundResourceIndex = 3;
        editor.SetVariant(1);
        editor.SetSurface(1);
        editor.SurfaceBackground.ForegroundModeIndex = 1;
        editor.SurfaceBackground.ForegroundColor = "#FFCAFEFE";
        Assert.IsTrue(editor.TrySave());

        var reopened = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        Assert.IsTrue(reopened.SurfaceBackground.IsForegroundVisible);
        Assert.AreEqual("#FF224466", reopened.SurfaceBackground.ForegroundColor);
        Assert.IsTrue(reopened.CommandBarBackground.IsForegroundVisible);
        Assert.AreEqual(3, reopened.CommandBarBackground.ForegroundResourceIndex);
        reopened.SetVariant(1);
        Assert.IsFalse(reopened.CommandBarBackground.IsForegroundVisible);
        Assert.IsFalse(reopened.SurfaceBackground.IsForegroundVisible);
        reopened.SetSurface(1);
        Assert.IsTrue(reopened.SurfaceBackground.IsForegroundVisible);
        Assert.AreEqual("#FFCAFEFE", reopened.SurfaceBackground.ForegroundColor);
        reopened.SetDockRegion(2);
        Assert.IsFalse(reopened.SurfaceBackground.IsForegroundVisible);
    }

    [TestMethod]
    public void FilterButtonAndPopup_SaveAndResetIndependentlyPerVariant()
    {
        var catalog = new TestThemeCatalogService();
        var settings = new TestSettingsService();
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        var original = editor.Draft;
        var button = editor.FilterButtonBackground;
        var popup = editor.FilterPopupBackground;
        Assert.IsFalse(button.Layout!.HasSpacing);
        Assert.IsFalse(popup.Layout!.HasEdges);
        button.MaterialIndex = (int)ThemeMaterialPreset.Solid;
        button.BackgroundColor = "#FFC0FFEE";
        editor.Unlink("Palette.FilterButton.Border");
        editor.Unlink("Palette.FilterPopup.Border");
        button.Layout.BorderModeIndex = 1;
        popup.MaterialIndex = (int)ThemeMaterialPreset.Acrylic;
        popup.MaterialOpacity = 72;
        popup.Layout.BorderModeIndex = 2;
        popup.Layout.BorderThickness = 2;

        editor.SetVariant(1);
        Assert.AreEqual((int)ThemeMaterialPreset.Inherit, button.MaterialIndex);
        Assert.AreEqual(0, popup.Layout.BorderModeIndex);
        Assert.IsTrue(editor.TrySave());
        var saved = catalog.Catalog.Themes.Single();
        Assert.AreEqual(original.Dark, saved.Dark);
        Assert.AreEqual(original.Light.SearchBarBackground, saved.Light.SearchBarBackground);
        Assert.AreEqual("#FFC0FFEE", saved.Light.FilterButtonBackground?.BackgroundColor);
        Assert.AreEqual(0, saved.Light.FilterButtonLayout?.Border?.Thickness);
        Assert.AreEqual(72, saved.Light.FilterPopupBackground?.MaterialOpacity);
        Assert.AreEqual(2, saved.Light.FilterPopupLayout?.Border?.Thickness);

        var reopened = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        reopened.FilterButtonBackground.MaterialIndex = (int)ThemeMaterialPreset.Inherit;
        reopened.FilterButtonBackground.Layout!.BorderModeIndex = 0;
        Assert.AreEqual(saved.Light with { FilterButtonBackground = null, FilterButtonLayout = null }, reopened.Draft.Light);
        reopened.CancelChanges();
        Assert.AreEqual(saved, reopened.Draft);
    }

    [TestMethod]
    public void PanelBrushes_FollowTheSelectedVariantAfterSaving()
    {
        var catalog = new TestThemeCatalogService();
        var settings = new TestSettingsService();
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        var results = editor.ResultsBackground;
        results.MaterialIndex = (int)ThemeMaterialPreset.Resource;
        Assert.AreEqual("LayerOnAcrylicPrimaryBackgroundBrush", editor.Draft.Light.ResultsBackground?.BrushResource);
        results.BrushResourceIndex = 1;
        editor.SetVariant(1);
        Assert.IsNull(editor.Draft.Dark.ResultsBackground);
        results.MaterialIndex = (int)ThemeMaterialPreset.LinearGradient;
        Assert.IsTrue(editor.CanSave);
        results.BackgroundColor = "#FF152735";
        results.GradientEndColor = "#80417C99";
        results.GradientAngle = 135;

        Assert.IsTrue(editor.TrySave());
        var saved = catalog.Catalog.Themes.Single();
        Assert.AreEqual("LayerOnAcrylicSecondaryBackgroundBrush", saved.Light.ResultsBackground?.BrushResource);
        Assert.IsNull(saved.Dark.ResultsBackground?.BrushResource);

        var reopened = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        Assert.AreEqual((int)ThemeMaterialPreset.Resource, reopened.ResultsBackground.MaterialIndex);
        Assert.AreEqual(1, reopened.ResultsBackground.BrushResourceIndex);
        reopened.SetVariant(1);
        Assert.AreEqual((int)ThemeMaterialPreset.LinearGradient, reopened.ResultsBackground.MaterialIndex);
        Assert.AreEqual("#FF152735", reopened.ResultsBackground.BackgroundColor);
        Assert.AreEqual("#80417C99", reopened.ResultsBackground.GradientEndColor);
        Assert.AreEqual(135, reopened.ResultsBackground.GradientAngle);
    }

    [TestMethod]
    public void SwitchingPanelBrushes_ClearsInactiveSettingsAndRestoresInheritance()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var original = editor.Draft;
        var details = editor.DetailsBackground;
        details.MaterialIndex = (int)ThemeMaterialPreset.LinearGradient;
        details.GradientAngle = 75;
        details.GradientEndColor = "#123";
        Assert.IsFalse(editor.CanSave);

        details.MaterialIndex = (int)ThemeMaterialPreset.Resource;
        Assert.IsTrue(editor.CanSave);
        var resource = editor.Draft.Light.DetailsBackground;
        Assert.IsNotNull(resource);
        Assert.IsNull(resource.GradientEndColor);
        Assert.AreEqual(0, resource.GradientAngle);
        details.MaterialIndex = (int)ThemeMaterialPreset.Solid;
        Assert.AreEqual(ThemeMaterialPreset.Solid, editor.Draft.Light.DetailsBackground?.Material);
        Assert.IsNull(editor.Draft.Light.DetailsBackground?.BrushResource);

        details.MaterialIndex = (int)ThemeMaterialPreset.Inherit;
        Assert.AreEqual(original, editor.Draft);
        Assert.IsFalse(editor.IsDirty);
    }

    [TestMethod]
    public void NamedBrushesDoNotLeaveInvalidHexValuesInHiddenFields()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var search = editor.SearchBarBackground;
        search.MaterialIndex = (int)ThemeMaterialPreset.Solid;
        search.BackgroundColor = "#123";
        search.Layout!.BorderModeIndex = 2;
        search.Layout.BorderColor = "#456";
        editor.BorderColor = "#789";
        Assert.IsFalse(editor.CanSave);
        search.MaterialIndex = (int)ThemeMaterialPreset.Resource;
        search.Layout.BorderResourceIndex = 1;
        editor.BorderResourceIndex = 2;
        Assert.IsTrue(editor.CanSave);
    }

    [TestMethod]
    public void BorderBrushSelectionRetainsTheCustomColorAndFollowsTheVariant()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        editor.BorderColor = "#FFC1C2C3";
        editor.BorderResourceIndex = 2;
        var search = editor.SearchBarBackground.Layout!;
        search.BorderModeIndex = 2;
        search.BorderResourceIndex = 1;
        Assert.AreEqual("DividerStrokeColorDefaultBrush", editor.Draft.Light.SearchBarLayout?.Border?.BorderResource);
        Assert.AreEqual("CardStrokeColorDefaultBrush", editor.Draft.Light.MainShell.BorderResource);
        editor.SetVariant(1);
        Assert.AreEqual(0, editor.BorderResourceIndex);
        Assert.AreEqual(0, search.BorderResourceIndex);
        editor.SetVariant(0);
        Assert.AreEqual(1, search.BorderResourceIndex);
        editor.BorderResourceIndex = 0;
        Assert.IsNull(editor.Draft.Light.MainShell.BorderResource);
        Assert.AreEqual("#FFC1C2C3", editor.BorderColor);
    }

    [TestMethod]
    public async Task ThemePackage_PreservesIslandGradientAndFlyoutResource()
    {
        var editor = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        editor.SetSurface(1);
        editor.SetDockRegion(2);
        editor.SurfaceBackground.MaterialIndex = (int)ThemeMaterialPreset.LinearGradient;
        editor.SurfaceBackground.GradientEndColor = "#4080A0C0";
        editor.SurfaceBackground.GradientAngle = 270;
        editor.SurfaceBackground.ForegroundModeIndex = 2;
        editor.SurfaceBackground.ForegroundResourceIndex = 1;
        editor.SetSurface(2);
        editor.SurfaceBackground.MaterialIndex = (int)ThemeMaterialPreset.Resource;
        editor.SurfaceBackground.BrushResourceIndex = 1;
        editor.SurfaceBackground.ForegroundModeIndex = 1;
        editor.SurfaceBackground.ForegroundColor = "#DF123456";

        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}{ThemePackage.FileExtension}");
        try
        {
            await editor.ExportPackageAsync(path, new ThemeMetadata());
            var imported = await editor.ReadPackageAsync(path);
            var island = imported.Light.DockAppearance.CenterIsland;
            Assert.AreEqual(ThemeMaterialPreset.LinearGradient, island.Material);
            Assert.AreEqual("#4080A0C0", island.GradientEndColor);
            Assert.AreEqual(270, island.GradientAngle);
            Assert.AreEqual("TextFillColorSecondaryBrush", island.ForegroundResource);
            Assert.AreEqual(ThemeMaterialPreset.Resource, imported.Light.DockFlyout.Material);
            Assert.AreEqual("LayerOnAcrylicSecondaryBackgroundBrush", imported.Light.DockFlyout.BrushResource);
            Assert.AreEqual("#DF123456", imported.Light.DockFlyout.ForegroundColor);
            var darkFlyout = JsonNode.Parse(await File.ReadAllTextAsync(path))!["Theme"]!["Dark"]!["DockFlyout"]!.AsObject();
            Assert.IsFalse(darkFlyout.ContainsKey(nameof(ThemeBackgroundDefinition.ForegroundColor)));
            Assert.IsFalse(darkFlyout.ContainsKey(nameof(ThemeBackgroundDefinition.ForegroundResource)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void OpenBackgroundEditors_FollowTheVariantAndResetWithoutRetargetingEachOther()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var original = editor.Draft;
        var results = editor.ResultsBackground;
        var details = editor.DetailsBackground;

        editor.SurfaceBackground.BackgroundColor = "#FF224466";
        Assert.AreEqual("#FF224466", results.BackgroundColor);
        Assert.IsNull(editor.Draft.Light.ResultsBackground);

        results.MaterialIndex = (int)ThemeMaterialPreset.Solid;
        details.MaterialIndex = (int)ThemeMaterialPreset.Acrylic;
        results.BackgroundColor = "#FF445566";
        details.MaterialOpacity = 37;
        editor.SetVariant(1);
        Assert.AreEqual((int)ThemeMaterialPreset.Inherit, results.MaterialIndex);
        Assert.AreEqual(original.Dark.MainShell.BackgroundColor, details.BackgroundColor);
        editor.SetVariant(0);
        Assert.AreEqual("#FF445566", results.BackgroundColor);
        Assert.AreEqual(37d, details.MaterialOpacity);
        Assert.AreEqual("#FF224466", details.BackgroundColor);

        editor.CancelChanges();
        Assert.AreEqual(original, editor.Draft);
        Assert.AreEqual((int)ThemeMaterialPreset.Inherit, details.MaterialIndex);
        Assert.AreEqual(original.Light.MainShell.BackgroundColor, results.BackgroundColor);
    }

    [TestMethod]
    public void LinkedPanelLayout_CopiesOnlyStructureAndKeepsPerVariantBrushes()
    {
        var editor = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        var details = editor.DetailsBackground.Layout!;
        details.BorderModeIndex = 2;
        details.BorderColor = "#FFC0FFEE";
        editor.Unlink("Palette.Details.Padding");
        details.Padding.Top = 8;
        details.Margin.Right = 12;
        editor.ResultsBackground.Layout!.Padding.Top = 5;

        editor.SetVariant(1);
        Assert.IsTrue(details.IsCustomBorder);
        Assert.AreEqual(16, details.Padding.Top);
        Assert.AreEqual(12, details.Margin.Right);
        Assert.AreEqual(5, editor.ResultsBackground.Layout!.Padding.Top);
        details.BorderResourceIndex = 1;
        details.UseCustomEdges = true;
        details.Edges.Left = 3;
        editor.LinkFrom("Palette.Details.Padding", dark: false);
        Assert.AreEqual(8, details.Padding.Top);

        editor.SetVariant(0);
        Assert.AreEqual(3, details.Edges.Left);
        Assert.AreEqual(0, details.BorderResourceIndex);
        Assert.AreEqual("#FFC0FFEE", details.BorderColor);
        Assert.AreEqual("DividerStrokeColorDefaultBrush", editor.Draft.Dark.DetailsLayout?.Border?.BorderResource);
        Assert.IsNull(editor.Draft.Light.SearchBarLayout);
        Assert.IsNull(editor.Draft.Dark.SearchBarLayout);
    }

    [TestMethod]
    public void PanelSpacing_AddingRowsDoesNotDirtyTheThemeAndOverridesReopenAutomatically()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var settings = new TestSettingsService();
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        var layout = editor.DetailsBackground.Layout!;
        Assert.IsFalse(layout.Margin.IsVisible);
        Assert.IsFalse(layout.Padding.IsVisible);
        layout.Margin.ShowCommand.Execute(null);
        layout.Padding.ShowCommand.Execute(null);
        Assert.IsTrue(layout.Margin.IsVisible);
        Assert.AreEqual(4, layout.Margin.Right);
        Assert.AreEqual(16, layout.Padding.Left);
        Assert.IsFalse(editor.IsDirty);

        editor.Unlink("Palette.Details.Margin");
        editor.Unlink("Palette.Details.Padding");
        layout.Margin.Right = 12;
        layout.Padding.Top = 8;
        Assert.IsTrue(editor.TrySave());
        var reopened = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        var restored = reopened.DetailsBackground.Layout!;
        Assert.IsTrue(restored.Margin.IsVisible);
        Assert.IsTrue(restored.Padding.IsVisible);
        Assert.AreEqual(12, restored.Margin.Right);
        Assert.AreEqual(8, restored.Padding.Top);
        reopened.SetVariant(1);
        Assert.IsFalse(restored.Margin.IsVisible);
        Assert.IsFalse(restored.Padding.IsVisible);
        reopened.SetVariant(0);
        restored.Margin.ResetCommand.Execute(null);
        Assert.IsFalse(restored.Margin.IsVisible);
        Assert.AreEqual(4, restored.Margin.Right);
        Assert.IsNull(reopened.Draft.Light.DetailsLayout?.Margin);
        Assert.IsTrue(restored.Padding.IsVisible);
        restored.Padding.ResetCommand.Execute(null);
        Assert.IsNull(reopened.Draft.Light.DetailsLayout);
        reopened.CancelChanges();
        Assert.IsTrue(restored.Margin.IsVisible);
        Assert.AreEqual(12, restored.Margin.Right);
    }

    [TestMethod]
    public void CommandPadding_FollowsTheBarStyleUntilCustomized()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var padding = editor.CommandBarBackground.Layout!.Padding;
        Assert.AreEqual(4, padding.Bottom);
        editor.CommandBarModeIndex = (int)ThemeCommandBarMode.Floating;
        Assert.AreEqual(8, padding.Bottom);
        Assert.IsFalse(padding.IsVisible);
        padding.Bottom = 11;
        editor.CommandBarModeIndex = (int)ThemeCommandBarMode.Standard;
        Assert.AreEqual(11, padding.Bottom);
        Assert.IsTrue(padding.IsVisible);
        padding.ResetCommand.Execute(null);
        Assert.AreEqual(4, padding.Bottom);
        Assert.IsFalse(editor.IsDirty);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public void PanelBorderMode_CollapsingEditorsCannotRestoreTheCustomBorder(int mode)
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var search = editor.SearchBarBackground.Layout!;
        search.BorderModeIndex = 2;
        search.BorderThickness = 3;
        search.BorderColor = "#FF008080";
        search.BorderModeIndex = mode;
        search.BorderThickness = 1;
        search.BorderColor = "#FF3A3A3A";

        Assert.AreEqual(mode, search.BorderModeIndex);
        Assert.IsFalse(search.IsCustomBorder);
        Assert.AreEqual(mode == 1, editor.IsDirty);
        Assert.AreEqual(mode == 1 ? 0 : (int?)null, editor.Draft.Light.SearchBarLayout?.Border?.Thickness);
    }

    [TestMethod]
    public void PanelBorders_ChangeIndependentlyOfEachOtherAndTheShell()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        editor.Unlink("Palette.SearchBar.Border");
        editor.Unlink("Palette.CommandBar.Border");
        editor.Unlink("Palette.Details.Border");
        var original = editor.Draft;
        var search = editor.SearchBarBackground.Layout!;
        var bar = editor.CommandBarBackground.Layout!;
        var details = editor.DetailsBackground.Layout!;
        search.BorderModeIndex = 2;
        search.BorderThickness = 2;
        search.BorderColor = "#FFC0FFEE";
        bar.BorderModeIndex = 1;
        details.BorderModeIndex = 2;
        details.BorderColor = "#CC102030";
        details.UseCustomEdges = true;
        details.Edges.Left = 3;
        details.Edges.Top = 0;
        Assert.AreEqual(original.Dark, editor.Draft.Dark);
        Assert.AreEqual(original.Light.MainShell, editor.Draft.Light.MainShell);
        Assert.AreEqual("#FFC0FFEE", editor.Draft.Light.SearchBarLayout?.Border?.Color);
        Assert.AreEqual(2, editor.Draft.Light.SearchBarLayout?.Border?.Thickness);
        Assert.AreEqual(0, editor.Draft.Light.CommandBarLayout?.Border?.Thickness);
        Assert.AreEqual("#CC102030", editor.Draft.Light.DetailsLayout?.Border?.Color);
        Assert.AreEqual(ThemeEdgeDefinition.Uniform(1) with { Left = 3, Top = 0 }, editor.Draft.Light.DetailsLayout?.Border?.Edges);
        Assert.IsNull(editor.Draft.Light.DetailsBackground);
        Assert.IsTrue(editor.CanSave);
        details.BorderColor = "#123";
        Assert.IsFalse(editor.CanSave);
        details.BorderModeIndex = 0;
        Assert.IsTrue(editor.CanSave);
        search.BorderModeIndex = 0;
        bar.BorderModeIndex = 0;
        Assert.AreEqual(original, editor.Draft);
    }

    [TestMethod]
    public void PalettePanelReset_DiscardsInvalidColorAndReturnsToOriginalDraft()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var original = editor.Draft;
        editor.DetailsBackground.MaterialIndex = (int)ThemeMaterialPreset.Solid;
        editor.DetailsBackground.BackgroundColor = "#123";
        Assert.IsFalse(editor.CanSave);
        editor.DetailsBackground.MaterialIndex = (int)ThemeMaterialPreset.Inherit;
        Assert.IsTrue(editor.IsDraftValid);
        Assert.IsFalse(editor.IsDirty);
        Assert.AreEqual(original, editor.Draft);
    }

    [TestMethod]
    public void SwitchingSurfaces_PreservesSelectedDockRegionForEdits()
    {
        var viewModel = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.SetSurface(1);
        viewModel.SetDockRegion(2);
        var canvas = viewModel.Draft.Light.Dock;
        viewModel.SetSurface(0);
        Assert.IsFalse(viewModel.IsDockRegionSurface);
        viewModel.SetSurface(1);
        Assert.AreEqual(2, viewModel.DockRegionIndex);
        Assert.IsTrue(viewModel.IsDockRegionSurface);

        viewModel.SurfaceBackground.BackgroundColor = "#FF008080";
        Assert.AreEqual("#FF008080", viewModel.Draft.Light.DockAppearance.CenterIsland.BackgroundColor);
        Assert.AreEqual(canvas, viewModel.Draft.Light.Dock);
    }

    [TestMethod]
    public void DockRegionAndItemEdits_StayInDraftUntilSave()
    {
        var catalog = new TestThemeCatalogService();
        var viewModel = new ThemeBuilderViewModel(catalog, new TestSettingsService(), new ThemeDefinitionValidator());

        viewModel.CreateTheme();
        viewModel.SetSurface(1);
        viewModel.UseDockLayout = true;
        viewModel.DockContourIndex = (int)ThemeDockContourPreset.EdgeIslandSCurve;
        viewModel.DockEdgeCornersIndex = (int)ThemeDockCornerPreset.Square;
        viewModel.DockOpenCornersIndex = (int)ThemeDockCornerPreset.Rounded;
        viewModel.SetDockRegion(1);
        viewModel.SurfaceBackground.BackgroundColorValue = Color.FromArgb(255, 0, 120, 212);
        viewModel.ShapeIndex = (int)ThemeShapePreset.Pill;

        viewModel.SetDockRegion(4);
        viewModel.DockItemPointerOverValue = Color.FromArgb(48, 255, 255, 255);
        viewModel.DockItemHorizontalPadding = 10;

        Assert.AreEqual(0, catalog.Catalog.Themes.Count);
        Assert.IsTrue(viewModel.TrySave());
        var saved = catalog.Catalog.Themes.Single().Light.DockAppearance;
        Assert.AreEqual("#FF0078D4", saved.StartIsland.BackgroundColor);
        Assert.AreEqual(ThemeShapePreset.Pill, saved.StartIsland.Shape);
        Assert.AreEqual(ThemeDockContourPreset.EdgeIslandSCurve, saved.Contour);
        Assert.AreEqual(ThemeDockCornerPreset.Square, saved.EdgeCorners);
        Assert.AreEqual(ThemeDockCornerPreset.Rounded, saved.OpenCorners);
        Assert.AreEqual("#30FFFFFF", saved.Items.PointerOverColor);
        Assert.AreEqual(10, saved.Items.HorizontalPadding);
    }

    [TestMethod]
    public void SavingDarkDockEdits_ActivatesThemeWithoutChangingLightVariant()
    {
        var catalog = new TestThemeCatalogService();
        var settings = new TestSettingsService();
        var viewModel = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());

        viewModel.CreateTheme();
        var lightColor = viewModel.Draft.Light.DockAppearance.StartIsland.BackgroundColor;
        viewModel.SetVariant(1);
        viewModel.SetSurface(1);
        viewModel.SetDockRegion(1);
        viewModel.SurfaceBackground.BackgroundColor = "#FF0078D4";

        Assert.IsTrue(viewModel.TrySave());

        var saved = catalog.Catalog.Themes.Single();
        Assert.AreEqual("#FF0078D4", saved.Dark.DockAppearance.StartIsland.BackgroundColor);
        Assert.AreEqual(lightColor, saved.Light.DockAppearance.StartIsland.BackgroundColor);
        Assert.AreEqual(saved.Id, settings.Settings.ActiveCustomThemeId);
    }

    [TestMethod]
    public void DockDisplayEdgeBorder_TracksVariantAndResetsToAutomatic()
    {
        var viewModel = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.SetSurface(1);
        Assert.AreEqual(0, viewModel.DockDisplayEdgeBorderIndex);
        viewModel.Unlink("Dock.ShowDisplayEdgeBorder");
        viewModel.DockDisplayEdgeBorderIndex = 1;
        Assert.IsTrue(viewModel.IsDirty);

        var notified = false;
        viewModel.PropertyChanged += (_, args) => notified |= args.PropertyName == nameof(ThemeBuilderViewModel.DockDisplayEdgeBorderIndex);
        viewModel.SetVariant(1);
        Assert.IsTrue(notified);
        Assert.AreEqual(0, viewModel.DockDisplayEdgeBorderIndex);
        viewModel.DockDisplayEdgeBorderIndex = 2;
        viewModel.DockDisplayEdgeBorderIndex = -1;
        Assert.AreEqual(2, viewModel.DockDisplayEdgeBorderIndex);
        viewModel.DockDisplayEdgeBorderIndex = 0;
        Assert.IsNull(viewModel.Draft.Dark.DockAppearance.ShowDisplayEdgeBorder);
        viewModel.SetVariant(0);
        Assert.AreEqual(1, viewModel.DockDisplayEdgeBorderIndex);
    }

    [TestMethod]
    [DataRow(1, true)]
    [DataRow(2, false)]
    public async Task DockDisplayEdgeBorder_PackagePreservesExplicitChoiceAndOmitsAutomatic(int index, bool show)
    {
        var viewModel = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.SetSurface(1);
        viewModel.Unlink("Dock.ShowDisplayEdgeBorder");
        viewModel.DockDisplayEdgeBorderIndex = index;
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}{ThemePackage.FileExtension}");
        try
        {
            await viewModel.ExportPackageAsync(path, new ThemeMetadata());
            var theme = await viewModel.ReadPackageAsync(path);
            Assert.AreEqual<bool?>(show, theme.Light.DockAppearance.ShowDisplayEdgeBorder);
            Assert.IsNull(theme.Dark.DockAppearance.ShowDisplayEdgeBorder);
            var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
            var darkDock = json["Theme"]!["Dark"]!["DockAppearance"]!.AsObject();
            Assert.IsFalse(darkDock.ContainsKey(nameof(ThemeDockAppearanceDefinition.ShowDisplayEdgeBorder)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void DockGeometry_OverridesAreIndependentAndResetToCurrentCanvas()
    {
        var catalog = new TestThemeCatalogService();
        var viewModel = new ThemeBuilderViewModel(catalog, new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.CreateTheme();
        viewModel.SetSurface(1);
        Assert.IsTrue(viewModel.ShowDockIslandDefaults);
        Assert.IsFalse(viewModel.ShowSurfaceShape);
        Assert.IsFalse(viewModel.CanEditDockSlantAngle);
        Assert.AreEqual(16, viewModel.DockSlantAngle);
        viewModel.Unlink("Dock.Slant");
        viewModel.Unlink("Dock.Start.Geometry");
        viewModel.DockContourIndex = (int)ThemeDockContourPreset.Tab;
        viewModel.DockSlantIndex = (int)ThemeDockSlantPreset.Trapezoid;
        viewModel.DockSlantAngle = 12;
        viewModel.DockEdgeStripThickness = 3;

        viewModel.SetDockRegion(1);
        Assert.IsTrue(viewModel.IsDockGeometryInherited);
        Assert.IsFalse(viewModel.CanEditDockGeometry);
        Assert.AreEqual(12, viewModel.DockSlantAngle);
        viewModel.DockContourIndex = (int)ThemeDockContourPreset.ScreenEdge;
        Assert.IsTrue(viewModel.ShowDockCornerSettings);
        Assert.IsTrue(viewModel.CanEditDockSlantAngle);
        viewModel.DockEdgeCornersIndex = (int)ThemeDockCornerPreset.Rounded;
        viewModel.DockOpenCornersIndex = (int)ThemeDockCornerPreset.Square;
        viewModel.DockSlantIndex = (int)ThemeDockSlantPreset.Parallelogram;
        viewModel.DockSlantAngle = 30;

        viewModel.SetDockRegion(2);
        viewModel.DockContourIndex = (int)ThemeDockContourPreset.Ticket;
        viewModel.DockSlantIndex = (int)ThemeDockSlantPreset.None;
        Assert.IsFalse(viewModel.CanEditDockSlantAngle);
        viewModel.SetDockRegion(3);
        viewModel.DockContourIndex = (int)ThemeDockContourPreset.Chamfered;
        viewModel.SetDockRegion(0);
        viewModel.DockSlantAngle = 21;
        viewModel.SetDockRegion(3);
        Assert.AreEqual(12, viewModel.DockSlantAngle);
        viewModel.DockContourIndex = (int)ThemeDockContourPreset.Inherit;
        Assert.AreEqual(21, viewModel.DockSlantAngle);

        Assert.IsTrue(viewModel.TrySave());
        var theme = catalog.Catalog.Themes.Single();
        var dock = theme.Light.DockAppearance;
        Assert.AreEqual(3, dock.EdgeStripThickness);
        Assert.AreEqual(ThemeDockCornerPreset.Square, dock.EdgeCorners);
        Assert.AreEqual(ThemeDockCornerPreset.Rounded, dock.OpenCorners);
        Assert.AreEqual(ThemeDockContourPreset.Tab, dock.Contour);
        Assert.AreEqual(ThemeDockSlantPreset.Trapezoid, dock.Slant);
        Assert.AreEqual(ThemeDockCornerPreset.Rounded, dock.GetIslandGeometry(dock.StartIsland).EdgeCorners);
        Assert.AreEqual(ThemeDockCornerPreset.Square, dock.GetIslandGeometry(dock.StartIsland).OpenCorners);
        Assert.AreEqual(ThemeDockSlantPreset.Parallelogram, dock.GetIslandGeometry(dock.StartIsland).Slant);
        Assert.AreEqual(30, dock.GetIslandGeometry(dock.StartIsland).SlantAngle);
        Assert.AreEqual(ThemeDockContourPreset.Ticket, dock.GetIslandGeometry(dock.CenterIsland).Contour);
        Assert.AreEqual(ThemeDockSlantPreset.None, dock.GetIslandGeometry(dock.CenterIsland).Slant);
        Assert.IsNull(dock.EndIsland.IslandGeometry);
        Assert.AreEqual(ThemeDockContourPreset.Tab, dock.GetIslandGeometry(dock.EndIsland).Contour);
        Assert.IsNull(theme.Dark.DockAppearance.StartIsland.IslandGeometry);
        Assert.AreEqual(ThemeDockSlantPreset.None, theme.Dark.DockAppearance.Slant);
    }

    [TestMethod]
    public void DockLayout_PillsCanBeOverriddenAndContinuousBarHidesIslandSettings()
    {
        var viewModel = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.SetSurface(1);
        viewModel.DockLayoutIndex = (int)ThemeDockLayoutPreset.Pills;
        Assert.IsFalse(viewModel.CanEditDockContour);
        Assert.AreEqual((int)ThemeDockContourPreset.Capsule, viewModel.DockContourIndex);
        viewModel.SetDockRegion(2);
        Assert.IsTrue(viewModel.CanEditDockContour);
        Assert.IsFalse(viewModel.ShowSurfaceShape);
        viewModel.DockContourIndex = (int)ThemeDockContourPreset.Leaf;
        var appearance = viewModel.Draft.Light.DockAppearance;
        Assert.AreEqual(ThemeDockContourPreset.Leaf, appearance.GetIslandGeometry(appearance.CenterIsland).Contour);
        Assert.AreEqual(ThemeDockContourPreset.Capsule, appearance.GetIslandGeometry(appearance.EndIsland).Contour);

        viewModel.SetDockRegion(0);
        viewModel.DockLayoutIndex = (int)ThemeDockLayoutPreset.FullWidth;
        Assert.IsFalse(viewModel.ShowDockGeometry);
        Assert.IsTrue(viewModel.ShowSurfaceShape);
        viewModel.SetDockRegion(3);
        Assert.IsTrue(viewModel.ShowDockRegionHint);
        Assert.IsFalse(viewModel.IsSurfaceInspectorVisible);
        viewModel.DockLayoutIndex = (int)ThemeDockLayoutPreset.Islands;
        Assert.IsFalse(viewModel.ShowDockRegionHint);
        Assert.IsTrue(viewModel.IsSurfaceInspectorVisible);
        Assert.IsTrue(viewModel.ShowSurfaceShape);
        viewModel.SetDockRegion(4);
        Assert.IsFalse(viewModel.ShowDockGeometry);
        Assert.IsFalse(viewModel.ShowSurfaceShape);
        viewModel.SetSurface(2);
        Assert.IsTrue(viewModel.ShowSurfaceShape);
    }

    [TestMethod]
    public void DockCustomPath_OverridesAndRestoresInheritedOrExplicitGeometry()
    {
        const string canvasPath = "M 0 0 L 100 0 L 100 100 L 0 100 Z";
        const string islandPath = "M 0 0 L 100 0 L 90 100 L 10 100 Z";
        var viewModel = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.SetSurface(1);
        viewModel.DockCustomPath = canvasPath;
        Assert.IsFalse(viewModel.CanEditDockContour);
        Assert.IsFalse(viewModel.CanEditDockGeometry);

        viewModel.SetDockRegion(2);
        Assert.IsTrue(viewModel.IsDockGeometryInherited);
        Assert.IsTrue(viewModel.CanEditDockContour);
        Assert.IsFalse(viewModel.ShowSurfaceShape);
        Assert.AreEqual(string.Empty, viewModel.DockCustomPath);
        viewModel.DockCustomPath = islandPath;
        Assert.IsTrue(viewModel.HasDockCustomPath);
        Assert.IsFalse(viewModel.IsDockGeometryInherited);
        var dock = viewModel.Draft.Light.DockAppearance;
        Assert.AreEqual(islandPath, dock.GetIslandGeometry(dock.CenterIsland).CustomPath);
        Assert.AreEqual(canvasPath, dock.GetIslandGeometry(dock.EndIsland).CustomPath);

        viewModel.DockCustomPath = string.Empty;
        dock = viewModel.Draft.Light.DockAppearance;
        Assert.IsNull(dock.CenterIsland.IslandGeometry);
        Assert.AreEqual(canvasPath, dock.GetIslandGeometry(dock.CenterIsland).CustomPath);
        viewModel.DockContourIndex = (int)ThemeDockContourPreset.ScreenEdge;
        viewModel.DockSlantIndex = (int)ThemeDockSlantPreset.Trapezoid;
        viewModel.DockCustomPath = islandPath;
        Assert.IsFalse(viewModel.CanEditDockSlantAngle);
        Assert.IsFalse(viewModel.ShowDockCornerSettings);
        viewModel.DockCustomPath = string.Empty;
        Assert.IsTrue(viewModel.CanEditDockSlantAngle);
        Assert.IsTrue(viewModel.ShowDockCornerSettings);
        dock = viewModel.Draft.Light.DockAppearance;
        Assert.IsNull(dock.GetIslandGeometry(dock.CenterIsland).CustomPath);
        Assert.IsTrue(viewModel.CanSave);
    }

    [TestMethod]
    public void DockCustomPath_TypingPreservesSpacesAndUnrelatedEditsLeaveTheTextAlone()
    {
        var viewModel = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.SetSurface(1);
        var pathNotifications = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ThemeBuilderViewModel.DockCustomPath))
            {
                pathNotifications++;
            }
        };
        viewModel.DockCustomPath = "M 0 0 ";
        viewModel.DockCustomPath = "M 0 0 ";
        viewModel.DockIslandSpacing = 4;
        Assert.AreEqual("M 0 0 ", viewModel.DockCustomPath);
        Assert.AreEqual(1, pathNotifications);

        viewModel.DockCustomPath = "  ";
        Assert.IsNull(viewModel.Draft.Light.DockAppearance.CustomPath);
        Assert.AreEqual(2, pathNotifications);
    }

    [TestMethod]
    public void DockCustomPath_InvalidDraftBlocksSaveUntilCorrected()
    {
        var catalog = new TestThemeCatalogService();
        var viewModel = new ThemeBuilderViewModel(catalog, new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.SetSurface(1);
        viewModel.SetVariant(1);
        viewModel.Unlink("Dock.AnimateChanges");
        viewModel.AnimateDockChanges = false;
        viewModel.SetDockRegion(1);
        viewModel.DockCustomPath = "invalid";
        Assert.IsFalse(viewModel.CanSave);
        Assert.IsFalse(viewModel.TrySave());
        Assert.IsTrue(viewModel.ValidationMessage.Contains("start island custom path", StringComparison.Ordinal));
        Assert.IsEmpty(catalog.Catalog.Themes);

        viewModel.DockCustomPath = "M 0 0 L 100 0 L 100 100 L 0 100 Z";
        Assert.IsTrue(viewModel.TrySave());
        var saved = catalog.Catalog.Themes.Single();
        Assert.IsFalse(saved.Dark.DockAppearance.AnimateChanges);
        Assert.IsTrue(saved.Light.DockAppearance.AnimateChanges);
        Assert.AreEqual(viewModel.DockCustomPath, saved.Dark.DockAppearance.StartIsland.IslandGeometry?.CustomPath);
    }

    [TestMethod]
    public void NewDockIslands_InheritCanvasMaterialUntilExplicitlyChanged()
    {
        var viewModel = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.SetSurface(1);
        viewModel.SetVariant(1);
        viewModel.SetDockRegion(2);
        viewModel.SurfaceBackground.MaterialIndex = (int)ThemeMaterialPreset.Solid;
        var appearance = viewModel.Draft.Dark.DockAppearance;
        Assert.AreEqual(ThemeMaterialPreset.Inherit, appearance.StartIsland.Material);
        Assert.AreEqual(ThemeMaterialPreset.Solid, appearance.CenterIsland.Material);
        Assert.AreEqual(ThemeMaterialPreset.Inherit, appearance.EndIsland.Material);
        Assert.AreEqual(ThemeMaterialPreset.Inherit, viewModel.Draft.Light.DockAppearance.CenterIsland.Material);
    }

    [TestMethod]
    public void Windows98Theme_CreatesAnIndependentDraftAndProtectsUnsavedEdits()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var original = catalog.Catalog.Themes[1];
        var settings = new TestSettingsService(new SettingsModel { ActiveCustomThemeId = original.Id });
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());

        Assert.IsTrue(editor.TryCreateWindows98Theme(), editor.StatusMessage);
        Assert.AreEqual(-1, editor.SelectedThemeIndex);
        Assert.IsTrue(editor.CanSave);
        Assert.IsTrue(editor.ClassicControls);
        Assert.AreEqual(original.Id, settings.Settings.ActiveCustomThemeId);
        Assert.AreEqual(2, catalog.Catalog.Themes.Count);
        editor.ThemeName = "Unsaved edits";
        var draft = editor.Draft;
        Assert.IsFalse(editor.TryCreateWindows98Theme());
        Assert.AreSame(draft, editor.Draft);

        editor.CancelChanges();
        Assert.AreEqual(original, editor.Draft);
        Assert.AreEqual(1, editor.SelectedThemeIndex);
        Assert.IsFalse(editor.ClassicControls);
        Assert.IsTrue(editor.TryCreateWindows98Theme());
        Assert.IsTrue(editor.TrySave());
        var savedId = editor.Draft.Id;
        Assert.AreEqual(savedId, settings.Settings.ActiveCustomThemeId);
        Assert.IsTrue(editor.TryCreateWindows98Theme());
        Assert.AreEqual("Windows 98 (2)", editor.ThemeName);
        Assert.AreNotEqual(savedId, editor.Draft.Id);
        Assert.AreEqual(savedId, settings.Settings.ActiveCustomThemeId);
    }

    [TestMethod]
    public void ClassicControls_ToggleUpdatesTheDraftAndNotifiesOnDiscard()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var editor = new ThemeBuilderViewModel(catalog, new TestSettingsService(), new ThemeDefinitionValidator());
        var notifications = 0;
        editor.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ThemeBuilderViewModel.ClassicControls))
            {
                notifications++;
            }
        };

        editor.ClassicControls = true;
        Assert.IsTrue(editor.Draft.ClassicControls);
        Assert.IsFalse(catalog.Catalog.Themes[0].ClassicControls);
        Assert.AreEqual(1, notifications);
        editor.CancelChanges();
        Assert.IsFalse(editor.ClassicControls);
        Assert.AreEqual(2, notifications);
    }

    [TestMethod]
    public void ImportTheme_CreatesDraftWithoutOverwritingActiveThemeOrDirtyChanges()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var original = catalog.Catalog.Themes[1];
        var settings = new TestSettingsService(new SettingsModel { ActiveCustomThemeId = original.Id });
        var viewModel = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        var imported = original with { Metadata = new ThemeMetadata { Author = "Sam" } };

        Assert.IsTrue(viewModel.TryImportTheme(imported));
        var draft = viewModel.Draft;
        Assert.AreEqual("Ocean (2)", draft.Name);
        Assert.AreNotEqual(original.Id, draft.Id);
        Assert.AreEqual(-1, viewModel.SelectedThemeIndex);
        Assert.IsTrue(viewModel.IsDirty);
        Assert.IsFalse(viewModel.TryImportTheme(catalog.Catalog.Themes[0]));
        Assert.AreSame(draft, viewModel.Draft);
        Assert.AreEqual(2, catalog.Catalog.Themes.Count);
        Assert.AreEqual(original.Id, settings.Settings.ActiveCustomThemeId);

        viewModel.CancelChanges();
        Assert.AreEqual(original, viewModel.Draft);
        Assert.IsTrue(viewModel.TryImportTheme(imported));
        viewModel.ApplyAfterSave = false;
        Assert.IsTrue(viewModel.TrySave());
        Assert.AreEqual(3, catalog.Catalog.Themes.Count);
        Assert.AreEqual(original, catalog.Catalog.Themes[1]);
        Assert.AreEqual("Sam", catalog.Catalog.Themes[2].Metadata?.Author);
        Assert.AreEqual(original.Id, settings.Settings.ActiveCustomThemeId);
    }

    [TestMethod]
    public void SwitchingThemes_UniformWidthWriteBackDoesNotCreateAnUnsavedDraft()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        Assert.IsTrue(editor.TryCreateWindows98Theme());
        Assert.IsTrue(editor.TrySave());
        var index = editor.SelectedThemeIndex;
        editor.SelectTheme(0);
        editor.SelectTheme(index);

        editor.BorderLeftThickness = editor.BorderThicknessIndex;
        editor.BorderRightThickness = editor.BorderThicknessIndex;
        editor.BorderTopThickness = editor.BorderThicknessIndex;
        editor.BorderBottomThickness = editor.BorderThicknessIndex;

        Assert.AreEqual("Windows 98", editor.ThemeName);
        Assert.IsFalse(editor.UseCustomEdges);
        Assert.IsFalse(editor.IsDirty);
        Assert.IsFalse(editor.CanSave);
    }

    [TestMethod]
    public void LegacyUniformSurface_CanOptIntoPerEdgeBorders()
    {
        var viewModel = new ThemeBuilderViewModel(new TestThemeCatalogService(), new TestSettingsService(), new ThemeDefinitionValidator());
        viewModel.CreateTheme();
        viewModel.BorderThicknessIndex = 2;
        viewModel.UseCustomEdges = true;
        viewModel.BorderBottomThickness = 4;
        viewModel.UseCustomEdges = true;

        Assert.IsNotNull(viewModel.Draft.Light.MainShell.Edges);
        Assert.AreEqual(2, viewModel.Draft.Light.MainShell.Edges.Left);
        Assert.AreEqual(4, viewModel.Draft.Light.MainShell.Edges.Bottom);

        viewModel.UseCustomEdges = false;
        Assert.IsNull(viewModel.Draft.Light.MainShell.Edges);
    }

    [TestMethod]
    public void AutomaticPreview_FollowsWindowsWithoutMovingUnsavedEdits()
    {
        var editor = new ThemeBuilderViewModel(CreateCatalogWithTwoThemes(), new TestSettingsService(), new ThemeDefinitionValidator());
        var original = editor.Draft;
        editor.UpdateSystemMode(true);
        Assert.AreEqual(1, editor.VariantIndex);
        Assert.AreSame(original, editor.Draft);
        Assert.IsFalse(editor.IsDirty);

        editor.Unlink("Palette.CommandBarMode");
        editor.CommandBarModeIndex = (int)ThemeCommandBarMode.Floating;
        var draft = editor.Draft;
        editor.UpdateSystemMode(false);
        Assert.AreEqual(1, editor.VariantIndex);
        Assert.AreEqual((int)UserTheme.Dark, editor.PreviewModeIndex);
        Assert.AreSame(draft, editor.Draft);
        editor.SetPreviewMode((int)UserTheme.Default);
        Assert.AreEqual(0, editor.VariantIndex);
        Assert.IsTrue(editor.TrySave());
        Assert.AreEqual(original.Light, editor.Draft.Light);
        Assert.AreEqual(draft.Dark, editor.Draft.Dark);
    }

    [TestMethod]
    public void LibrarySelections_RefreshMixedAssignmentsWithoutReplacingTheDraft()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var forest = catalog.Catalog.Themes[0].Id;
        var ocean = catalog.Catalog.Themes[1].Id;
        var shared = new ThemeSelection(forest, ocean, null);
        var settings = new TestSettingsService(new SettingsModel().WithThemeSelection(false, shared));
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        Assert.AreEqual(shared, editor.LightSelection);
        Assert.AreEqual(shared, editor.DarkSelection);
        editor.ThemeName = "Unsaved";
        var draft = editor.Draft;

        ThemeSelection? light = null;
        ThemeSelection? dark = null;
        editor.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(editor.LightSelection))
            {
                light = editor.LightSelection;
            }
            else if (args.PropertyName == nameof(editor.DarkSelection))
            {
                dark = editor.DarkSelection;
            }
        };

        var night = new ThemeSelection(null, forest, ocean);
        settings.UpdateSettings(model => model.WithSeparateThemes(true, false).WithThemeSelection(true, night));
        editor.RefreshActiveTheme();
        Assert.AreEqual(shared, light);
        Assert.AreEqual(night, dark);

        settings.UpdateSettings(model => model.WithSeparateThemes(false, true));
        editor.RefreshActiveTheme();
        Assert.AreEqual(night, light);
        Assert.AreEqual(night, dark);
        Assert.AreSame(draft, editor.Draft);
    }

    [TestMethod]
    public void SeparateThemes_ApplyAndResetOnlyChangeThePreviewedMode()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var light = catalog.Catalog.Themes[0];
        var dark = catalog.Catalog.Themes[1];
        var settings = new TestSettingsService(new SettingsModel
        {
            UseSeparateThemes = true,
            ActiveCustomThemeId = light.Id,
            DarkCustomThemeId = dark.Id,
        });
        var service = Mock.Of<IThemeService>(service => service.IsSystemDark);
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator(), service);
        Assert.AreEqual(dark.Id, editor.Draft.Id);
        Assert.AreEqual(light.Name, editor.LightThemeName);
        Assert.AreEqual(dark.Name, editor.DarkThemeName);

        editor.SetVariant(0);
        Assert.IsTrue(editor.CanApply);
        editor.ThemeName = "Deep ocean";
        Assert.IsFalse(editor.ShowApplyAfterSave);
        Assert.IsTrue(editor.TrySave());
        Assert.AreEqual(light.Id, settings.Settings.ActiveCustomThemeId);
        Assert.AreEqual("Deep ocean", editor.DarkThemeName);

        editor.ApplySelectedTheme();
        Assert.AreEqual(dark.Id, settings.Settings.ActiveCustomThemeId);
        editor.UseBuiltInAppearance();
        Assert.IsNull(settings.Settings.ActiveCustomThemeId);
        Assert.AreEqual(dark.Id, settings.Settings.DarkCustomThemeId);
        editor.SetVariant(1);
        Assert.IsTrue(editor.IsActive);
        editor.UseBuiltInAppearance();
        Assert.IsNull(settings.Settings.DarkCustomThemeId);
        Assert.IsTrue(settings.Settings.UseSeparateThemes);
    }

    [TestMethod]
    public void DeleteTheme_ClearsAssignmentsEvenWhenPreviewingAnotherMode()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var light = catalog.Catalog.Themes[0];
        var dark = catalog.Catalog.Themes[1];
        var settings = new TestSettingsService(new SettingsModel
        {
            UseSeparateThemes = true,
            ActiveCustomThemeId = light.Id,
            DarkCustomThemeId = dark.Id,
        });
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        editor.SelectTheme(1);
        Assert.IsFalse(editor.IsActive);
        Assert.IsTrue(editor.TryDeleteSelected());
        Assert.AreEqual(light.Id, settings.Settings.ActiveCustomThemeId);
        Assert.IsNull(settings.Settings.DarkCustomThemeId);
    }

    [TestMethod]
    public void SavedThemePickerAppliesAndResetsWithoutReplacingAnOpenDraft()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var original = catalog.Catalog;
        var settings = new TestSettingsService();
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        editor.ThemeName = "Unfinished";
        using var picker = new SavedThemePickerViewModel(settings, catalog, Mock.Of<IThemeService>(), "Built-in");

        CollectionAssert.AreEqual(SavedThemeNames, picker.Names);
        Assert.AreEqual(0, picker.SelectedIndex);
        picker.SelectedIndex = 2;
        editor.RefreshActiveTheme();
        Assert.AreEqual("Ocean", editor.ActiveThemeName);
        Assert.AreEqual(original.Themes[1].Id, settings.Settings.ActiveCustomThemeId);

        picker.SelectedIndex = 0;
        Assert.IsNull(settings.Settings.ActiveCustomThemeId);
        Assert.AreSame(original, catalog.Catalog);
        Assert.IsTrue(editor.IsDirty);
        Assert.AreEqual("Unfinished", editor.ThemeName);
    }

    [TestMethod]
    public void SavedThemePickerTracksBuilderSavesRenamesAndDeletionById()
    {
        var catalog = new TestThemeCatalogService();
        var settings = new TestSettingsService();
        var themeService = new Mock<IThemeService>();
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        using var picker = new SavedThemePickerViewModel(settings, catalog, themeService.Object, "Built-in");
        Assert.IsFalse(picker.CanSelect);

        editor.CreateTheme();
        editor.ThemeName = "Ocean";
        Assert.IsTrue(editor.TrySave());
        themeService.Raise(service => service.ThemeChanged += null, new ThemeChangedEventArgs());
        Assert.IsTrue(picker.CanSelect);
        Assert.AreEqual(1, picker.SelectedIndex);
        Assert.AreEqual("Ocean", picker.Names[picker.SelectedIndex]);

        editor.ThemeName = "Lake";
        Assert.IsTrue(editor.TrySave());
        themeService.Raise(service => service.ThemeChanged += null, new ThemeChangedEventArgs());
        Assert.AreEqual("Lake", picker.Names[picker.SelectedIndex]);

        Assert.IsTrue(editor.TryDeleteSelected());
        themeService.Raise(service => service.ThemeChanged += null, new ThemeChangedEventArgs());
        Assert.IsFalse(picker.CanSelect);
        Assert.AreEqual(0, picker.SelectedIndex);
        CollectionAssert.AreEqual(BuiltInOnly, picker.Names);
    }

    [TestMethod]
    public void SavedThemePickerKeepsMissingThemeUntilExplicitReset()
    {
        var id = Guid.NewGuid().ToString("D");
        var settings = new TestSettingsService(new SettingsModel { ActiveCustomThemeId = id });
        var catalog = new TestThemeCatalogService("Invalid catalog");
        using var picker = new SavedThemePickerViewModel(settings, catalog, Mock.Of<IThemeService>(), "Built-in");

        Assert.AreEqual(-1, picker.SelectedIndex);
        Assert.IsTrue(picker.CanSelect);
        Assert.IsTrue(picker.HasWarning);
        picker.SelectedIndex = -1;
        picker.SelectedIndex = 1;
        Assert.AreEqual(id, settings.Settings.ActiveCustomThemeId);
        picker.SelectedIndex = 0;
        Assert.IsNull(settings.Settings.ActiveCustomThemeId);
    }

    [TestMethod]
    public void MixedSettingsRoundTripAndReturnToSingleIdWhenAllSurfacesMatch()
    {
        var selection = new ThemeSelection("a", "b", null);
        var settings = new SettingsModel { ActiveCustomThemeId = "a" }
            .WithSeparateThemes(true, false)
            .WithThemeSelection(true, selection);
        var json = JsonSerializer.Serialize(settings, JsonSerializationContext.Default.SettingsModel);
        var restored = JsonSerializer.Deserialize(json, JsonSerializationContext.Default.SettingsModel)!;
        Assert.AreEqual(ThemeSelection.All("a"), restored.GetThemeSelection(false));
        Assert.AreEqual(selection, restored.GetThemeSelection(true));
        Assert.IsNull(restored.DarkCustomThemeId);

        var shared = restored.WithSeparateThemes(false, true);
        Assert.AreEqual(selection, shared.GetThemeSelection(false));
        Assert.IsNull(shared.DarkCustomThemeSurfaces);
        var unified = shared.WithCustomTheme(true, "b");
        Assert.AreEqual("b", unified.ActiveCustomThemeId);
        Assert.IsNull(unified.CustomThemeSurfaces);
        Assert.IsFalse(JsonSerializer.Serialize(unified, JsonSerializationContext.Default.SettingsModel).Contains("CustomThemeSurfaces", StringComparison.Ordinal));
    }

    [TestMethod]
    public void GalleryListsTheActiveSourcesBeforeOtherRecentlyAddedThemes()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var forest = catalog.Catalog.Themes[0];
        var ocean = catalog.Catalog.Themes[1];
        var settings = new TestSettingsService();
        using var picker = new SavedThemePickerViewModel(settings, catalog, Mock.Of<IThemeService>(), "Built-in");
        Assert.AreEqual(ocean, picker.GetGalleryThemes().First());
        picker.Target = ThemeTarget.Flyout;
        picker.Apply(forest.Id);
        Assert.AreEqual(forest, picker.GetGalleryThemes().First());
        CollectionAssert.AreEquivalent(catalog.Catalog.Themes.ToArray(), picker.GetGalleryThemes().ToArray());
    }

    [TestMethod]
    public void GalleryAppliesOneSurfaceAndUndoesWithoutChangingTheOtherMode()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var forest = catalog.Catalog.Themes[0].Id;
        var ocean = catalog.Catalog.Themes[1].Id;
        var settings = new TestSettingsService(new SettingsModel { ActiveCustomThemeId = forest });
        using var picker = new SavedThemePickerViewModel(settings, catalog, Mock.Of<IThemeService>(), "Built-in");
        picker.UseSeparateThemes = true;
        picker.PreviewDark = true;
        picker.Target = ThemeTarget.Dock;
        picker.Apply(ocean);
        Assert.IsTrue(picker.IsSelected(ocean));
        Assert.IsTrue(picker.CanSaveMix);
        picker.Target = ThemeTarget.All;
        Assert.IsFalse(picker.IsSelected(null));
        Assert.IsFalse(picker.IsSelected(forest));
        picker.Target = ThemeTarget.Flyout;
        picker.Apply(null);
        Assert.AreEqual(new ThemeSelection(forest, ocean, null), picker.Selection);
        picker.PreviewDark = false;
        Assert.AreEqual(ThemeSelection.All(forest), picker.Selection);
        picker.Undo();
        Assert.AreEqual(new ThemeSelection(forest, ocean, forest), settings.Settings.GetThemeSelection(true));
        Assert.IsFalse(picker.CanUndo);
        picker.PreviewDark = true;
        picker.Target = ThemeTarget.All;
        picker.Apply(ocean);
        Assert.AreEqual(ocean, settings.Settings.DarkCustomThemeId);
        Assert.IsFalse(picker.CanSaveMix);
    }

    [TestMethod]
    public void GalleryMissingSourceFallsBackOnlyForThatSurfaceAndPreventsLossyCopy()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var dock = catalog.Catalog.Themes[0] with { ClassicControls = true };
        var settings = new TestSettingsService(new SettingsModel().WithThemeSelection(false, new ThemeSelection("missing", dock.Id, null)));
        using var picker = new SavedThemePickerViewModel(settings, catalog, Mock.Of<IThemeService>(), "Built-in");
        Assert.IsFalse(picker.TrySaveMix("Incomplete", out _));
        var resolved = ThemeComposition.Resolve(picker.Selection, id => id == dock.Id ? dock : null)!;
        Assert.IsTrue(resolved.GetStyle(false, ThemeTarget.Palette).BuiltIn);
        Assert.IsTrue(resolved.GetStyle(true, ThemeTarget.Dock).ClassicControls);
        Assert.IsTrue(resolved.GetStyle(false, ThemeTarget.Flyout).BuiltIn);
        picker.Target = ThemeTarget.Palette;
        picker.Apply(null);
        Assert.IsTrue(picker.TrySaveMix("Recovered", out _));
    }

    [TestMethod]
    public void EditingAndDeletingOneSourcePreservesOtherSurfacesAndNewGalleryCopies()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var forest = catalog.Catalog.Themes[0].Id;
        var ocean = catalog.Catalog.Themes[1].Id;
        var selection = new ThemeSelection(forest, ocean, forest);
        var settings = new TestSettingsService(new SettingsModel().WithThemeSelection(false, selection));
        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        editor.ThemeName = "Forest draft";
        Assert.IsFalse(editor.ShowApplyAfterSave);
        using var picker = new SavedThemePickerViewModel(settings, catalog, Mock.Of<IThemeService>(), "Built-in");
        Assert.IsTrue(picker.TrySaveMix("Saved mix", out _));
        editor.RefreshActiveTheme();
        Assert.AreEqual("Forest draft", editor.ThemeName);
        Assert.IsTrue(editor.TrySave());
        Assert.AreEqual(selection, picker.Selection);
        Assert.IsTrue(editor.TryDeleteSelected());
        Assert.AreEqual(new ThemeSelection(null, ocean, null), picker.Selection);
        Assert.IsTrue(catalog.Catalog.Themes.Any(t => t.Name == "Saved mix"));
    }

    [TestMethod]
    public async Task GalleryCopyFlattensBothModesAndPreservesSurfaceStylesInPackages()
    {
        var catalog = CreateCatalogWithTwoThemes();
        var colors = new ThemeSemanticColorsDefinition { Info = new() { Foreground = "#FF00AACC" } };
        var variant = new ThemeVariantDefinition
        {
            SemanticColors = colors,
            DockFont = new ThemeFontDefinition { Size = ThemeFontDefinition.MaximumDockSize },
            DockAppearance = new ThemeDockAppearanceDefinition { Enabled = true, Contour = ThemeDockContourPreset.Tab },
            DockFlyout = new ThemeSurfaceDefinition { Material = ThemeMaterialPreset.Solid, BackgroundColor = "#FFE0E0CC" },
        };
        var forest = catalog.Catalog.Themes[0];
        var ocean = catalog.Catalog.Themes[1] with
        {
            ClassicControls = true,
            BasePreset = ThemeBasePreset.Colorful,
            Light = variant,
            Dark = variant,
            UnlinkedProperties = ["Dock.IslandSpacing", "Palette.CommandBarMode", "Flyout.Shape"],
        };
        Assert.IsTrue(catalog.TrySave(new ThemeCatalog { Themes = [forest, ocean] }, out _));
        var settings = new TestSettingsService(new SettingsModel { UseSeparateThemes = true }
            .WithThemeSelection(false, new ThemeSelection(forest.Id, ocean.Id, null))
            .WithThemeSelection(true, new ThemeSelection(null, forest.Id, ocean.Id)));
        using var picker = new SavedThemePickerViewModel(settings, catalog, Mock.Of<IThemeService>(), "Built-in");
        Assert.IsTrue(picker.TrySaveMix("My mix", out _));
        Assert.IsTrue(picker.Selection.IsMixed);
        var copy = catalog.Catalog.Themes.Last();
        var validation = new ThemeDefinitionValidator().ValidateTheme(copy);
        Assert.IsTrue(validation.IsValid, validation.FirstError);
        Assert.IsTrue(copy.UnlinkedProperties!.SetEquals(["Dock.IslandSpacing", "Flyout.Shape"]));
        Assert.AreEqual(variant.DockFont, copy.Light.DockFont);
        Assert.AreEqual(variant.DockAppearance, copy.Light.DockAppearance);
        Assert.AreEqual(variant.DockFlyout, copy.Dark.DockFlyout);
        Assert.IsFalse(copy.GetStyle(false, ThemeTarget.Palette).ClassicControls);
        Assert.IsTrue(copy.GetStyle(false, ThemeTarget.Dock).ClassicControls);
        Assert.IsTrue(copy.GetStyle(true, ThemeTarget.Palette).BuiltIn);
        Assert.AreEqual(colors, copy.GetStyle(true, ThemeTarget.Flyout).SemanticColors);
        var nested = ThemeComposition.Resolve(new ThemeSelection(null, copy.Id, null), _ => copy)!;
        Assert.IsTrue(nested.UnlinkedProperties!.SetEquals(["Dock.IslandSpacing"]));
        Assert.AreEqual(copy.Light.DockStyle, nested.Light.DockStyle);
        Assert.IsNull(nested.Dark.FlyoutStyle!.SemanticColors);

        var editor = new ThemeBuilderViewModel(catalog, settings, new ThemeDefinitionValidator());
        editor.SelectTheme(2);
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}{ThemePackage.FileExtension}");
        try
        {
            await editor.ExportPackageAsync(path, new ThemeMetadata());
            var imported = await editor.ReadPackageAsync(path);
            Assert.AreEqual(copy.Light, imported.Light);
            Assert.AreEqual(copy.Dark, imported.Dark);
        }
        finally
        {
            File.Delete(path);
        }

        editor.SetVariant(0);
        editor.SetSurface(1);
        editor.ClassicControls = false;
        Assert.IsFalse(editor.Draft.GetStyle(false, ThemeTarget.Dock).ClassicControls);
        Assert.IsTrue(editor.Draft.GetStyle(true, ThemeTarget.Flyout).ClassicControls);
    }

    private static TestThemeCatalogService CreateCatalogWithTwoThemes()
    {
        var catalog = new TestThemeCatalogService();
        var forest = new ThemeDefinition { Id = Guid.NewGuid().ToString("D"), Name = "Forest" };
        var ocean = new ThemeDefinition { Id = Guid.NewGuid().ToString("D"), Name = "Ocean" };
        Assert.IsTrue(catalog.TrySave(new ThemeCatalog { Themes = [forest, ocean] }, out _));
        return catalog;
    }

    private sealed class TestThemeCatalogService : IThemeCatalogService
    {
        private string? _loadError;

        public TestThemeCatalogService(string? loadError = null)
        {
            _loadError = loadError;
        }

        public ThemeCatalog Catalog { get; private set; } = new();

        public string? LoadError => _loadError;

        public string? WriteError { get; set; }

        public event EventHandler? CatalogChanged;

        public bool TryGetTheme(string id, out ThemeDefinition? theme)
        {
            theme = Catalog.Themes.FirstOrDefault(item => item.Id == id);
            return theme is not null;
        }

        public bool TrySave(ThemeCatalog catalog, out string? errorMessage)
        {
            if (WriteError is not null)
            {
                errorMessage = WriteError;
                return false;
            }

            Catalog = catalog;
            _loadError = null;
            errorMessage = null;
            CatalogChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
    }

    private sealed class TestSettingsService : ISettingsService
    {
        public TestSettingsService()
        {
        }

        public TestSettingsService(SettingsModel settings)
        {
            Settings = settings;
        }

        public SettingsModel Settings { get; private set; } = new();

        public event TypedEventHandler<ISettingsService, SettingsModel>? SettingsChanged;

        public void Save(bool hotReload = true)
        {
            if (hotReload)
            {
                SettingsChanged?.Invoke(this, Settings);
            }
        }

        public void UpdateSettings(Func<SettingsModel, SettingsModel> transform, bool hotReload = true)
        {
            Settings = transform(Settings);
            if (hotReload)
            {
                SettingsChanged?.Invoke(this, Settings);
            }
        }
    }
}
