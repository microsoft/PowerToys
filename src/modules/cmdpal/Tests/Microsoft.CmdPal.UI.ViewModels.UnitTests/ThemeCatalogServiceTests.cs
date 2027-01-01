// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public class ThemeCatalogServiceTests
{
    private string _directory = null!;

    [TestInitialize]
    public void Setup()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"ThemeCatalogServiceTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [TestMethod]
    public void SaveAndReload_RoundTripsThemeCatalog()
    {
        var service = CreateService();
        var theme = CreateTheme();

        Assert.IsTrue(service.TrySave(new ThemeCatalog { Themes = [theme] }, out var errorMessage));
        Assert.IsNull(errorMessage);

        var reloaded = CreateService();
        Assert.IsNull(reloaded.LoadError);
        Assert.AreEqual(theme, reloaded.Catalog.Themes[0]);
        Assert.IsTrue(reloaded.TryGetTheme(theme.Id, out var resolved));
        Assert.AreEqual(theme, resolved);
    }

    [TestMethod]
    public void SaveAndReload_RoundTripsDockDefaultsAndIslandGeometry()
    {
        var theme = CreateTheme() with
        {
            Light = new ThemeVariantDefinition
            {
                DockAppearance = new ThemeDockAppearanceDefinition
                {
                    Enabled = true,
                    AnimateChanges = false,
                    Contour = ThemeDockContourPreset.OppositeChamfer,
                    Slant = ThemeDockSlantPreset.Trapezoid,
                    SlantAngle = 9,
                    EdgeStripThickness = 4,
                    StartIsland = new ThemeSurfaceDefinition
                    {
                        IslandGeometry = new ThemeDockGeometryDefinition
                        {
                            Contour = ThemeDockContourPreset.Ticket,
                            Slant = ThemeDockSlantPreset.Parallelogram,
                            SlantAngle = 24,
                            OpenCorners = ThemeDockCornerPreset.Square,
                            CustomPath = "M 0 0 L 100 0 L 100 100 L 0 100 Z",
                        },
                    },
                },
            },
        };

        Assert.IsTrue(CreateService().TrySave(new ThemeCatalog { Themes = [theme] }, out _));
        var reloaded = CreateService();
        Assert.IsNull(reloaded.LoadError);
        Assert.AreEqual(theme, reloaded.Catalog.Themes[0]);
    }

    [TestMethod]
    public void Load_LegacyDockPreservesContourAndMaterialWithoutAddingSlant()
    {
        var theme = CreateTheme() with
        {
            Dark = new ThemeVariantDefinition
            {
                DockAppearance = new ThemeDockAppearanceDefinition
                {
                    Enabled = true,
                    Contour = ThemeDockContourPreset.EdgeIslandSCurve,
                    EndIsland = new ThemeSurfaceDefinition { Material = ThemeMaterialPreset.Acrylic },
                },
            },
        };
        Assert.IsTrue(CreateService().TrySave(new ThemeCatalog { Themes = [theme] }, out _));
        var path = Path.Combine(_directory, "themes.json");
        var catalog = JsonNode.Parse(File.ReadAllText(path))!;
        var dock = catalog["Themes"]![0]!["Dark"]!["DockAppearance"]!.AsObject();
        dock["Contour"] = 4;
        dock.Remove("Slant");
        dock.Remove("SlantAngle");
        dock.Remove("EdgeStripThickness");
        dock.Remove("AnimateChanges");
        Assert.IsFalse(dock.ContainsKey("CustomPath"));
        Assert.IsFalse(dock["EndIsland"]!.AsObject().ContainsKey("IslandGeometry"));
        File.WriteAllText(path, catalog.ToJsonString());

        var reloaded = CreateService();
        Assert.IsNull(reloaded.LoadError);
        var appearance = reloaded.Catalog.Themes[0].Dark.DockAppearance;
        Assert.AreEqual(ThemeMaterialPreset.Acrylic, appearance.EndIsland.Material);
        Assert.AreEqual(ThemeDockContourPreset.EdgeIslandSCurve, appearance.GetIslandGeometry(appearance.EndIsland).Contour);
        Assert.AreEqual(ThemeDockSlantPreset.None, appearance.Slant);
        Assert.AreEqual(16, appearance.SlantAngle);
        Assert.AreEqual(0, appearance.EdgeStripThickness);
        Assert.IsTrue(appearance.AnimateChanges);
    }

    [TestMethod]
    public async Task Windows98Theme_RoundTripsThroughTheCatalogAndPortablePackage()
    {
        var catalog = CreateService();
        var settings = new Mock<ISettingsService>();
        settings.SetupGet(s => s.Settings).Returns(new SettingsModel());
        var editor = new ThemeBuilderViewModel(catalog, settings.Object, new ThemeDefinitionValidator()) { ApplyAfterSave = false };
        Assert.IsTrue(editor.TryCreateWindows98Theme(), editor.StatusMessage);
        var sample = editor.Draft;
        Assert.IsTrue(editor.ClassicControls);
        Assert.AreEqual("Windows 98", sample.Name);
        Assert.IsNotNull(sample.Metadata);
        Assert.IsFalse(string.IsNullOrEmpty(sample.Metadata.Author));
        Assert.AreEqual(ThemeBasePreset.Normal, sample.BasePreset);
        Assert.AreEqual("#FFC0C0C0", sample.Light.MainShell.BackgroundColor);
        Assert.AreEqual("#FF46515F", sample.Dark.MainShell.BackgroundColor);
        Assert.AreNotEqual(sample.Light.ResultsBackground, sample.Dark.ResultsBackground);
        Assert.AreNotEqual(sample.Light.DetailsBackground, sample.Dark.DetailsBackground);
        Assert.AreNotEqual(sample.Light.CommandBarBackground, sample.Dark.CommandBarBackground);
        Assert.AreNotEqual(sample.Light.Dock.BackgroundColor, sample.Dark.Dock.BackgroundColor);
        Assert.AreNotEqual(sample.Light.DockFlyout.BackgroundColor, sample.Dark.DockFlyout.BackgroundColor);
        Assert.AreEqual(sample.Dark.Dock.BackgroundColor, sample.Dark.DockAppearance.Items.BackgroundColor);
        Assert.AreEqual(sample.Dark.Dock.BackgroundColor, sample.Dark.DockFlyout.BackgroundColor);
        Assert.AreEqual(ThemeBrushResources.Raised, sample.Light.MainShell.BorderResource);
        Assert.AreEqual(ThemeBrushResources.Inset, sample.Light.DetailsLayout?.Border?.BorderResource);
        Assert.AreEqual(ThemeBrushResources.Raised, sample.Dark.MainShell.BorderResource);
        Assert.AreEqual(ThemeBrushResources.Inset, sample.Dark.DetailsLayout?.Border?.BorderResource);
        Assert.AreEqual("#FFFFFFFF", sample.Light.DetailsBackground?.BackgroundColor);
        Assert.AreEqual("#FF111822", sample.Dark.DetailsBackground?.BackgroundColor);
        foreach (var variant in new[] { sample.Light, sample.Dark })
        {
            var face = new ThemeBackgroundDefinition { Material = ThemeMaterialPreset.Solid, BackgroundColor = variant.MainShell.BackgroundColor };
            Assert.AreEqual(face, variant.SearchBarBackground);
            Assert.AreEqual(face, variant.ResultsBackground);
            Assert.AreEqual(face, variant.CommandBarBackground);
            Assert.AreEqual(ThemeMaterialPreset.Solid, variant.DetailsBackground?.Material);
            Assert.IsNull(variant.ResultsLayout?.Margin);
            foreach (var panel in new[] { variant.SearchBarLayout, variant.CommandBarLayout })
            {
                Assert.IsNull(panel?.Margin);
                Assert.AreEqual(ThemeBrushResources.Inset, panel?.Border?.BorderResource);
                Assert.AreEqual(2, panel?.Border?.Thickness);
            }
        }

        Assert.AreEqual(ThemeDockLayoutPreset.FullWidth, sample.Light.DockAppearance.Layout);
        Assert.IsTrue(editor.TrySave(), editor.StatusMessage);

        var reopened = new ThemeBuilderViewModel(CreateService(), settings.Object, new ThemeDefinitionValidator());
        Assert.AreEqual(sample, reopened.Draft);
        var path = Path.Combine(_directory, "Windows98.cmdpaltheme");
        await reopened.ExportPackageAsync(path, sample.Metadata);
        var imported = await reopened.ReadPackageAsync(path);
        Assert.AreEqual(sample, imported);
        Assert.IsTrue(reopened.TryImportTheme(imported));
        Assert.AreEqual("Windows 98 (2)", reopened.ThemeName);
        Assert.AreNotEqual(sample.Id, reopened.Draft.Id);
        Assert.IsTrue(reopened.ClassicControls);
    }

    [TestMethod]
    public async Task CommandBarMode_ReadsLegacyFlagsAndWritesOnlyNonDefaultModes()
    {
        var packages = new ThemePackageService(new ThemeDefinitionValidator());
        var path = Path.Combine(_directory, "CommandBar.cmdpaltheme");
        await packages.WriteAsync(path, CreateTheme() with { Metadata = new ThemeMetadata() });
        var package = JsonNode.Parse(await File.ReadAllTextAsync(path))!["Theme"]!;
        package["Light"]!["FloatingCommandBar"] = false;
        package["Dark"]!["FloatingCommandBar"] = true;
        await File.WriteAllTextAsync(path, package.Root.ToJsonString());

        var imported = await packages.ReadAsync(path);
        Assert.AreEqual(ThemeCommandBarMode.Standard, imported.Light.CommandBarMode);
        Assert.AreEqual(ThemeCommandBarMode.Floating, imported.Dark.CommandBarMode);
        Assert.IsTrue(CreateService().TrySave(new ThemeCatalog { Themes = [imported] }, out var error), error);
        Assert.AreEqual(imported, CreateService().Catalog.Themes.Single());

        await packages.WriteAsync(path, imported);
        var saved = JsonNode.Parse(await File.ReadAllTextAsync(path))!["Theme"]!;
        Assert.IsFalse(saved["Light"]!.AsObject().ContainsKey("FloatingCommandBar"));
        Assert.IsFalse(saved["Dark"]!.AsObject().ContainsKey("FloatingCommandBar"));
        Assert.IsFalse(saved["Light"]!.AsObject().ContainsKey("CommandBarMode"));
        Assert.AreEqual("Floating", saved["Dark"]!["CommandBarMode"]!.GetValue<string>());
        Assert.AreEqual(imported, await packages.ReadAsync(path));

        saved["Dark"]!["CommandBarMode"] = 999;
        await File.WriteAllTextAsync(path, saved.Root.ToJsonString());
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => packages.ReadAsync(path));
    }

    [TestMethod]
    public async Task ThemePackage_OmitsClassicControlsWhenOffAndDefaultsToModernWhenMissing()
    {
        var packages = new ThemePackageService(new ThemeDefinitionValidator());
        var path = Path.Combine(_directory, "Default.cmdpaltheme");
        await packages.WriteAsync(path, CreateTheme() with { Metadata = new ThemeMetadata() });
        var package = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        Assert.IsFalse(package["Theme"]!.AsObject().ContainsKey("ClassicControls"));
        var imported = await packages.ReadAsync(path);
        Assert.IsFalse(imported.ClassicControls);
    }

    [TestMethod]
    public async Task SemanticColors_RoundTripOnlyExplicitOverridesThroughTheCatalogAndPackage()
    {
        var theme = CreateTheme() with
        {
            Metadata = new ThemeMetadata(),
            Light = new()
            {
                SemanticColors = new()
                {
                    Info = new() { Foreground = "#ff234567" },
                    Error = new() { Background = "#40FF0000" },
                    Neutral = new() { Foreground = "#FF111111", Background = "#00000000" },
                },
            },
        };

        Assert.IsTrue(CreateService().TrySave(new ThemeCatalog { Themes = [theme] }, out var errorMessage), errorMessage);
        Assert.AreEqual(theme, CreateService().Catalog.Themes.Single());
        var packages = new ThemePackageService(new ThemeDefinitionValidator());
        var path = Path.Combine(_directory, "SemanticColors.cmdpaltheme");
        await packages.WriteAsync(path, theme);
        Assert.AreEqual(theme, await packages.ReadAsync(path));

        var package = JsonNode.Parse(await File.ReadAllTextAsync(path))!["Theme"]!;
        var colors = package["Light"]!["SemanticColors"]!.AsObject();
        Assert.IsFalse(colors.ContainsKey("Success"));
        Assert.IsFalse(colors["Info"]!.AsObject().ContainsKey("Background"));
        Assert.IsFalse(colors["Error"]!.AsObject().ContainsKey("Foreground"));
        Assert.IsFalse(package["Dark"]!.AsObject().ContainsKey("SemanticColors"));

        colors["Error"]!["Background"] = "red";
        await File.WriteAllTextAsync(path, package.Root.ToJsonString());
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => packages.ReadAsync(path));
    }

    [TestMethod]
    public async Task ThemePackage_RoundTripsPartialFontOverridesAndOmitsInheritedValues()
    {
        var packages = new ThemePackageService(new ThemeDefinitionValidator());
        var path = Path.Combine(_directory, "Typography.cmdpaltheme");
        var theme = CreateTheme() with
        {
            Metadata = new ThemeMetadata(),
            Light = new()
            {
                PaletteFont = new() { Family = "Example 書体" },
                DockFont = new() { Size = 11 },
            },
            Dark = new() { FlyoutFont = new() { Weight = 600 } },
        };

        await packages.WriteAsync(path, theme);
        var package = JsonNode.Parse(await File.ReadAllTextAsync(path))!["Theme"]!;
        Assert.IsFalse(package["Light"]!.AsObject().ContainsKey("FlyoutFont"));
        Assert.IsFalse(package["Dark"]!.AsObject().ContainsKey("PaletteFont"));
        Assert.IsFalse(package["Dark"]!.AsObject().ContainsKey("DockFont"));
        Assert.IsFalse(package["Light"]!["PaletteFont"]!.AsObject().ContainsKey("Size"));
        Assert.AreEqual(theme, await packages.ReadAsync(path));

        package["Light"]!["DockFont"]!["Family"] = "file:///local.ttf#Local";
        await File.WriteAllTextAsync(path, package.Root.ToJsonString());
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => packages.ReadAsync(path));
    }

    [TestMethod]
    public async Task ThemePackage_ElementFontsRetainOnlyTheExplicitOverrides()
    {
        var service = CreateService();
        var settings = new Mock<ISettingsService>();
        settings.SetupGet(s => s.Settings).Returns(new SettingsModel());
        var editor = new ThemeBuilderViewModel(service, settings.Object, new ThemeDefinitionValidator());
        editor.FontSize = 15;
        editor.SetElementFont(ThemeFontElement.SearchBox, new() { Family = "Consolas" });
        editor.SetElementFont(ThemeFontElement.Details, new() { Weight = 600 });
        editor.SetVariant(1);
        editor.SetSurface(1);
        editor.SetElementFont(ThemeFontElement.ItemTitle, new() { Weight = 700 });
        editor.SetElementFont(ThemeFontElement.ItemSubtitle, new() { Size = 10 });
        editor.SetSurface(2);
        editor.SetElementFont(ThemeFontElement.CommandBar, new() { Size = 16 });

        var path = Path.Combine(_directory, "ElementFonts.cmdpaltheme");
        var metadata = new ThemeMetadata { Author = "Ada" };
        await editor.ExportPackageAsync(path, metadata);
        var imported = await editor.ReadPackageAsync(path);
        Assert.AreEqual(editor.Draft with { Metadata = metadata }, imported);
        var package = JsonNode.Parse(await File.ReadAllTextAsync(path))!["Theme"]!;
        var palette = package["Light"]!["PaletteFont"]!.AsObject();
        Assert.AreEqual("Consolas", palette["SearchBox"]!["Family"]!.GetValue<string>());
        Assert.IsFalse(palette["SearchBox"]!.AsObject().ContainsKey("Size"));
        Assert.IsFalse(palette.ContainsKey("CommandBar"));
        Assert.AreEqual(700, package["Dark"]!["DockFont"]!["ItemTitle"]!["Weight"]!.GetValue<int>());

        package["Dark"]!["DockFont"]!["SearchBox"] = new JsonObject { ["Size"] = 12 };
        await File.WriteAllTextAsync(path, package.Root.ToJsonString());
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => editor.ReadPackageAsync(path));
    }

    [TestMethod]
    public async Task ThemePackage_ExportsBothVariantsAndMetadataWithoutSavingTheDraft()
    {
        var service = CreateService();
        var settings = new Mock<ISettingsService>();
        settings.SetupGet(s => s.Settings).Returns(new SettingsModel());
        var viewModel = new ThemeBuilderViewModel(service, settings.Object, new ThemeDefinitionValidator());
        viewModel.ThemeName = "Sea glass";
        viewModel.Unlink("Palette.FilterPopup.Border");
        viewModel.Unlink("Palette.Details.Border");
        viewModel.Unlink("Dock.Start.Geometry");
        viewModel.SearchBarBackground.MaterialIndex = (int)ThemeMaterialPreset.Solid;
        viewModel.SearchBarBackground.BackgroundColor = "#AABBCCDD";
        viewModel.FilterButtonBackground.MaterialIndex = (int)ThemeMaterialPreset.Transparent;
        viewModel.FilterButtonBackground.Layout!.BorderModeIndex = 1;
        viewModel.FilterPopupBackground.MaterialIndex = (int)ThemeMaterialPreset.Resource;
        viewModel.FilterPopupBackground.Layout!.BorderModeIndex = 2;
        viewModel.DetailsBackground.MaterialIndex = (int)ThemeMaterialPreset.Acrylic;
        viewModel.DetailsBackground.MaterialOpacity = 72;
        viewModel.SearchBarBackground.Layout!.BorderModeIndex = 1;
        viewModel.ResultsBackground.Layout!.Padding.Top = 4;
        viewModel.CommandBarBackground.Layout!.Margin.Right = 8;
        viewModel.DetailsBackground.Layout!.BorderModeIndex = 2;
        viewModel.DetailsBackground.Layout.UseCustomEdges = true;
        viewModel.DetailsBackground.Layout.Edges.Bottom = 3;
        viewModel.SetSurface(1);
        viewModel.SetDockRegion(1);
        viewModel.DockCustomPath = "M 0 0 L 100 0 L 90 100 L 10 100 Z";
        viewModel.SetVariant(1);
        viewModel.DockContourIndex = (int)ThemeDockContourPreset.Leaf;
        var before = viewModel.Draft;
        var metadata = new ThemeMetadata { Author = "Ada", Description = "Two variants\nCustom dock" };
        var path = Path.Combine(_directory, "theme.cmdpaltheme");

        await viewModel.ExportPackageAsync(path, metadata);
        var theme = await viewModel.ReadPackageAsync(path);

        Assert.IsTrue(theme.UnlinkedProperties!.SetEquals(before.UnlinkedProperties!));
        Assert.AreEqual(before with { Metadata = metadata, UnlinkedProperties = theme.UnlinkedProperties }, theme);
        Assert.AreEqual(4, theme.Dark.ResultsLayout?.Padding?.Top);
        Assert.AreEqual(8, theme.Dark.CommandBarLayout?.Margin?.Right);
        Assert.AreEqual(ThemeDockContourPreset.Leaf, theme.Dark.DockAppearance.StartIsland.IslandGeometry?.Contour);
        Assert.AreEqual("#AABBCCDD", theme.Light.SearchBarBackground?.BackgroundColor);
        Assert.AreEqual(ThemeMaterialPreset.Transparent, theme.Light.FilterButtonBackground?.Material);
        Assert.AreEqual("LayerOnAcrylicPrimaryBackgroundBrush", theme.Light.FilterPopupBackground?.BrushResource);
        Assert.AreEqual(72, theme.Light.DetailsBackground?.MaterialOpacity);
        Assert.AreEqual(0, theme.Light.SearchBarLayout?.Border?.Thickness);
        Assert.AreEqual(4, theme.Light.ResultsLayout?.Padding?.Top);
        Assert.AreEqual(8, theme.Light.CommandBarLayout?.Margin?.Right);
        Assert.AreEqual(3, theme.Light.DetailsLayout?.Border?.Edges?.Bottom);
        Assert.IsNull(theme.Dark.DetailsBackground);
        var package = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        Assert.IsFalse(package["Theme"]!["Dark"]!.AsObject().ContainsKey("DetailsBackground"));
        Assert.IsFalse(package["Theme"]!["Dark"]!.AsObject().ContainsKey("DetailsLayout"));
        Assert.IsFalse(package["Theme"]!["Dark"]!.AsObject().ContainsKey("FilterButtonBackground"));
        Assert.IsFalse(package["Theme"]!["Dark"]!.AsObject().ContainsKey("FilterPopupLayout"));
        Assert.AreSame(before, viewModel.Draft);
        Assert.IsTrue(viewModel.IsDirty);
        Assert.IsEmpty(service.Catalog.Themes);
        Assert.IsFalse(File.Exists(Path.Combine(_directory, "themes.json")));
    }

    [TestMethod]
    [DataRow("format")]
    [DataRow("version")]
    [DataRow("missingVersion")]
    [DataRow("metadata")]
    [DataRow("author")]
    [DataRow("description")]
    [DataRow("unknown")]
    [DataRow("nullVariant")]
    [DataRow("invalidColor")]
    [DataRow("duplicate")]
    public async Task ThemePackage_RejectsInvalidFormatOrPayload(string fault)
    {
        var packages = new ThemePackageService(new ThemeDefinitionValidator());
        var path = Path.Combine(_directory, "theme.cmdpaltheme");
        await packages.WriteAsync(path, CreateTheme() with { Metadata = new ThemeMetadata() });
        var document = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        var theme = document["Theme"]!;
        switch (fault)
        {
            case "format":
                document["Format"] = "AnotherFormat";
                break;
            case "version":
                document["FormatVersion"] = 2;
                break;
            case "missingVersion":
                document.AsObject().Remove("FormatVersion");
                break;
            case "metadata":
                theme["Metadata"] = null;
                break;
            case "author":
                theme["Metadata"]!["Author"] = "Ada\nSam";
                break;
            case "description":
                theme["Metadata"]!["Description"] = new string('a', ThemeMetadata.MaximumDescriptionLength + 1);
                break;
            case "unknown":
                theme["Light"]!["AdditionalContent"] = "not supported";
                break;
            case "nullVariant":
                theme["Dark"] = null;
                break;
            case "invalidColor":
                theme["Dark"]!["Dock"]!["BorderColor"] = "red";
                break;
        }

        var json = document.ToJsonString();
        if (fault == "duplicate")
        {
            json = json.Insert(1, "\"FormatVersion\":1,");
        }

        await File.WriteAllTextAsync(path, json);
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => packages.ReadAsync(path));
    }

    [TestMethod]
    public async Task ThemePackage_RejectsOversizeFilesAndPreservesExistingFilesOnInvalidExport()
    {
        var packages = new ThemePackageService(new ThemeDefinitionValidator());
        var path = Path.Combine(_directory, "theme.cmdpaltheme");
        var invalid = CreateTheme() with { Metadata = new ThemeMetadata { Author = new string('x', ThemeMetadata.MaximumAuthorLength + 1) } };
        await File.WriteAllTextAsync(path, "existing");
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => packages.WriteAsync(path, invalid));
        Assert.AreEqual("existing", await File.ReadAllTextAsync(path));
        await File.WriteAllBytesAsync(path, new byte[ThemePackageService.MaximumPackageBytes + 1]);
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => packages.ReadAsync(path));
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => packages.WriteAsync(
            Path.Combine(_directory, "themes.json"), CreateTheme() with { Metadata = new ThemeMetadata() }));
        Assert.IsFalse(File.Exists(Path.Combine(_directory, "themes.json")));
    }

    [TestMethod]
    public void OversizeCatalog_CannotReplaceReadableCatalog()
    {
        var service = CreateService();
        var saved = CreateTheme();
        Assert.IsTrue(service.TrySave(new ThemeCatalog { Themes = [saved] }, out _));
        var geometry = new ThemeDockGeometryDefinition { CustomPath = "M 0 0 L 100 0 L 0 100 Z".PadRight(ThemeDockPath.MaximumLength) };
        var island = new ThemeSurfaceDefinition { IslandGeometry = geometry };
        var dock = new ThemeDockAppearanceDefinition { StartIsland = island, CenterIsland = island, EndIsland = island };
        var variant = new ThemeVariantDefinition { DockAppearance = dock };
        var large = new ThemeCatalog
        {
            Themes = [.. Enumerable.Range(1, ThemeDefinitionValidator.MaximumThemes)
                .Select(index => CreateTheme() with { Name = $"Theme {index}", Light = variant, Dark = variant })],
        };

        Assert.IsFalse(service.TrySave(large, out var error));
        Assert.IsNotNull(error);
        Assert.AreEqual(saved, service.Catalog.Themes.Single());
        Assert.AreEqual(saved, CreateService().Catalog.Themes.Single());
    }

    [TestMethod]
    public void InvalidFile_IsPreservedAndReported()
    {
        var filePath = Path.Combine(_directory, "themes.json");
        File.WriteAllText(filePath, "{ invalid");

        var service = CreateService();

        Assert.AreEqual(0, service.Catalog.Themes.Count);
        Assert.IsFalse(string.IsNullOrWhiteSpace(service.LoadError));
        Assert.AreEqual("{ invalid", File.ReadAllText(filePath));
    }

    [TestMethod]
    public void SavingAfterLoadFailure_PreservesBothOriginalsAcrossSubsequentSaves()
    {
        var path = Path.Combine(_directory, "themes.json");
        var original = CreateService();
        Assert.IsTrue(original.TrySave(new ThemeCatalog { Themes = [CreateTheme()] }, out _));
        var lastGood = File.ReadAllText(path);
        File.Copy(path, path + ".bak");
        const string Unreadable = "{ invalid";
        File.WriteAllText(path, Unreadable);

        var service = CreateService();
        Assert.IsNotNull(service.LoadError);
        var replacement = new ThemeCatalog { Themes = [CreateTheme()] };
        Assert.IsTrue(service.TrySave(replacement, out _));
        Assert.IsNull(service.LoadError);
        Assert.IsTrue(service.TrySave(new ThemeCatalog(), out _));

        var recovery = Directory.GetDirectories(_directory, "ThemeRecovery-*").Single();
        Assert.AreEqual(Unreadable, File.ReadAllText(Path.Combine(recovery, "themes.json")));
        Assert.AreEqual(lastGood, File.ReadAllText(Path.Combine(recovery, "themes.json.bak")));
        Assert.IsEmpty(CreateService().Catalog.Themes);
    }

    [TestMethod]
    public void InvalidCatalog_IsNotSaved()
    {
        var service = CreateService();
        var invalid = CreateTheme() with
        {
            Light = CreateTheme().Light with
            {
                Dock = CreateTheme().Light.Dock with { BorderColor = "red" },
            },
        };

        Assert.IsFalse(service.TrySave(new ThemeCatalog { Themes = [invalid] }, out var errorMessage));
        Assert.IsFalse(string.IsNullOrWhiteSpace(errorMessage));
        Assert.IsFalse(File.Exists(Path.Combine(_directory, "themes.json")));
    }

    [TestMethod]
    public void SeparateThemeIds_PersistWithoutChangingTheCatalog()
    {
        var appInfo = new Mock<IApplicationInfoService>();
        appInfo.SetupGet(service => service.ConfigDirectory).Returns(_directory);
        var light = Guid.NewGuid().ToString("D");
        var dark = Guid.NewGuid().ToString("D");
        var service = new SettingsService(new PersistenceService(), appInfo.Object);
        service.UpdateSettings(
            settings => settings with
            {
                ActiveCustomThemeId = light,
                DarkCustomThemeId = dark,
                UseSeparateThemes = true,
            },
            hotReload: false);

        var reloaded = new SettingsService(new PersistenceService(), appInfo.Object).Settings;
        Assert.IsTrue(reloaded.UseSeparateThemes);
        Assert.AreEqual(light, reloaded.GetCustomThemeId(false));
        Assert.AreEqual(dark, reloaded.GetCustomThemeId(true));
        Assert.IsFalse(File.Exists(Path.Combine(_directory, "themes.json")));
    }

    [TestMethod]
    public void ActiveThemeId_PersistsThroughSettingsReload()
    {
        var appInfo = new Mock<IApplicationInfoService>();
        appInfo.SetupGet(service => service.ConfigDirectory).Returns(_directory);
        var activeId = Guid.NewGuid().ToString("D");
        var service = new SettingsService(new PersistenceService(), appInfo.Object);

        service.UpdateSettings(settings => settings with { ActiveCustomThemeId = activeId }, hotReload: false);

        var reloaded = new SettingsService(new PersistenceService(), appInfo.Object);
        Assert.AreEqual(activeId, reloaded.Settings.ActiveCustomThemeId);
    }

    private ThemeCatalogService CreateService()
    {
        var appInfo = new Mock<IApplicationInfoService>();
        appInfo.SetupGet(service => service.ConfigDirectory).Returns(_directory);
        return new ThemeCatalogService(appInfo.Object, new ThemeDefinitionValidator());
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
