// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Xml.Linq;
using Microsoft.CmdPal.UI.Controls;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.UI;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public class SurfaceThemeResourceTests
{
    private static readonly XNamespace PresentationNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace CmdPalControlsNamespace = "using:Microsoft.CmdPal.UI.Controls";
    private static readonly XNamespace DockNamespace = "using:Microsoft.CmdPal.UI.Dock";
    private static readonly XNamespace WinUiControlsNamespace = "using:Microsoft.UI.Xaml.Controls";

    private static readonly string[] PreviewActions =
    [
        "CmdPal_AppearancePage_OpenCommandPalette",
        "CmdPal_AppearancePage_OpenThemeBuilder",
        "CmdPal_AppearancePage_ResetAppearance",
    ];

    private static readonly string[] ForegroundModes = ["Settings_ThemeBuilder_ForegroundAuto", "Settings_ThemeBuilder_ForegroundCustom", "Settings_ThemeBuilder_MaterialResource"];

    private static readonly string[] BuiltInTargets = ["backdrop", "background"];
    private static readonly string[] ThemeKeys = ["Dark", "Light", "HighContrast"];

    private static readonly string[] ProviderSurfaceBrushKeys =
    [
        "CmdPal.MainShell.SurfaceBorderBrush",
        "CmdPal.MainShell.TopBarBackgroundBrush",
        "CmdPal.MainShell.TopBarBorderBrush",
        "CmdPal.MainShell.CommandBarBorderBrush",
        "CmdPal.MainShell.DetailsBorderBrush",
        "CmdPal.MainShell.ContentBackgroundBrush",
        "CmdPal.MainShell.QuickAccessBackgroundBrush",
        "CmdPal.MainShell.CommandBarBackgroundBrush",
        "CmdPal.MainShell.FloatingCommandBarBackgroundBrush",
        "CmdPal.MainShell.DetailsBackgroundBrush",
        "CmdPal.MainShell.SectionBorderBrush",
        "CmdPal.Dock.SurfaceBorderBrush",
        "CmdPal.Dock.IslandEditBackgroundBrush",
        "CmdPal.Dock.IslandEditBorderBrush",
        "CmdPal.Dock.Flyout.PresenterBackgroundBrush",
        "CmdPal.Dock.Flyout.PresenterBorderBrush",
        "CmdPal.Dock.Flyout.SurfaceBackgroundBrush",
        "CmdPal.Dock.Flyout.SurfaceBorderBrush",
        "CmdPal.Dock.Flyout.ContentBorderBrush",
    ];

    private static readonly string[] SharedSurfaceResourceKeys =
    [
        "CmdPal.MainShell.Shadow",
        "CmdPal.Motion.MainShell.Resize.Enabled",
        "CmdPal.Motion.MainShell.Resize.Duration",
        "CmdPal.MainShell.ShadowPadding",
        "CmdPal.MainShell.CornerRadius",
        "CmdPal.MainShell.SurfaceTemplate",
        "CmdPal.MainShell.SurfaceStyle",
        "CmdPal.MainShell.TopBarSurfaceStyle",
        "CmdPal.MainShell.QuickAccessSurfaceStyle",
        "CmdPal.MainShell.ContentSurfaceStyle",
        "CmdPal.MainShell.CommandBarSurfaceStyle",
        "CmdPal.MainShell.FloatingCommandBar",
        "CmdPal.MainShell.FloatingCommandBarSurfaceStyle",
        "CmdPal.MainShell.FloatingCommandButtonStyle",
        "CmdPal.List.FontSize",
        "CmdPal.List.FontWeight",
        "CmdPal.Caption.FontSize",
        "CmdPal.Details.CaptionFontSize",
        "CmdPal.Details.TitleFontSize",
        "CmdPal.Details.TitleFontWeight",
        "CmdPal.Dock.ItemFontFamily",
        "CmdPal.Dock.ItemFontSize",
        "CmdPal.Dock.ItemFontWeight",
        "CmdPal.Dock.ItemSubtitleFontFamily",
        "CmdPal.Dock.ItemSubtitleFontSize",
        "CmdPal.Dock.ItemSubtitleFontWeight",
        "CmdPal.Dock.SurfaceTemplate",
        "CmdPal.Dock.SurfaceStyle",
        "CmdPal.Dock.SurfaceContourPreset",
        "CmdPal.Dock.SurfaceEdgeCornersPreset",
        "CmdPal.Dock.SurfaceOpenCornersPreset",
        "CmdPal.Dock.IslandTemplate",
        "CmdPal.Dock.IslandStyle",
        "CmdPal.Dock.IslandSpacing",
        "CmdPal.Dock.IslandPadding",
        "CmdPal.Dock.StartIslandStyle",
        "CmdPal.Dock.CenterIslandStyle",
        "CmdPal.Dock.EndIslandStyle",
        "CmdPal.Dock.StartIslandBackgroundBrush",
        "CmdPal.Dock.CenterIslandBackgroundBrush",
        "CmdPal.Dock.EndIslandBackgroundBrush",
        "CmdPal.Dock.StartIslandShowDisplayEdgeBorder",
        "CmdPal.Dock.CenterIslandShowDisplayEdgeBorder",
        "CmdPal.Dock.EndIslandShowDisplayEdgeBorder",
        "CmdPal.Dock.StartIslandContourPreset",
        "CmdPal.Dock.CenterIslandContourPreset",
        "CmdPal.Dock.EndIslandContourPreset",
        "CmdPal.Dock.StartIslandEdgeCornersPreset",
        "CmdPal.Dock.CenterIslandEdgeCornersPreset",
        "CmdPal.Dock.EndIslandEdgeCornersPreset",
        "CmdPal.Dock.StartIslandOpenCornersPreset",
        "CmdPal.Dock.CenterIslandOpenCornersPreset",
        "CmdPal.Dock.EndIslandOpenCornersPreset",
        "CmdPal.Dock.ItemBackgroundBrush",
        "CmdPal.Dock.ItemBackgroundPointerOverBrush",
        "CmdPal.Dock.ItemBackgroundPressedBrush",
        "CmdPal.Dock.ItemBorderBrush",
        "CmdPal.Dock.ItemBorderBrushPointerOver",
        "CmdPal.Dock.ItemBorderBrushPressed",
        "CmdPal.Dock.ItemBorderThickness",
        "CmdPal.Dock.ItemCornerRadius",
        "CmdPal.Dock.ItemShapePreset",
        "CmdPal.Dock.ItemPadding",
        "CmdPal.Dock.ItemIconLabelSpacing",
        "CmdPal.Dock.Flyout.PresenterStyle",
        "CmdPal.Dock.Flyout.SystemBackdrop",
        "CmdPal.Dock.Flyout.SurfaceTemplate",
        "CmdPal.Dock.Flyout.SurfaceStyle",
        "CmdPal.Dock.Flyout.TopBarSurfaceStyle",
        "CmdPal.Dock.Flyout.ContentSurfaceStyle",
        "CmdPal.Dock.Flyout.CommandBarSurfaceStyle",
    ];

    private static readonly string[] HighContrastDockItemBrushKeys =
    [
        "CmdPal.Dock.ItemBackgroundBrush",
        "CmdPal.Dock.ItemBackgroundPointerOverBrush",
        "CmdPal.Dock.ItemBackgroundPressedBrush",
        "CmdPal.Dock.ItemBorderBrush",
        "CmdPal.Dock.ItemBorderBrushPointerOver",
        "CmdPal.Dock.ItemBorderBrushPressed",
    ];

    [TestMethod]
    public void SharedSurfaceDictionaryDefinesRequiredPurposeNamedResources()
    {
        var document = XDocument.Load(GetTestAsset("Theme.Surface.xaml"));
        var keys = document.Descendants()
            .Select(element => element.Attribute(XamlNamespace + "Key")?.Value)
            .Where(key => key is not null)
            .Cast<string>()
            .ToList();

        AssertResourcesExist(keys, SharedSurfaceResourceKeys);
        AssertNoDuplicateKeys(keys);
    }

    [DataTestMethod]
    [DataRow("Theme.Normal.xaml")]
    [DataRow("Theme.Colorful.xaml")]
    public void ProvidersDefineSurfaceBrushesForEveryColorMode(string fileName)
    {
        var document = XDocument.Load(GetTestAsset(fileName));

        foreach (var themeKey in ThemeKeys)
        {
            var theme = document
                .Descendants(PresentationNamespace + "ResourceDictionary")
                .Single(element => element.Attribute(XamlNamespace + "Key")?.Value == themeKey);
            var keys = theme.Elements()
                .Select(element => element.Attribute(XamlNamespace + "Key")?.Value)
                .Where(key => key is not null)
                .Cast<string>()
                .ToList();

            AssertResourcesExist(keys, ProviderSurfaceBrushKeys, $"{fileName}:{themeKey}");
            AssertNoDuplicateKeys(keys, $"{fileName}:{themeKey}");
        }
    }

    [DataTestMethod]
    [DataRow("Theme.Normal.xaml")]
    [DataRow("Theme.Colorful.xaml")]
    public void ProvidersDefineHighContrastDockItemStateBrushes(string fileName)
    {
        var document = XDocument.Load(GetTestAsset(fileName));
        var highContrast = document
            .Descendants(PresentationNamespace + "ResourceDictionary")
            .Single(element => element.Attribute(XamlNamespace + "Key")?.Value == "HighContrast");
        var keys = highContrast.Elements()
            .Select(element => element.Attribute(XamlNamespace + "Key")?.Value)
            .Where(key => key is not null)
            .Cast<string>()
            .ToList();

        AssertResourcesExist(keys, HighContrastDockItemBrushKeys, $"{fileName}:HighContrast dock items");
    }

    [TestMethod]
    public void PersonalizationStartsWithScreenPreviewAndActionsBeforeTheGallery()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("AppearancePage.xaml"));
        var monitor = page.Descendants(CmdPalControlsNamespace + "ScreenPreview").Single();
        var previewRow = monitor.Parent!;
        var gallery = page.Descendants().Single(element => (string?)element.Attribute(XamlNamespace + "Name") == "ThemeTiles");
        Assert.IsTrue(XNode.DocumentOrderComparer.Compare(previewRow, gallery) < 0);
        var actions = previewRow.Descendants(PresentationNamespace + "Button")
            .Select(button => (string?)button.Attribute("AutomationProperties.AutomationId")).ToArray();
        CollectionAssert.AreEqual(PreviewActions, actions);
    }

    [TestMethod]
    public void GalleryOnlyOffersAssignmentChoicesWhenUsingSeparateThemes()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("AppearancePage.xaml"));
        var gallery = page.Descendants().Single(element => (string?)element.Attribute(XamlNamespace + "Name") == "ThemeGallery");
        var assignments = gallery.Descendants().Single(element => (string?)element.Attribute(XamlNamespace + "Name") == "ThemeAssignments");
        Assert.AreEqual("{x:Bind SavedThemes.UseSeparateThemes, Mode=OneWay}", assignments.Attribute("Visibility")?.Value);
        Assert.AreEqual(2, assignments.Descendants(PresentationNamespace + "RadioButton").Count());
        Assert.IsFalse(gallery.Descendants().Any(element => (string?)element.Attribute("AutomationProperties.AutomationId") == "CmdPal_ThemeGallery_Mode"));
        var colorMode = page.Descendants().Single(element => (string?)element.Attribute("AutomationProperties.AutomationId") == "CmdPal_AppearancePage_Theme");
        Assert.IsFalse(colorMode.Ancestors().Contains(gallery));
        Assert.AreEqual("{x:Bind ViewModel.Appearance.ThemeIndex, Mode=TwoWay}", colorMode.Attribute("SelectedIndex")?.Value);
    }

    [TestMethod]
    public void ThemeGalleryUsesABoundedWrappingGridInsideTheThemeExpander()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("AppearancePage.xaml"));
        var expander = page.Descendants().Single(element => (string?)element.Attribute(XamlNamespace + "Name") == "ThemeGallery");
        Assert.AreEqual("SettingsExpander", expander.Name.LocalName);

        // SettingsExpander applies its item style to each direct child.
        var items = expander.Element(expander.Name.Namespace + "SettingsExpander.Items")!;
        var cards = items.Elements().ToArray();
        Assert.IsTrue(cards.All(card => card.Name == expander.Name.Namespace + "SettingsCard"));
        Assert.IsTrue(cards.All(card => card.Attribute("Padding") is null));
        Assert.AreEqual("Settings_AppearancePage_SeparateThemes", (string?)cards[0].Attribute(XamlNamespace + "Uid"));
        Assert.AreEqual("ThemeAssignments", (string?)cards[1].Attribute(XamlNamespace + "Name"));
        var reset = cards.Single(card => (string?)card.Attribute(XamlNamespace + "Uid") == "Settings_AppearancePage_FollowWindows");
        Assert.AreEqual("{x:Bind SavedThemes.FollowWindowsCommand}", reset.Element(PresentationNamespace + "Button")?.Attribute("Command")?.Value);
        var grid = cards[2].Descendants(PresentationNamespace + "GridView").Single();
        Assert.IsNotNull(grid.Attribute("MaxHeight"));
        Assert.AreEqual("Horizontal", grid.Descendants(PresentationNamespace + "ItemsWrapGrid").Single().Attribute("Orientation")?.Value);
        Assert.AreEqual("False", grid.Attribute("SingleSelectionFollowsFocus")?.Value);
        Assert.IsTrue(expander.Descendants(PresentationNamespace + "TextBox").Any(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "CmdPal_ThemeGallery_Search"));
    }

    [TestMethod]
    [DataRow("AppearancePage.xaml", "ViewModel.Appearance")]
    [DataRow("DockSettingsPage.xaml", "ViewModel.DockAppearance")]
    public void BuiltInAppearanceGroupsBackgroundLinksAndKeepsColorModeIndependent(string file, string viewModel)
    {
        var page = XDocument.Load(GetThemeBuilderAsset(file));
        XNamespace settings = "using:Microsoft.CmdPal.UI.Settings";
        var group = page.Descendants().Single(element => (string?)element.Attribute(XamlNamespace + "Uid") == "Settings_AppearancePage_BuiltIn");
        Assert.AreEqual("SettingsExpander", group.Name.LocalName);
        Assert.IsNull(group.Attribute("IsExpanded"));
        Assert.AreEqual("backdrop", (string?)group.Attribute(settings + "SettingsPageTarget.Id"));
        var targets = group.DescendantsAndSelf().Attributes(settings + "SettingsPageTarget.Id").Select(attribute => attribute.Value).ToArray();
        CollectionAssert.AreEqual(BuiltInTargets, targets);

        var mode = page.Descendants().Single(element => (string?)element.Attribute(settings + "SettingsPageTarget.Id") == "theme");
        Assert.IsFalse(mode.Ancestors().Contains(group));
        StringAssert.Contains(mode.Descendants(PresentationNamespace + "ComboBox").Single().Attribute("SelectedIndex")!.Value, viewModel + ".ThemeIndex");
    }

    [TestMethod]
    public void DockOffersOneRouteToTheSharedThemeGallery()
    {
        var dock = XDocument.Load(GetThemeBuilderAsset("DockSettingsPage.xaml"));
        var link = dock.Descendants().Single(element => (string?)element.Attribute("AutomationProperties.AutomationId") == "CmdPal_DockSettingsPage_Themes");
        Assert.AreEqual("True", (string?)link.Attribute("IsClickEnabled"));
        Assert.IsNotNull(link.Attribute("Click"));
        Assert.IsFalse(dock.Descendants().Any(element => (string?)element.Attribute(XamlNamespace + "Name") == "ThemeTiles"));
    }

    [TestMethod]
    public void ThemeBuilderDirtyLabelUsesTextProperty()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var localizedElement = page.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Uid")?.Value == "Settings_ThemeBuilder_DirtyBadge");
        Assert.AreEqual(PresentationNamespace + "TextBlock", localizedElement.Name);

        var resources = XDocument.Load(GetThemeBuilderAsset("Resources.resw"));
        var names = resources.Descendants("data")
            .Select(element => element.Attribute("name")?.Value)
            .Where(name => name is not null)
            .ToList();
        Assert.IsTrue(names.Contains("Settings_ThemeBuilder_DirtyBadge.Text", StringComparer.Ordinal));
        Assert.IsFalse(names.Contains("Settings_ThemeBuilder_DirtyBadge.Value", StringComparer.Ordinal));
    }

    [TestMethod]
    public void ThemeBuilderExposesContourControlsWithoutNoopMetricControls()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var automationIds = page.Descendants()
            .Select(element => element.Attribute("AutomationProperties.AutomationId")?.Value)
            .Where(id => id is not null)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("CmdPal_ThemeBuilder_DockContour", automationIds);
        Assert.Contains("CmdPal_ThemeBuilder_DisplayEdgeBorder", automationIds);
        Assert.Contains("CmdPal_ThemeBuilder_DockEdgeCorners", automationIds);
        Assert.Contains("CmdPal_ThemeBuilder_DockOpenCorners", automationIds);
        Assert.DoesNotContain("CmdPal_ThemeBuilder_DockDensity", automationIds);
        Assert.DoesNotContain("CmdPal_ThemeBuilder_DockItemPadding", automationIds);
        Assert.DoesNotContain("CmdPal_ThemeBuilder_DockItemGap", automationIds);
    }

    [TestMethod]
    public void DockBuilderKeepsPathEditorCollapsedAndOffersEveryShape()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var mask = page.Descendants(PresentationNamespace + "TextBox")
            .Single(element => element.Attribute("AutomationProperties.AutomationId")?.Value == "CmdPal_ThemeBuilder_DockPath");
        var expander = mask.Ancestors(PresentationNamespace + "Expander").Single();
        Assert.AreNotEqual("True", expander.Attribute("IsExpanded")?.Value);
        Assert.AreEqual(ThemeDockPath.MaximumLength, (int)mask.Attribute("MaxLength")!);

        var shapes = page.Descendants(PresentationNamespace + "ComboBox")
            .Single(element => element.Attribute("AutomationProperties.AutomationId")?.Value == "CmdPal_ThemeBuilder_DockContour");
        var choices = shapes.Descendants(DockNamespace + "DockSurfaceDecoration")
            .Select(element => (ThemeDockContourPreset)(int)element.Attribute("ContourValue")!)
            .ToArray();
        CollectionAssert.AreEqual(Enum.GetValues<ThemeDockContourPreset>(), choices);
    }

    [TestMethod]
    public void DockCanvasMaterialAppliesOnlyToInheritingIslands()
    {
        var canvas = new ThemeSurfaceDefinition { Material = ThemeMaterialPreset.Acrylic, MaterialOpacity = 58 };
        var island = new ThemeSurfaceDefinition();
        Assert.AreSame(canvas, ThemeResourceCompiler.ResolveIslandMaterial(canvas, island));

        var explicitIsland = island with { Material = ThemeMaterialPreset.Transparent };
        Assert.AreSame(explicitIsland, ThemeResourceCompiler.ResolveIslandMaterial(canvas, explicitIsland));
    }

    [DataTestMethod]
    [DataRow(ThemeDockContourPreset.Tab, null, false)]
    [DataRow(ThemeDockContourPreset.EdgeIslandSCurve, null, false)]
    [DataRow(ThemeDockContourPreset.Capsule, null, true)]
    [DataRow(ThemeDockContourPreset.Rounded, null, true)]
    [DataRow(ThemeDockContourPreset.Inherit, "M 0 0 L 100 0 L 90 100 L 10 100 Z", false)]
    [DataRow(ThemeDockContourPreset.Inherit, "M 100 0 L 90 100 L 10 100 L 0 0 Z", false)]
    [DataRow(ThemeDockContourPreset.Inherit, "M 0 0 C 15 50 85 50 100 0 L 50 100 Z", true)]
    public void AutomaticBordersFollowTheEffectiveIslandShape(ThemeDockContourPreset contour, string? mask, bool expected)
    {
        var canvas = new ThemeDockAppearanceDefinition { Enabled = true };
        var island = new ThemeSurfaceDefinition { IslandGeometry = new ThemeDockGeometryDefinition { Contour = contour, CustomPath = mask } };
        var geometry = canvas.GetIslandGeometry(island);
        Assert.AreEqual(expected, ThemeResourceCompiler.ShowDisplayEdgeBorder(canvas, island, geometry));
        Assert.IsTrue(ThemeResourceCompiler.ShowDisplayEdgeBorder(canvas with { ShowDisplayEdgeBorder = true }, island, geometry));
        Assert.IsFalse(ThemeResourceCompiler.ShowDisplayEdgeBorder(canvas with { ShowDisplayEdgeBorder = false }, island, geometry));
        Assert.IsTrue(ThemeResourceCompiler.ShowDisplayEdgeBorder(canvas, island with { Edges = new ThemeEdgeDefinition() }, geometry));
    }

    [TestMethod]
    public void AttachedIslandsAndConnectingStripRemoveScreenInsets()
    {
        var dock = new ThemeDockAppearanceDefinition { Enabled = true, Contour = ThemeDockContourPreset.Rounded };
        Assert.IsFalse(ThemeResourceCompiler.IsEdgeAttached(dock));
        Assert.IsTrue(ThemeResourceCompiler.IsEdgeAttached(dock with { EdgeStripThickness = 3 }));
        Assert.IsTrue(ThemeResourceCompiler.IsEdgeAttached(dock with { Contour = ThemeDockContourPreset.Tab }));
        var start = dock.StartIsland with
        {
            IslandGeometry = new ThemeDockGeometryDefinition { Contour = ThemeDockContourPreset.EdgeIslandSCurve },
        };
        Assert.IsTrue(ThemeResourceCompiler.IsEdgeAttached(dock with { StartIsland = start }));
        Assert.IsFalse(ThemeResourceCompiler.IsEdgeAttached(dock with { Layout = ThemeDockLayoutPreset.FullWidth, StartIsland = start }));
    }

    [TestMethod]
    public void ThemeBuilderPropertiesUseCompactRowsWithExplicitValues()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var controls = page.Descendants()
            .Where(element => element.Attribute("AutomationProperties.AutomationId") is not null)
            .ToDictionary(
                element => element.Attribute("AutomationProperties.AutomationId")!.Value,
                element => element,
                StringComparer.Ordinal);
        var propertyRows = page.Descendants()
            .Where(element => element.Name.LocalName == "ThemeBuilderPropertyRow")
            .ToList();

        Assert.IsTrue(propertyRows.Count >= 15);
        Assert.IsNotEmpty(controls.Keys
            .Where(id => id == "CmdPal_ThemeBuilder_InspectorScroll"));
        var opacity = propertyRows.Single(row => row.Attribute(XamlNamespace + "Uid")?.Value == "Settings_ThemeBuilder_MaterialOpacity");
        Assert.IsNotNull(opacity.Element(PresentationNamespace + "NumberBox"));
        Assert.IsNotEmpty(controls.Keys
            .Where(id => id == "CmdPal_ThemeBuilder_IslandSpacing" &&
                controls[id].Name.LocalName == "NumberBox"));
        Assert.IsNotEmpty(controls.Keys
            .Where(id => id == "CmdPal_ThemeBuilder_DockItemBackgroundHex"));
        Assert.IsNotEmpty(controls.Keys
            .Where(id => id == "CmdPal_ThemeBuilder_DockItemHoverHex"));
        Assert.IsNotEmpty(controls.Keys
            .Where(id => id == "CmdPal_ThemeBuilder_DockItemPressedHex"));
        Assert.IsNotEmpty(controls.Keys
            .Where(id => id == "CmdPal_ThemeBuilder_DockItemBorderHex"));
        Assert.IsEmpty(page.Descendants()
            .Where(element => element.Name.LocalName == "SettingsCard" &&
                element.Ancestors()
                    .Any(ancestor => ancestor.Attribute("AutomationProperties.AutomationId")?.Value ==
                        "CmdPal_ThemeBuilder_InspectorScroll")));
    }

    [TestMethod]
    public void ThemeBuilderInspectorSeparatesMetadataTargetAndAppearance()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var controls = page.Descendants()
            .Where(element => element.Attribute("AutomationProperties.AutomationId") is not null)
            .ToDictionary(
                element => element.Attribute("AutomationProperties.AutomationId")!.Value,
                element => element,
                StringComparer.Ordinal);
        var groupHeadings = page.Descendants()
            .Select(element => element.Attribute(XamlNamespace + "Uid")?.Value)
            .Where(uid => uid is not null)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("Settings_ThemeBuilder_InspectorTheme", groupHeadings);
        Assert.Contains("Settings_ThemeBuilder_InspectorTarget", groupHeadings);
        Assert.AreEqual("Expander", controls["CmdPal_ThemeBuilder_AppearanceGroup"].Name.LocalName);
        Assert.AreEqual("Segmented", controls["CmdPal_ThemeBuilder_Surface"].Name.LocalName);
        Assert.AreEqual("Segmented", controls["CmdPal_ThemeBuilder_DockRegion"].Name.LocalName);
        var inspector = controls["CmdPal_ThemeBuilder_InspectorScroll"];
        foreach (var selector in new[] { "CmdPal_ThemeBuilder_Surface", "CmdPal_ThemeBuilder_DockRegion" })
        {
            Assert.IsFalse(controls[selector].Ancestors().Contains(inspector), $"{selector} must remain reachable while scrolling.");
        }

        Assert.AreEqual(
            "{x:Bind ViewModel.DockItemBorderThickness, Mode=TwoWay}",
            controls["CmdPal_ThemeBuilder_DockItemBorderThickness"].Attribute("SelectedIndex")?.Value);
    }

    [TestMethod]
    public void ThemeBuilderGroupsThePreviewAndToolbarInOneContentSizedCard()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        XElement Named(string name) => page.Descendants().Single(element => (string?)element.Attribute(XamlNamespace + "Name") == name);

        var card = Named("PreviewCard");
        var scroll = Named("PreviewScroll");
        Assert.AreEqual("Top", (string?)card.Attribute("VerticalAlignment"));
        Assert.AreSame(card, Named("ThemeToolbar").Parent);
        Assert.AreSame(card, scroll.Parent);
        Assert.AreSame(scroll, Named("PreviewHost").Parent);
        Assert.AreEqual("Auto", (string?)scroll.Attribute("VerticalScrollBarVisibility"));

        var preview = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPreviewHost.xaml"));
        foreach (var name in new[] { "PaletteSection", "DockSection", "FlyoutSection" })
        {
            var section = preview.Descendants().Single(element => (string?)element.Attribute(XamlNamespace + "Name") == name);
            Assert.IsNull(section.Attribute("BorderThickness"), $"{name} should share the outer card outline.");
            Assert.IsNull(section.Attribute("CornerRadius"), $"{name} should meet the toolbar flush.");
        }
    }

    [TestMethod]
    public void ThemeBuilderKeepsThemeActionsInThePreviewToolbarAndDeletionInItsMenu()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var toolbar = page.Descendants().Single(element => (string?)element.Attribute(XamlNamespace + "Name") == "ThemeToolbar");
        XElement Control(string name) => toolbar.Descendants()
            .Single(element => (string?)element.Attribute("AutomationProperties.AutomationId") == "CmdPal_ThemeBuilder_" + name);

        var title = Control("Rename").Descendants(PresentationNamespace + "TextBlock").Single();
        Assert.AreEqual("NoWrap", (string?)title.Attribute("TextWrapping"));
        Assert.AreEqual("CharacterEllipsis", (string?)title.Attribute("TextTrimming"));
        Assert.AreEqual("MenuFlyoutItem", Control("Delete").Name.LocalName);
        Assert.IsTrue(Control("Delete").Ancestors().Contains(Control("PackageMenu")));
        Assert.AreEqual("{x:Bind ViewModel.CanDuplicateTheme, Mode=OneWay}", (string?)Control("Duplicate").Attribute("IsEnabled"));
        foreach (var id in new[] { "New", "NewWindows98", "Import" })
        {
            Assert.AreEqual("{x:Bind ViewModel.CanAddTheme, Mode=OneWay}", (string?)Control(id).Attribute("IsEnabled"));
        }
    }

    [TestMethod]
    public void ThemeBuilderShowsDraftActionsOnlyWhileEditingAndKeepsApplyAvailable()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var controls = page.Descendants()
            .Where(element => element.Attribute("AutomationProperties.AutomationId") is not null)
            .ToDictionary(element => (string)element.Attribute("AutomationProperties.AutomationId")!, StringComparer.Ordinal);
        var draft = page.Descendants().Single(element => (string?)element.Attribute(XamlNamespace + "Name") == "DraftActions");
        Assert.AreEqual("{x:Bind ViewModel.IsDirty, Mode=OneWay}", (string?)draft.Attribute("Visibility"));
        foreach (var id in new[] { "Save", "Cancel", "ApplyAfterSave" })
        {
            Assert.IsTrue(controls["CmdPal_ThemeBuilder_" + id].Ancestors().Contains(draft));
        }

        var apply = controls["CmdPal_ThemeBuilder_Apply"];
        Assert.IsFalse(apply.Ancestors().Contains(draft));
        Assert.AreEqual("{x:Bind ViewModel.CanApply, Mode=OneWay}", (string?)apply.Attribute("Visibility"));
        Assert.AreEqual("{x:Bind ViewModel.IsStatusError, Mode=OneWay}", (string?)controls["CmdPal_ThemeBuilder_WriteError"].Attribute("IsOpen"));
        Assert.IsFalse(controls.ContainsKey("CmdPal_ThemeBuilder_UseBuiltIn"));
        Assert.IsFalse(controls.ContainsKey("CmdPal_ThemeBuilder_ActiveTheme"));
        Assert.IsTrue(controls["CmdPal_ThemeBuilder_List"].Descendants().Any(element =>
            (string?)element.Attribute(XamlNamespace + "Name") == "ThemeUsage"));
    }

    [TestMethod]
    public void ThemeBuilderMovesSaveGuidanceOutOfTheWorkspace()
    {
        var resources = XDocument.Load(GetThemeBuilderAsset("Resources.resw"));
        var keys = resources.Descendants("data").Select(element => (string?)element.Attribute("name")).ToHashSet(StringComparer.Ordinal);
        Assert.IsTrue(keys.Contains("Settings_ThemeBuilder_Save.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip"));
        Assert.IsFalse(keys.Contains("Settings_ThemeBuilder_DraftHint.Text"));
        var preview = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPreviewHost.xaml"));
        Assert.IsFalse(preview.Descendants().Any(element =>
            (string?)element.Attribute(XamlNamespace + "Name") is "MainLayoutCaption" or "DockPreviewHint" ||
            (string?)element.Attribute(XamlNamespace + "Uid") == "Settings_ThemeBuilder_PreviewFlyout_Caption"));
    }

    [TestMethod]
    public void ThemeBuilderSaveShortcutUsesTheSameGuardAsTheButton()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var shortcut = page.Descendants(PresentationNamespace + "KeyboardAccelerator")
            .Single(element => element.Attribute("Key")?.Value == "S" && element.Attribute("Modifiers")?.Value == "Control");
        var save = shortcut.Ancestors(PresentationNamespace + "Button").Single();
        Assert.AreEqual("CmdPal_ThemeBuilder_Save", save.Attribute("AutomationProperties.AutomationId")?.Value);
        Assert.AreEqual("{x:Bind ViewModel.CanSave, Mode=OneWay}", save.Attribute("IsEnabled")?.Value);
        Assert.IsNull(shortcut.Attribute("Invoked"));
    }

    [TestMethod]
    public void PalettePreviewKeepsTheCommandIconAndProvidesAGlyphForMissingCommands()
    {
        var commandIcon = new IconInfoViewModel(null);
        var item = new ThemeBuilderPalettePreviewItem("Search apps", string.Empty, "\uE721", icon: commandIcon);
        Assert.AreSame(commandIcon, item.Icon);

        var sample = new ThemeBuilderPalettePreviewItem("Search apps", string.Empty, "\uE721");
        Assert.AreEqual(sample.Glyph, sample.Icon.Light.Icon);
        Assert.AreEqual(sample.Glyph, sample.Icon.Dark.Icon);
    }

    [TestMethod]
    public void TypographyPreviewShowsATemporarySubtitleOnlyWhenTheProviderHasNone()
    {
        var command = new ThemeBuilderPalettePreviewItem("Search apps", "Installed apps", "\uE721");
        command.SetSampleSubtitle("Sample subtitle");
        Assert.AreEqual("Installed apps", command.Subtitle);

        var sample = new ThemeBuilderPalettePreviewItem("Search apps", string.Empty, "\uE721");
        var changes = new List<string?>();
        sample.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        sample.SetSampleSubtitle("Sample subtitle");
        Assert.AreEqual("Sample subtitle", sample.Subtitle);
        sample.SetSampleSubtitle(null);
        Assert.AreEqual(string.Empty, sample.Subtitle);
        CollectionAssert.AreEqual(new[] { nameof(sample.Subtitle), nameof(sample.Subtitle) }, changes);
    }

    [TestMethod]
    public void PreviewScenariosUseLocalizedLabelsAndRealisticSampleLengths()
    {
        var resources = XDocument.Load(GetThemeBuilderAsset("Resources.resw")).Descendants("data")
            .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")!.Value, StringComparer.Ordinal);
        var labels = Enum.GetValues<ThemePreviewScenario>().Select(s => resources[ThemePreviewSamples.LabelKey(s)]).ToArray();
        Assert.AreEqual(labels.Length, labels.Distinct(StringComparer.Ordinal).Count());
        var longText = ThemePreviewSamples.LongText(key => resources[key]);
        Assert.IsTrue(longText.Any(row => row.Title.Length > 70 && row.HasShortcut));
        Assert.IsTrue(longText.Any(row => row.Title.Length < 25 && row.Subtitle.Length > 80));
        foreach (var item in ThemePreviewSamples.SemanticIcons(key => resources[key]).Concat(longText))
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(item.Title));
            Assert.IsFalse(string.IsNullOrWhiteSpace(item.Subtitle));
        }
    }

    [TestMethod]
    public void SemanticPreviewExercisesAllRolesAndGeneratedIcons()
    {
        var items = ThemePreviewSamples.SemanticIcons(key => key);
        foreach (var role in Enum.GetValues<ThemeSemanticRole>())
        {
            var item = items.Single(row => row.Subtitle == $"Settings_ThemeBuilder_Semantic{role}");
            var key = item.Icon.Light.Icon;
            Assert.AreEqual(role, SvgIconProtocol.GetSemanticAccent(key, out _, out _));
            Assert.IsTrue(SvgIconProtocol.TryCreateSvg(key, Microsoft.UI.Xaml.ElementTheme.Light, out _));
            Assert.IsTrue(SvgIconProtocol.TryCreateSvg(item.Icon.Dark.Icon, Microsoft.UI.Xaml.ElementTheme.Dark, out _));
        }

        Assert.IsTrue(items.Any(row => GeneratedIconProtocol.Classify(row.Icon.Light.Icon) == GeneratedIconProtocol.Kind.Initials));
        Assert.IsTrue(items.Any(row => GeneratedIconProtocol.Classify(row.Icon.Light.Icon) == GeneratedIconProtocol.Kind.Swatch));
        Assert.IsTrue(items.All(row => SemanticIconColor.CanOverride(row.Icon.Light.Icon) && row.Glyph.Length == 1));
    }

    [TestMethod]
    public void ExplicitScenariosTakePrecedenceOverAutomaticSwatchPreviews()
    {
        const ThemeSemanticRole Editing = ThemeSemanticRole.Error;
        Assert.AreEqual(Editing, ThemePreviewSamples.Status(ThemePreviewScenario.Results, Editing));
        Assert.IsNull(ThemePreviewSamples.Status(ThemePreviewScenario.Results));
        Assert.IsNull(ThemePreviewSamples.Status(ThemePreviewScenario.SemanticIcons, Editing));
        Assert.IsNull(ThemePreviewSamples.Status(ThemePreviewScenario.Grid, Editing));
        Assert.IsNull(ThemePreviewSamples.Status(ThemePreviewScenario.Empty, Editing));
        Assert.IsNull(ThemePreviewSamples.Status(ThemePreviewScenario.LongText, Editing));
        Assert.AreEqual(ThemeSemanticRole.Info, ThemePreviewSamples.Status(ThemePreviewScenario.Info, Editing));
        Assert.AreEqual(ThemeSemanticRole.Success, ThemePreviewSamples.Status(ThemePreviewScenario.Success, Editing));
        Assert.AreEqual(ThemeSemanticRole.Warning, ThemePreviewSamples.Status(ThemePreviewScenario.Warning, Editing));
        Assert.AreEqual(ThemeSemanticRole.Error, ThemePreviewSamples.Status(ThemePreviewScenario.Error));
    }

    [TestMethod]
    public void PreviewStatusReservesSpaceBelowBothResultsAndDetails()
    {
        var preview = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPreviewHost.xaml"));
        var status = preview.Descendants().Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "StatusPreviewBacking");
        var rows = status.Parent!.Element(PresentationNamespace + "Grid.RowDefinitions")!.Elements().ToArray();
        Assert.AreEqual("2", status.Attribute("Grid.Row")?.Value);
        Assert.AreEqual("2", status.Attribute("Grid.ColumnSpan")?.Value);
        Assert.AreEqual("Auto", rows[2].Attribute("Height")?.Value);
        Assert.AreEqual("*", rows[1].Attribute("Height")?.Value);
    }

    [TestMethod]
    public void ThemeBuilderPreviewUsesRuntimeSurfaceControls()
    {
        var preview = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPreviewHost.xaml"));

        Assert.IsNotEmpty(preview.Descendants(CmdPalControlsNamespace + "CmdPalMainControl"));
        Assert.IsNotEmpty(preview.Descendants(DockNamespace + "DockContentControl"));
        Assert.IsNotEmpty(preview.Descendants(DockNamespace + "DockItemControl"));
        Assert.IsEmpty(preview.Descendants(WinUiControlsNamespace + "SystemBackdropElement"));

        var desktopViewport = preview.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "DesktopPreviewViewport");
        Assert.AreEqual("ScrollViewer", desktopViewport.Name.LocalName);
        Assert.AreEqual("Auto", desktopViewport.Attribute("HorizontalScrollBarVisibility")?.Value);
        Assert.AreEqual("1", desktopViewport.Attribute("MaxZoomFactor")?.Value);
        var actualSize = preview.Descendants(PresentationNamespace + "ToggleButton")
            .Single(element => element.Attribute("AutomationProperties.AutomationId")?.Value == "CmdPal_ThemeBuilder_ActualSize");
        Assert.IsFalse(actualSize.Ancestors().Contains(desktopViewport));
        Assert.IsEmpty(preview.Descendants().Where(element => element.Name.LocalName == "Viewbox"));

        var desktopCanvas = preview.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "DesktopPreviewCanvas");
        Assert.AreEqual("800", desktopCanvas.Attribute("Width")?.Value);
        Assert.AreEqual("520", desktopCanvas.Attribute("Height")?.Value);

        var mainPalette = preview.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "MainPalettePreview");
        Assert.AreEqual("800", mainPalette.Attribute("Width")?.Value);

        Assert.IsEmpty(mainPalette.Elements()
            .Where(element => element.Name.LocalName == "CmdPalMainControl.BackgroundLayer"));

        var paletteResults = preview.Descendants()
            .Single(element => element.Attribute("AutomationProperties.AutomationId")?.Value ==
                "CmdPal_ThemeBuilder_PaletteResults");
        Assert.AreEqual("ListView", paletteResults.Name.LocalName);
        Assert.AreEqual(
            "{StaticResource PalettePreviewItemTemplate}",
            paletteResults.Attribute("ItemTemplate")?.Value);
        Assert.AreEqual("Transparent", paletteResults.Attribute("Background")?.Value);
        Assert.AreEqual("0", paletteResults.Attribute("BorderThickness")?.Value);

        var paletteTemplate = preview.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Key")?.Value == "PalettePreviewItemTemplate");
        var details = preview.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "MainDetailsPreview");
        var selectedItem = details.Descendants(PresentationNamespace + "ContentControl").Single();
        Assert.AreEqual(
            "{x:Bind local:ThemeBuilderPreviewHost.SelectedPreviewItem(PalettePreviewGrid.Visibility, PalettePreviewGrid.SelectedItem, PalettePreviewResults.SelectedItem), Mode=OneWay}",
            selectedItem.Attribute("Content")?.Value);
        var grid = preview.Descendants(PresentationNamespace + "GridView")
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "PalettePreviewGrid");
        Assert.AreEqual("{x:Bind PalettePreviewItems}", grid.Attribute("ItemsSource")?.Value);
        Assert.AreEqual("{StaticResource PreviewGridItemTemplate}", grid.Attribute("ItemTemplate")?.Value);

        var quickAccessPreview = preview.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "MainQuickAccessPreview");
        var quickAccessRepeater = quickAccessPreview.Descendants()
            .Single(element => element.Name.LocalName == "ItemsRepeater");
        Assert.AreEqual("{x:Bind QuickAccessPreviewItems, Mode=OneTime}", quickAccessRepeater.Attribute("ItemsSource")?.Value);

        var detailsTemplate = preview.Descendants(PresentationNamespace + "DataTemplate")
            .Single(element => element.Attribute(XamlNamespace + "Key")?.Value == "PreviewDetailsTemplate");
        Assert.AreEqual("{StaticResource PreviewDetailsTemplate}", selectedItem.Attribute("ContentTemplate")?.Value);
        var flyoutDetails = preview.Descendants(PresentationNamespace + "ContentControl")
            .Single(element => element.Attribute("Content")?.Value == "{x:Bind FlyoutPreviewResults.SelectedItem, Mode=OneWay}");
        Assert.AreEqual("{StaticResource PreviewDetailsTemplate}", flyoutDetails.Attribute("ContentTemplate")?.Value);
        foreach (var (container, size) in new[] { (paletteTemplate, 20), (detailsTemplate, 64), (quickAccessRepeater, 20) })
        {
            var icon = container.Descendants(CmdPalControlsNamespace + "IconBox").Single();
            Assert.AreEqual("{x:Bind Icon, Mode=OneTime}", icon.Attribute("SourceKey")?.Value);
            Assert.IsNull(icon.Attribute("Source"), "Rebinding a placeholder directly can overwrite a resolved command icon.");
            Assert.AreEqual("{x:Bind PlaceholderSource, Mode=OneTime}", icon.Attribute("FallbackSource")?.Value);
            Assert.AreEqual($"{{x:Bind helpers:IconProvider.SourceRequested{size}}}", icon.Attribute("SourceRequested")?.Value);
        }

        foreach (var overlayName in new[] { "MainSearchBoxPreview", "MainFilterPreview" })
        {
            var overlay = preview.Descendants()
                .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == overlayName);
            Assert.IsNull(overlay.Attribute("Background"), "Preview controls should use the same style as the live controls.");
        }

        var search = preview.Descendants().Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "MainSearchBoxPreview");
        Assert.AreEqual("{StaticResource SearchTextBoxStyle}", search.Attribute("Style")?.Value);
        var searchStyle = XDocument.Load(GetTestAsset("TextBox.xaml")).Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Key")?.Value == "SearchTextBoxStyle");
        var background = searchStyle.Elements().Single(setter => setter.Attribute("Property")?.Value == "Background");
        Assert.AreEqual("{ThemeResource CmdPal.MainShell.SearchBackgroundBrush}", background.Attribute("Value")?.Value);
        var defaultBrush = XDocument.Load(GetTestAsset("Theme.Surface.xaml")).Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Key")?.Value == "CmdPal.MainShell.SearchBackgroundBrush");
        Assert.AreEqual("Transparent", defaultBrush.Attribute("Color")?.Value);

        var dockItem = preview.Descendants()
            .Single(element => element.Name == DockNamespace + "DockItemControl");
        Assert.AreEqual("{x:Bind LabelWidthConstraints, Mode=OneTime}", dockItem.Attribute("LabelWidthConstraints")?.Value);
        Assert.AreEqual("{x:Bind Tooltip, Mode=OneTime}", dockItem.Attribute("ToolTip")?.Value);
        Assert.AreEqual("{x:Bind UseTabularDigits}", dockItem.Attribute("UseTabularDigits")?.Value);
        Assert.AreEqual("{x:Bind UseTrailingLabelAlignment}", dockItem.Attribute("UseTrailingLabelAlignment")?.Value);

        var dockItemIcon = dockItem.Descendants()
            .Single(element => element.Name.LocalName == "IconBox");
        Assert.AreEqual("{x:Bind Icon, Mode=OneTime}", dockItemIcon.Attribute("SourceKey")?.Value);
        Assert.AreEqual("{x:Bind PlaceholderSource, Mode=OneTime}", dockItemIcon.Attribute("Source")?.Value);
        Assert.AreEqual("{x:Bind PlaceholderSource, Mode=OneTime}", dockItemIcon.Attribute("FallbackSource")?.Value);
        Assert.AreEqual("{x:Bind helpers:IconProvider.SourceRequested16}", dockItemIcon.Attribute("SourceRequested")?.Value);

        var dockFrame = preview.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "DockPreviewFrame");
        Assert.IsNull(dockFrame.Attribute("Height"));
        Assert.IsNull(dockFrame.Attribute("MinHeight"));
        Assert.IsFalse(desktopViewport.Descendants().Contains(dockFrame));

        var dockOverview = preview.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "DockPreviewOverviewCanvas");
        Assert.IsTrue(dockFrame.Ancestors().Contains(dockOverview));
        Assert.IsEmpty(dockOverview.Ancestors()
            .Where(element => element.Name.LocalName == "Viewbox"));
        Assert.AreEqual(
            "CmdPal_ThemeBuilder_DockOverviewCanvas",
            dockOverview.Attribute("AutomationProperties.AutomationId")?.Value);
        Assert.IsNotEmpty(preview.Descendants()
            .Where(element => element.Attribute("AutomationProperties.AutomationId")?.Value == "CmdPal_ThemeBuilder_DockOverview"));

        var dockRepeaters = preview.Descendants()
            .Where(element => element.Name.LocalName == "ItemsRepeater")
            .Select(element => element.Attribute(XamlNamespace + "Name")?.Value)
            .Where(value => value is not null)
            .ToList();
        Assert.Contains("StartPreviewRepeater", dockRepeaters);
        Assert.Contains("CenterPreviewRepeater", dockRepeaters);
        Assert.Contains("EndPreviewRepeater", dockRepeaters);
        Assert.IsNotEmpty(preview.Descendants()
            .Where(element => element.Attribute("AutomationProperties.AutomationId")?.Value == "CmdPal_ThemeBuilder_DockSnapshot"));

        var wallpaper = preview.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "PreviewWallpaperImage");
        Assert.AreEqual("UniformToFill", wallpaper.Attribute("Stretch")?.Value);
        var desktopWorkspace = preview.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "DesktopPreviewWorkspace");
        Assert.AreEqual("Grid", desktopWorkspace.Name.LocalName);
        Assert.IsTrue(wallpaper.Parent == desktopWorkspace);
        Assert.IsTrue(desktopViewport.Parent == desktopWorkspace);
        Assert.IsFalse(desktopCanvas.Descendants().Contains(wallpaper));
        var dockWallpaper = preview.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "DockPreviewWallpaperImage");
        Assert.AreEqual("UniformToFill", dockWallpaper.Attribute("Stretch")?.Value);
        var page = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var refresh = page.Descendants()
            .Single(element => element.Attribute("AutomationProperties.AutomationId")?.Value == "CmdPal_ThemeBuilder_WallpaperRefresh");
        Assert.IsFalse(refresh.Ancestors().Any(element => element.Name.LocalName == "ScrollViewer"));

        var dockFlyoutTitles = preview.Descendants()
            .Where(element => element.Attribute(XamlNamespace + "Uid")?.Value == "Settings_ThemeBuilder_PreviewFlyout_Title")
            .ToArray();
        Assert.HasCount(2, dockFlyoutTitles);
        foreach (var region in new[] { "TopBar", "CommandBar" })
        {
            var panel = preview.Descendants().Single(element =>
                element.Attribute("Style")?.Value == $"{{ThemeResource CmdPal.Dock.Flyout.{region}SurfaceStyle}}");
            Assert.AreEqual(1, panel.Descendants().Count(dockFlyoutTitles.Contains));
        }
    }

    [DataTestMethod]
    [DataRow(DockSide.Top, 0, 0, 0, 2)]
    [DataRow(DockSide.Bottom, 0, 2, 0, 0)]
    [DataRow(DockSide.Left, 0, 0, 2, 0)]
    [DataRow(DockSide.Right, 2, 0, 0, 0)]
    public void DockBorderFacesWorkspaceUnlessEdgesAreCustomized(DockSide side, int left, int top, int right, int bottom)
    {
        var surface = new ThemeSurfaceDefinition { BorderThickness = 2 };
        var border = ThemeResourceCompiler.GetDockBorderThickness(surface, side);
        Assert.AreEqual(new Microsoft.UI.Xaml.Thickness(left, top, right, bottom), border);

        var custom = surface with { Edges = new ThemeEdgeDefinition { Left = 1, Top = 2, Right = 3, Bottom = 4 } };
        Assert.AreEqual(new Microsoft.UI.Xaml.Thickness(1, 2, 3, 4), ThemeResourceCompiler.GetDockBorderThickness(custom, side));
    }

    [TestMethod]
    public void CompiledDockItemsApplyEveryPersistedMetric()
    {
        var metrics = ThemeResourceCompiler.GetDockItemMetrics(new ThemeDockItemDefinition
        {
            BorderThickness = 3,
            HorizontalPadding = 11,
            IconLabelSpacing = 7,
        });

        Assert.AreEqual(3d, metrics.BorderThickness);
        Assert.AreEqual(11d, metrics.HorizontalPadding);
        Assert.AreEqual(7d, metrics.IconLabelSpacing);
    }

    [TestMethod]
    [DataRow("#FF123456", 100, 1f)]
    [DataRow("#80123456", 50, 64f / 255)]
    [DataRow("#FF123456", 0, 0f)]
    public void AcrylicUsesConfiguredTintAndAppliesAlphaOnce(string backgroundColor, int opacity, float strength)
    {
        var surface = new ThemeSurfaceDefinition
        {
            Material = ThemeMaterialPreset.Acrylic,
            BackgroundColor = backgroundColor,
            MaterialOpacity = opacity,
        };
        var inherited = new BackdropParameters(default, default, 1, 1, BackdropStyle.Clear);
        var palette = ThemeMaterialResolver.Resolve(surface, inherited);
        var dock = ThemeMaterialResolver.ResolveDock(
            surface,
            new ThemeDockAppearanceDefinition { Enabled = true, Layout = ThemeDockLayoutPreset.FullWidth },
            inherited);

        Assert.IsTrue(palette.IsExplicit);
        Assert.AreEqual(palette, dock);
        Assert.AreEqual(BackdropStyle.Acrylic, palette.Backdrop.Style);
        Assert.AreEqual(Color.FromArgb(255, 0x12, 0x34, 0x56), palette.Backdrop.TintColor);
        Assert.AreEqual(palette.Backdrop.TintColor, palette.Backdrop.FallbackColor);
        var acrylic = BackdropStyles.Get(BackdropStyle.Acrylic);
        Assert.AreEqual(acrylic.BaseTintOpacity * strength, palette.Backdrop.EffectiveOpacity, 0.00001f);
        Assert.AreEqual(acrylic.BaseLuminosityOpacity * strength, palette.Backdrop.EffectiveLuminosityOpacity, 0.00001f);
        Assert.IsTrue(palette.Backdrop.EffectiveOpacity < 1f);
    }

    [TestMethod]
    public void InheritedBackdropUsesTheDraftModeAndPresetWithEachSurfacesOwnSettings()
    {
        var accent = Color.FromArgb(255, 40, 100, 240);
        var tint = Color.FromArgb(255, 210, 80, 120);
        var settings = new SettingsModel
        {
            Theme = UserTheme.Dark,
            ColorizationMode = ColorizationMode.WindowsAccentColor,
            CustomThemeColorIntensity = 80,
            BackdropOpacity = 40,
            BackdropStyle = BackdropStyle.AcrylicThin,
            DockSettings = new DockSettings
            {
                Theme = UserTheme.Light,
                ColorizationMode = ColorizationMode.CustomColor,
                CustomThemeColor = tint,
                CustomThemeColorIntensity = 65,
            },
        };

        var palette = ThemeContext.ForPalette(settings, Microsoft.UI.Xaml.ElementTheme.Light, new ThemeSurfaceStyle(), accent);
        var dock = ThemeContext.ForDock(settings.DockSettings, Microsoft.UI.Xaml.ElementTheme.Dark, new ThemeSurfaceStyle { BasePreset = ThemeBasePreset.Colorful }, accent);

        Assert.AreEqual(Microsoft.UI.Xaml.ElementTheme.Light, palette.Theme);
        Assert.IsFalse(palette.UseColorful);
        Assert.AreEqual(0.4f, palette.BackdropOpacity);
        Assert.AreEqual(BackdropStyle.AcrylicThin, palette.BackdropStyle);
        Assert.AreEqual(accent, palette.Tint);
        Assert.AreEqual(80, palette.ColorIntensity);
        Assert.AreEqual(Microsoft.UI.Xaml.ElementTheme.Dark, dock.Theme);
        Assert.IsTrue(dock.UseColorful);
        Assert.AreEqual(BackdropStyle.Acrylic, dock.BackdropStyle);
        Assert.AreEqual(tint, dock.Tint);
        Assert.AreEqual(65, dock.ColorIntensity);

        var builtIn = new ThemeSurfaceStyle { BuiltIn = true };
        Assert.IsTrue(ThemeContext.ForPalette(settings, palette.Theme, builtIn, accent).UseColorful);
        var mica = ThemeContext.ForDock(settings.DockSettings with { Backdrop = DockBackdrop.Mica }, dock.Theme, builtIn, accent);
        Assert.IsFalse(mica.UseColorful);
        Assert.AreEqual(0, mica.ColorIntensity);
    }

    [TestMethod]
    public void RuntimeBackdropFallbackRespectsSolidOpacityAndOpaqueAcrylicFallback()
    {
        var acrylic = new BackdropParameters(
            Color.FromArgb(255, 0, 99, 177),
            Color.FromArgb(255, 0, 99, 177),
            0.78f,
            0.7f);
        Assert.AreEqual(
            acrylic.FallbackColor,
            ThemeMaterialResolver.GetBackdropFallbackColor(acrylic, BackdropControllerKind.Acrylic));

        var solid = acrylic with { TintColor = Color.FromArgb(255, 1, 2, 3) };
        Assert.AreEqual(
            Color.FromArgb(198, 1, 2, 3),
            ThemeMaterialResolver.GetBackdropFallbackColor(solid, BackdropControllerKind.Solid));
    }

    [TestMethod]
    public void EmbeddedPreviewResolvesSolidColorWithMaterialOpacity()
    {
        var surface = new ThemeSurfaceDefinition
        {
            Material = ThemeMaterialPreset.Solid,
            BackgroundColor = "#FFFF4343",
            MaterialOpacity = 78,
        };

        Assert.AreEqual(
            Color.FromArgb(198, 255, 67, 67),
            ThemeMaterialResolver.GetPreviewSurfaceColor(surface));
    }

    [TestMethod]
    [DataRow(ThemeMaterialPreset.Acrylic, "#E60099BC", 78, false)]
    [DataRow(ThemeMaterialPreset.Solid, "#FF202020", 100, false)]
    [DataRow(ThemeMaterialPreset.Solid, "#FFF5F5F5", 100, true)]
    public void PaletteTextContrastsWithTheCustomSurface(ThemeMaterialPreset material, string color, int opacity, bool isDark)
    {
        var surface = new ThemeBackgroundDefinition { Material = material, BackgroundColor = color, MaterialOpacity = opacity };
        var expected = isDark ? Color.FromArgb(255, 0, 0, 0) : Color.FromArgb(255, 255, 255, 255);

        Assert.AreEqual(expected, ThemeMaterialResolver.GetPaletteTextColor(surface, null, isDark));
    }

    [TestMethod]
    [DataRow(false, "#FFFFFFFF")]
    [DataRow(true, "#FF202020")]
    public void PaletteTextKeepsNativeBrushesWhenTheSurfaceMatchesTheModeOrIsUnset(bool isDark, string color)
    {
        var solid = new ThemeBackgroundDefinition { Material = ThemeMaterialPreset.Solid, BackgroundColor = color };
        var transparent = new ThemeBackgroundDefinition { Material = ThemeMaterialPreset.Transparent };
        var inherited = new ThemeBackgroundDefinition { Material = ThemeMaterialPreset.Inherit };

        Assert.AreEqual((byte)0, ThemeMaterialResolver.GetPaletteTextColor(solid, null, isDark).A);
        Assert.AreEqual((byte)0, ThemeMaterialResolver.GetPaletteTextColor(transparent, null, isDark).A);
        Assert.AreEqual((byte)0, ThemeMaterialResolver.GetPaletteTextColor(inherited, null, isDark).A);
        Assert.AreEqual((byte)0, ThemeMaterialResolver.GetPaletteTextColor(null, null, isDark).A);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FilterContrastUsesItsOwnMaterialAndDefersToWinUIWhenUnset(bool dark)
    {
        var brushes = new ThemeBrushResolver(ThemeBasePreset.Normal, dark, isEmbeddedPreview: true);
        var black = Color.FromArgb(255, 0, 0, 0);
        var white = Color.FromArgb(255, 255, 255, 255);
        var fill = new ThemeBackgroundDefinition { Material = ThemeMaterialPreset.Solid, BackgroundColor = "#FFFFFFFF" };
        Assert.AreEqual(black, ThemeMaterialResolver.GetFilterTextColor(fill, black, dark, brushes));
        Assert.AreEqual(white, ThemeMaterialResolver.GetFilterTextColor(fill with { BackgroundColor = "#FF152535" }, white, dark, brushes));
        Assert.AreEqual(white, ThemeMaterialResolver.GetFilterTextColor(fill with { Material = ThemeMaterialPreset.Transparent }, black, dark, brushes));
        Assert.AreEqual(default(Color), ThemeMaterialResolver.GetFilterTextColor(null, black, dark, brushes));
        Assert.AreEqual(default(Color), ThemeMaterialResolver.GetFilterTextColor(fill with { Material = ThemeMaterialPreset.Inherit }, black, dark, brushes));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PaletteForegroundAppliesToPanelsUnlessOverridden(bool classic)
    {
        var variant = new ThemeVariantDefinition
        {
            MainShell = new ThemeSurfaceDefinition { ForegroundColor = "#FFE0F123" },
            ResultsBackground = new ThemeBackgroundDefinition { ForegroundColor = "#CC1278F0" },
            CommandBarBackground = new ThemeBackgroundDefinition { ForegroundColor = "#FF008080" },
        };
        var style = new ThemeSurfaceStyle { ClassicControls = classic };
        var brushes = new ThemeBrushResolver(style.BasePreset, isDark: false, isEmbeddedPreview: true);
        var colors = ThemeMaterialResolver.GetPaletteTextColors(variant, style, isDark: false, brushes);

        Assert.AreEqual(Color.FromArgb(255, 224, 241, 35), colors.TopBar);
        Assert.AreEqual(colors.TopBar, colors.Details);
        Assert.AreEqual(Color.FromArgb(204, 18, 120, 240), colors.Content);
        Assert.AreEqual(Color.FromArgb(255, 0, 128, 128), colors.CommandBar);
        Assert.AreEqual(default(ThemePaletteTextColors), ThemeMaterialResolver.GetPaletteTextColors(variant, style with { BuiltIn = true }, isDark: false, brushes));
    }

    [TestMethod]
    public void FilterForegroundDoesNotRequireCustomMaterial()
    {
        var brushes = new ThemeBrushResolver(ThemeBasePreset.Normal, isDark: false, isEmbeddedPreview: true);
        var variant = new ThemeVariantDefinition
        {
            FilterButtonBackground = new ThemeBackgroundDefinition { ForegroundColor = "#FF8251AA" },
            FilterPopupBackground = new ThemeBackgroundDefinition { ForegroundColor = "#FF014A05" },
        };
        var filters = ThemeMaterialResolver.ResolveFilters(variant, isDark: false, brushes);
        Assert.AreEqual(Color.FromArgb(255, 130, 81, 170), filters.Button.Foreground);
        Assert.AreEqual(Color.FromArgb(255, 1, 74, 5), filters.Popup.Foreground);
        Assert.IsNull(filters.Button.Background);
        Assert.IsNull(filters.Popup.Background);
    }

    [TestMethod]
    public void ContrastWarningAccountsForForegroundOpacityAndInheritedPanelFill()
    {
        var brushes = new ThemeBrushResolver(ThemeBasePreset.Normal, isDark: true, isEmbeddedPreview: true);
        var parent = new ThemeSurfaceDefinition { BackgroundColor = "#FF000000", Material = ThemeMaterialPreset.Solid };
        var foreground = new ThemeBackgroundDefinition { ForegroundColor = "#FFFFFFFF" };
        Assert.IsFalse(ThemeMaterialResolver.HasLowContrast(foreground, parent, true, brushes));
        Assert.IsTrue(ThemeMaterialResolver.HasLowContrast(foreground with { ForegroundColor = "#40FFFFFF" }, parent, true, brushes));
        Assert.IsTrue(ThemeMaterialResolver.HasLowContrast(foreground with { Material = ThemeMaterialPreset.Solid, BackgroundColor = "#FFF0F0F0" }, parent, true, brushes));
        Assert.IsFalse(ThemeMaterialResolver.HasLowContrast(new ThemeBackgroundDefinition(), parent, true, brushes));
    }

    [TestMethod]
    public void PaletteTextSeparatesLightPanelsFromDarkResultsAndPreservesClassicColors()
    {
        var light = new ThemeBackgroundDefinition { Material = ThemeMaterialPreset.Solid, BackgroundColor = "#FFF0F0FA" };
        var variant = new ThemeVariantDefinition
        {
            MainShell = new ThemeSurfaceDefinition { Material = ThemeMaterialPreset.Acrylic, BackgroundColor = "#E60099BC", MaterialOpacity = 78 },
            CommandBarBackground = light,
            DetailsBackground = light,
        };
        var style = new ThemeSurfaceStyle();
        var brushes = new ThemeBrushResolver(style.BasePreset, isDark: false, isEmbeddedPreview: true);
        var colors = ThemeMaterialResolver.GetPaletteTextColors(variant, style, isDark: false, brushes);
        Assert.AreEqual(Color.FromArgb(255, 255, 255, 255), colors.TopBar);
        Assert.AreEqual(colors.TopBar, colors.Content);
        Assert.AreEqual((byte)0, colors.CommandBar.A);
        Assert.AreEqual(Color.FromArgb(255, 0, 0, 0), colors.Details);

        foreach (var preserved in new[] { style with { ClassicControls = true }, style with { BuiltIn = true } })
        {
            Assert.AreEqual(default(ThemePaletteTextColors), ThemeMaterialResolver.GetPaletteTextColors(variant, preserved, isDark: false, brushes));
        }
    }

    [TestMethod]
    public void PaletteTextUsesThePanelFillBeforeTheUnderlyingSurface()
    {
        var dark = Color.FromArgb(255, 32, 32, 32);
        var white = Color.FromArgb(255, 255, 255, 255);
        var transparent = new ThemeBackgroundDefinition { Material = ThemeMaterialPreset.Transparent };
        var lightPanel = new ThemeBackgroundDefinition { Material = ThemeMaterialPreset.Solid, BackgroundColor = "#FFFFFFFF" };
        var darkPanel = lightPanel with { BackgroundColor = "#FF202020" };

        Assert.AreEqual(white, ThemeMaterialResolver.GetPaletteTextColor(transparent, dark, isDark: false));
        Assert.AreEqual((byte)0, ThemeMaterialResolver.GetPaletteTextColor(lightPanel, dark, isDark: false).A);
        Assert.AreEqual((byte)0, ThemeMaterialResolver.GetPaletteTextColor(darkPanel, white, isDark: true).A);
        Assert.AreEqual(white, ThemeMaterialResolver.GetPaletteTextColor(darkPanel, white, isDark: false));
        Assert.AreEqual(Color.FromArgb(255, 0, 0, 0), ThemeMaterialResolver.GetPaletteTextColor(lightPanel, dark, isDark: true));
    }

    [DataTestMethod]
    [DataRow(ThemeMaterialPreset.Inherit, true)]
    [DataRow(ThemeMaterialPreset.Transparent, false)]
    [DataRow(ThemeMaterialPreset.Solid, false)]
    [DataRow(ThemeMaterialPreset.Acrylic, false)]
    [DataRow(ThemeMaterialPreset.Resource, false)]
    [DataRow(ThemeMaterialPreset.LinearGradient, false)]
    public void CompiledFlyoutMaterialsOnlyUseSystemBackdropWhenInherited(
        ThemeMaterialPreset material,
        bool expected)
    {
        Assert.AreEqual(expected, ThemeMaterialResolver.ShouldUseFlyoutSystemBackdrop(material));
    }

    [TestMethod]
    [DataRow(ThemeMaterialPreset.Resource)]
    [DataRow(ThemeMaterialPreset.LinearGradient)]
    public void XamlFillsUseAClearBackdropWithoutHidingTheDockCanvas(ThemeMaterialPreset material)
    {
        var surface = new ThemeSurfaceDefinition { Material = material };
        var inherited = new BackdropParameters(Color.FromArgb(255, 0, 0, 255), Color.FromArgb(255, 0, 0, 255), 0.8f, 0.8f);
        var dock = new ThemeDockAppearanceDefinition { Enabled = true, Layout = ThemeDockLayoutPreset.FullWidth };
        var resolution = ThemeMaterialResolver.Resolve(surface, inherited);
        Assert.AreEqual(resolution, ThemeMaterialResolver.ResolveDock(surface, dock, inherited));
        Assert.AreEqual(material, resolution.Material);
        Assert.IsTrue(resolution.IsExplicit);
        Assert.AreEqual(BackdropStyle.Clear, resolution.Backdrop.Style);
        Assert.AreEqual(0f, resolution.Backdrop.EffectiveOpacity);
    }

    [TestMethod]
    [DataRow(0, 0.0, 0.5)]
    [DataRow(45, 0.0, 0.0)]
    [DataRow(90, 0.5, 0.0)]
    [DataRow(135, 1.0, 0.0)]
    [DataRow(180, 1.0, 0.5)]
    [DataRow(270, 0.5, 1.0)]
    [DataRow(360, 0.0, 0.5)]
    public void GradientAngleRotatesClockwiseAroundTheCenter(int angle, double startX, double startY)
    {
        var (start, end) = ThemeBrushResolver.GetGradientPoints(angle);
        Assert.AreEqual(startX, start.X, 0.0001);
        Assert.AreEqual(startY, start.Y, 0.0001);
        Assert.AreEqual(1 - startX, end.X, 0.0001);
        Assert.AreEqual(1 - startY, end.Y, 0.0001);
    }

    [TestMethod]
    public void ClassicBordersReverseTheLightAndShadowEdges()
    {
        var resources = XDocument.Load(GetTestAsset("Theme.Surface.xaml"));
        string[] Edges(string key)
        {
            var brush = resources.Descendants(PresentationNamespace + "LinearGradientBrush")
                .Single(item => item.Attribute(XamlNamespace + "Key")?.Value == key);
            var rotation = brush.Element(PresentationNamespace + "LinearGradientBrush.RelativeTransform")!
                .Element(PresentationNamespace + "RotateTransform")!;
            Assert.AreEqual("45", (string?)rotation.Attribute("Angle"));
            Assert.AreEqual("0.5", (string?)rotation.Attribute("CenterX"));
            Assert.AreEqual("0.5", (string?)rotation.Attribute("CenterY"));
            var stops = brush.Elements(PresentationNamespace + "GradientStop").ToArray();
            Assert.HasCount(2, stops);
            Assert.IsTrue(stops.All(stop => (string?)stop.Attribute("Offset") == "0.5"));
            return stops.Select(stop => (string)stop.Attribute("Color")!).ToArray();
        }

        var raised = Edges(ThemeBrushResources.Raised);
        var inset = Edges(ThemeBrushResources.Inset);
        Assert.AreNotEqual(raised[0], raised[1]);
        CollectionAssert.AreEqual(raised, inset.Reverse().ToArray());
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ClassicDividersReverseTheShadowAndHighlight(bool dark)
    {
        var (shadow, highlight) = ThemeBrushResolver.GetDividerColors(dark, inset: true);
        Assert.IsTrue(shadow.R < highlight.R && shadow.G < highlight.G && shadow.B < highlight.B);
        Assert.AreEqual((highlight, shadow), ThemeBrushResolver.GetDividerColors(dark, inset: false));
    }

    [TestMethod]
    public void ClassicControlsInsetTheSearchFieldWithoutFramingTheResults()
    {
        var classic = XDocument.Load(GetTestAsset("Theme.Classic.xaml")).Root!.Elements()
            .Where(item => item.Attribute(XamlNamespace + "Key") is not null)
            .ToDictionary(item => (string)item.Attribute(XamlNamespace + "Key")!, StringComparer.Ordinal);
        Assert.AreEqual("2,2,0,0", classic["CmdPal.MainShell.SearchBorderThickness"].Value);
        Assert.AreEqual("0,0,2,2", classic["CmdPal.MainShell.SearchHighlightThickness"].Value);
        var field = XDocument.Load(GetTestAsset("TextBox.xaml")).Descendants(PresentationNamespace + "Style")
            .Single(style => (string?)style.Attribute(XamlNamespace + "Key") == "SearchTextBoxStyle");
        var frame = field.Descendants(PresentationNamespace + "ControlTemplate").First().Element(PresentationNamespace + "Grid")!;
        Assert.AreEqual("{ThemeResource CmdPal.MainShell.SearchHighlightThickness}", (string?)frame.Attribute("BorderThickness"));
        Assert.AreEqual("{ThemeResource CmdPal.MainShell.SearchHighlightBrush}", (string?)frame.Attribute("BorderBrush"));
        Assert.IsFalse(classic.ContainsKey("CmdPal.MainShell.ContentBorderThickness"));
    }

    [DataTestMethod]
    [DataRow("Light", "Black", "White", "#000080", "#C0C0C0")]
    [DataRow("Dark", "White", "#111822", "#1453AD", "#46515F")]
    public void ClassicControlsUseTheSelectedModeColors(string mode, string foreground, string input, string selection, string button)
    {
        var resources = XDocument.Load(GetTestAsset("Theme.Classic.xaml"));
        var classic = resources.Descendants(PresentationNamespace + "ResourceDictionary")
            .Single(dictionary => (string?)dictionary.Attribute(XamlNamespace + "Key") == mode)
            .Elements()
            .ToDictionary(item => (string)item.Attribute(XamlNamespace + "Key")!, StringComparer.Ordinal);
        foreach (var key in new[] { "TextFillColorPrimaryBrush", "TextControlForegroundFocused", "TagForeground", "ButtonForeground", "ListViewItemForeground" })
        {
            Assert.AreEqual(foreground, (string?)classic[key].Attribute("Color"), key);
        }

        Assert.AreEqual(input, (string?)classic["CmdPal.MainShell.SearchBackgroundBrush"].Attribute("Color"));
        Assert.AreEqual(button, (string?)classic["ButtonBackground"].Attribute("Color"));
        Assert.AreEqual("White", (string?)classic["ListViewItemForegroundSelected"].Attribute("Color"));
        Assert.AreEqual(selection, (string?)classic["ListViewItemBackgroundSelected"].Attribute("Color"));
    }

    [TestMethod]
    [DataRow("SearchBox", "ControlContentThemeFontSize")]
    [DataRow("ItemTitle", "CmdPal.List.FontSize")]
    [DataRow("ItemSubtitle", "CmdPal.List.FontSize")]
    [DataRow("Details", "ControlContentThemeFontSize")]
    [DataRow("CommandBar", "CmdPal.Caption.FontSize")]
    [DataRow("FlyoutCommandBar", "ControlContentThemeFontSize")]
    public void ElementFontsPreserveDefaultAndClassicTypography(string element, string sizeKey)
    {
        foreach (var file in new[] { "Theme.Surface.xaml", "Theme.Classic.xaml" })
        {
            var resources = XDocument.Load(GetTestAsset(file)).Root!;
            string? Alias(string property) => resources.Elements()
                .SingleOrDefault(e => e.Attribute(XamlNamespace + "Key")?.Value == $"CmdPal.{element}.{property}")?.Attribute("ResourceKey")?.Value;

            Assert.AreEqual("ContentControlThemeFontFamily", Alias("FontFamily"), file);
            if (file == "Theme.Surface.xaml")
            {
                Assert.AreEqual("CmdPal.List.FontWeight", Alias("FontWeight"), element);
            }

            // Classic changes body and result sizes, but keeps the standard command captions.
            if (file == "Theme.Surface.xaml" || element != "CommandBar")
            {
                Assert.AreEqual(sizeKey, Alias("FontSize"), file);
            }
        }
    }

    [TestMethod]
    [DataRow(ThemeSemanticRole.Info, "SystemFillColorAttention")]
    [DataRow(ThemeSemanticRole.Warning, "SystemFillColorCaution")]
    [DataRow(ThemeSemanticRole.Error, "SystemFillColorCritical")]
    [DataRow(ThemeSemanticRole.Success, "SystemFillColorSuccess")]
    [DataRow(ThemeSemanticRole.Neutral, "SystemFillColorNeutral")]
    public void SemanticColorsUseTheMatchingWinUiFillAndLocalizedLabel(ThemeSemanticRole role, string fill)
    {
        Assert.AreEqual(fill, ThemeSemanticResources.FillName(role));
        var resources = XDocument.Load(GetThemeBuilderAsset("Resources.resw"));
        Assert.IsTrue(resources.Descendants("data").Any(item => item.Attribute("name")?.Value == $"Settings_ThemeBuilder_Semantic{role}"));
    }

    [TestMethod]
    public void SemanticColorsShareOnePickerWithAChannelResetInACollapsedGroup()
    {
        var editor = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var group = editor.Descendants(PresentationNamespace + "Expander")
            .Single(e => (string?)e.Attribute(XamlNamespace + "Name") == "SemanticColorsGroup");
        Assert.AreNotEqual("True", (string?)group.Attribute("IsExpanded"));
        Assert.HasCount(1, group.Descendants(PresentationNamespace + "ColorPicker").ToArray());
        var buttons = group.Descendants(PresentationNamespace + "Button").ToArray();
        Assert.IsTrue(buttons.Any(e => (string?)e.Attribute("Click") == "SemanticReset_Click"));
        var swatches = buttons.Where(button => (string?)button.Attribute("Click") == "SemanticSwatch_Click")
            .Select(button => button.Attribute("Content")?.Value).ToArray();
        Assert.HasCount(2, swatches);
        Assert.Contains("{x:Bind Foreground}", swatches);
        Assert.Contains("{x:Bind Background}", swatches);
    }

    [TestMethod]
    public void TypographyKeepsConfiguredOverridesInTheInspectorAlongsideMoreProperties()
    {
        var editor = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var group = editor.Descendants(PresentationNamespace + "Expander")
            .Single(e => (string?)e.Attribute(XamlNamespace + "Name") == "TypographyGroup");
        var menu = group.Descendants(PresentationNamespace + "Button")
            .Single(e => (string?)e.Attribute("AutomationProperties.AutomationId") == "CmdPal_ThemeBuilder_MoreFontProperties");
        Assert.IsNotNull(menu.Descendants(PresentationNamespace + "MenuFlyout").SingleOrDefault());

        // The small list must be fully realized even when the previous color mode had no overrides.
        var overrides = group.Descendants(PresentationNamespace + "ItemsControl")
            .Single(e => (string?)e.Attribute(XamlNamespace + "Name") == "FontOverrides");
        Assert.AreEqual("EditFontOverride_Click", (string?)overrides.Descendants(PresentationNamespace + "Button").Single().Attribute("Click"));
        Assert.IsTrue(group.Descendants().Any(e => (string?)e.Attribute("Click") == "RemoveFontOverride_Click"));
    }

    [TestMethod]
    public void FilterSearchUsesThePopupMaterialByDefault()
    {
        var filter = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "FiltersDropDown.xaml"));
        var search = filter.Descendants().Single(element => (string?)element.Attribute(XamlNamespace + "Name") == "FilterSearchBox");
        Assert.AreEqual("{ThemeResource CmdPal.MainShell.FilterSearchBrush}", (string?)search.Attribute("Background"));
        var theme = XDocument.Load(GetTestAsset("Theme.Surface.xaml"));
        var background = theme.Descendants().Single(element => (string?)element.Attribute(XamlNamespace + "Key") == "CmdPal.MainShell.FilterSearchBrush");
        Assert.AreEqual("Transparent", (string?)background.Attribute("Color"));
    }

    [TestMethod]
    public void FilterAndSearchShareRowHeightInThePaletteAndPreview()
    {
        var preview = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPreviewHost.xaml"));
        var shell = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "ShellPage.xaml"));
        var filter = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "FiltersDropDown.xaml"));
        var style = XDocument.Load(GetTestAsset("Theme.Surface.xaml")).Descendants(PresentationNamespace + "Style")
            .Single(e => (string?)e.Attribute(XamlNamespace + "Key") == "CmdPal.MainShell.FilterButtonStyle");
        var setters = style.Elements(PresentationNamespace + "Setter").ToDictionary(e => e.Attribute("Property")!.Value, e => e.Attribute("Value")?.Value, StringComparer.Ordinal);
        Assert.AreEqual("Stretch", setters["VerticalAlignment"]);
        Assert.AreEqual("Center", setters["VerticalContentAlignment"]);
        Assert.AreEqual("32", setters["MinHeight"]);
        Assert.IsTrue(setters.ContainsKey("MaxHeight"), "Wrapped queries should not stretch the filter indefinitely.");

        var previewButton = preview.Descendants().Single(e => (string?)e.Attribute(XamlNamespace + "Name") == "MainFilterPreview");
        var liveButton = filter.Descendants().Single(e => (string?)e.Attribute(XamlNamespace + "Name") == "FilterDropDownButton");
        Assert.AreEqual(CmdPalControlsNamespace + "FiltersDropDown", previewButton.Name);
        Assert.AreEqual("{ThemeResource CmdPal.MainShell.FilterButtonStyle}", (string?)liveButton.Attribute("Style"));
        Assert.IsNull(liveButton.Attribute("VerticalAlignment"));
        Assert.IsNull(liveButton.Attribute("Margin"), "Keep the gap on the shared button style so hidden filters take no space.");

        foreach (var control in new[] { previewButton, shell.Descendants(CmdPalControlsNamespace + "FiltersDropDown").Single() })
        {
            Assert.AreEqual("Stretch", (string?)control.Parent!.Attribute("VerticalAlignment") ?? "Stretch");
        }
    }

    [TestMethod]
    public void SearchFieldsAndPreviewUseSearchBoxTypography()
    {
        var styles = XDocument.Load(GetTestAsset("TextBox.xaml"));
        var live = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "SearchBar.xaml"));
        foreach (var key in new[] { "SearchTextBoxStyle", "SearchParameterTextBoxStyle" })
        {
            var style = styles.Descendants(PresentationNamespace + "Style").Single(e => e.Attribute(XamlNamespace + "Key")?.Value == key);
            AssertFontResources(style, "SearchBox.");
            Assert.IsTrue(live.Descendants(PresentationNamespace + "TextBox").Any(e => e.Attribute("Style")?.Value == $"{{StaticResource {key}}}"));
        }

        var preview = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPreviewHost.xaml"));
        var flyoutHeader = preview.Descendants().Single(e => e.Attribute("Style")?.Value == "{ThemeResource CmdPal.Dock.Flyout.TopBarSurfaceStyle}");
        AssertFontResources(flyoutHeader.Descendants(PresentationNamespace + "TextBlock").Single(), "SearchBox.");
    }

    [TestMethod]
    public void PreviewAndResultsUseSeparateTitleAndSubtitleTypography()
    {
        var results = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "ListItemsView.xaml"));
        var preview = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPreviewHost.xaml"));
        foreach (var (document, key) in new[] { (results, "ListItemSingleRowViewModelTemplate"), (preview, "PalettePreviewItemTemplate") })
        {
            var template = document.Descendants().Single(e => e.Attribute(XamlNamespace + "Key")?.Value == key);
            foreach (var field in new[] { "Title", "Subtitle" })
            {
                var label = template.Descendants(PresentationNamespace + "TextBlock")
                    .Single(e => e.Attribute("Text")?.Value.StartsWith($"{{x:Bind {field},", StringComparison.Ordinal) == true);
                AssertFontResources(label, $"Item{field}.");
                Assert.AreEqual("CharacterEllipsis", label.Attribute("TextTrimming")?.Value);
                Assert.AreEqual("RelativePanel", label.Parent!.Name.LocalName);
                Assert.AreEqual("ResultTitle", label.Attribute(field == "Title" ? XamlNamespace + "Name" : "RelativePanel.RightOf")?.Value);
            }
        }
    }

    [TestMethod]
    [DataRow("CommandBar.xaml", "CommandBar.", 5, 4, "")]
    [DataRow("DockPageCommandBar.xaml", "FlyoutCommandBar.", 3, 2, "")]
    [DataRow("DetailsPane.xaml", "Details.", 5, 1, "")]
    [DataRow("DetailsPane.xaml", "Details.", 1, 1, "Title")]
    public void PreviewAndPaletteUseMatchingTypography(string file, string prefix, int liveLabels, int previewLabels, string role)
    {
        var control = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", file));
        var preview = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPreviewHost.xaml"));
        foreach (var (document, expected) in new[] { (control, liveLabels), (preview, previewLabels) })
        {
            var labels = document.Descendants()
                .Where(e => e.Attribute("FontSize")?.Value == $"{{ThemeResource CmdPal.{prefix}{role}FontSize}}").ToArray();
            Assert.HasCount(expected, labels, prefix);
            foreach (var label in labels)
            {
                AssertFontResources(label, prefix, role, role);
            }
        }
    }

    [TestMethod]
    public void FlyoutCommandsTrimLongLabelsWithoutTruncatingTheirAccessibleNames()
    {
        var commands = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "DockPageCommandBar.xaml"));
        foreach (var name in new[] { "PrimaryButton", "SecondaryButton" })
        {
            var button = commands.Descendants(PresentationNamespace + "Button").Single(e => e.Attribute(XamlNamespace + "Name")?.Value == name);
            var text = button.Element(PresentationNamespace + "TextBlock")!;
            Assert.AreEqual("160", text.Attribute("MaxWidth")?.Value);
            Assert.AreEqual("CharacterEllipsis", text.Attribute("TextTrimming")?.Value);
            Assert.AreEqual("NoWrap", text.Attribute("TextWrapping")?.Value);
            Assert.IsNotNull(text.Attribute("Text"));
            Assert.AreEqual(text.Attribute("Text")?.Value, button.Attribute("AutomationProperties.Name")?.Value);
        }
    }

    [TestMethod]
    public void DetailsLabelsRetainTheirHierarchy()
    {
        var details = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "DetailsPane.xaml"));
        XElement Style(string key) => details.Descendants(PresentationNamespace + "Style").Single(e => e.Attribute(XamlNamespace + "Key")?.Value == key);

        AssertFontResources(Style("DetailKeyTextBlockStyle"), "Details.", sizeRole: "Caption");
        AssertFontResources(Style("DetailValueTextBlockStyle"), "Details.");
        AssertFontResources(Style("SeparatorKeyTextBlockStyle"), "Details.", weightRole: "Title");
    }

    [TestMethod]
    public void DockLabelsUseIndependentTypographyInTheSharedItemTemplate()
    {
        var preview = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPreviewHost.xaml"));
        Assert.IsTrue(preview.Descendants(DockNamespace + "DockItemControl").Any());
        var dock = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "DockItemControl.xaml"));
        foreach (var (name, prefix, tone) in new[] { ("TitleText", "Dock.Item", "Primary"), ("SubtitleText", "Dock.ItemSubtitle", "Tertiary") })
        {
            var label = dock.Descendants().Single(e => e.Attribute(XamlNamespace + "Name")?.Value == name);
            AssertFontResources(label, prefix);
            Assert.AreEqual($"{{ThemeResource TextFillColor{tone}Brush}}", label.Attribute("Foreground")?.Value);
        }
    }

    [TestMethod]
    public void ClassicStyleKeepsThePreviewAtTheLiveRowHeight()
    {
        var classic = XDocument.Load(GetTestAsset("Theme.Classic.xaml"));
        var radius = classic.Descendants(PresentationNamespace + "CornerRadius")
            .Single(item => (string?)item.Attribute(XamlNamespace + "Key") == "ListViewItemCornerRadius");
        Assert.AreEqual("0", radius.Value);
        foreach (var (file, key) in new[]
        {
            (Path.Combine(AppContext.BaseDirectory, "UIControlResources", "ListItemsView.xaml"), "ListSingleRowItemContainerStyle"),
            (GetThemeBuilderAsset("ThemeBuilderPreviewHost.xaml"), "PalettePreviewItemContainerStyle"),
        })
        {
            var style = XDocument.Load(file).Descendants(PresentationNamespace + "Style")
                .Single(item => item.Attribute(XamlNamespace + "Key")?.Value == key);
            foreach (var property in new[] { "Height", "MinHeight" })
            {
                var setter = style.Elements().Single(item => (string?)item.Attribute("Property") == property);
                Assert.AreEqual("{ThemeResource CmdPal.List.RowHeight}", (string?)setter.Attribute("Value"));
            }
        }
    }

    [TestMethod]
    public void AllSupportedBrushKeysHaveDisplayNames()
    {
        var names = XDocument.Load(GetThemeBuilderAsset("Resources.resw")).Descendants("data")
            .Select(item => item.Attribute("name")?.Value).ToHashSet(StringComparer.Ordinal);
        foreach (var key in ThemeBrushResources.Fills.Union(ThemeBrushResources.Strokes).Union(ThemeBrushResources.Foregrounds))
        {
            Assert.IsTrue(names.Contains("Settings_ThemeBuilder_Brush_" + key.Replace('.', '_')), key);
        }
    }

    [DataTestMethod]
    [DataRow(ThemeDockLayoutPreset.Islands)]
    [DataRow(ThemeDockLayoutPreset.Pills)]
    public void IndependentDockLayoutsUseTransparentCanvas(ThemeDockLayoutPreset layout)
    {
        var result = ThemeMaterialResolver.ResolveDock(
            new ThemeSurfaceDefinition
            {
                Material = ThemeMaterialPreset.Solid,
                BackgroundColor = "#FFFF0000",
            },
            new ThemeDockAppearanceDefinition
            {
                Enabled = true,
                Layout = layout,
            },
            new BackdropParameters(
                Color.FromArgb(255, 0, 0, 255),
                Color.FromArgb(255, 0, 0, 255),
                0.8f,
                0.8f));

        Assert.AreEqual(ThemeMaterialPreset.Transparent, result.Material);
        Assert.IsTrue(result.IsExplicit);
        Assert.AreEqual(0f, result.Backdrop.EffectiveOpacity);
    }

    [TestMethod]
    public void ContinuousDockLayoutKeepsCanvasMaterial()
    {
        var result = ThemeMaterialResolver.ResolveDock(
            new ThemeSurfaceDefinition
            {
                Material = ThemeMaterialPreset.Solid,
                BackgroundColor = "#FFFF0000",
            },
            new ThemeDockAppearanceDefinition
            {
                Enabled = true,
                Layout = ThemeDockLayoutPreset.FullWidth,
            },
            new BackdropParameters(
                Color.FromArgb(255, 0, 0, 255),
                Color.FromArgb(255, 0, 0, 255),
                0.8f,
                0.8f));

        Assert.AreEqual(ThemeMaterialPreset.Solid, result.Material);
        Assert.IsTrue(result.IsExplicit);
        Assert.IsTrue(result.Backdrop.EffectiveOpacity > 0);
    }

    [TestMethod]
    public void DockOrientationStatesAreOnTheRootAndSwitchEveryBandList()
    {
        var control = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "DockControl.xaml"));
        var root = control.Root!.Elements(PresentationNamespace + "Grid").Single();
        var groups = root.Elements(PresentationNamespace + "VisualStateManager.VisualStateGroups").Single();
        foreach (var side in new[] { "DockOnLeft", "DockOnRight" })
        {
            var state = groups.Descendants(PresentationNamespace + "VisualState")
                .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == side);
            var targets = state.Descendants(PresentationNamespace + "Setter")
                .Where(element => element.Attribute("Value")?.Value == "{StaticResource VerticalItemsPanel}")
                .Select(element => element.Attribute("Target")?.Value)
                .ToList();
            Assert.Contains("StartListView.ItemsPanel", targets);
            Assert.Contains("CenterListView.ItemsPanel", targets);
            Assert.Contains("EndListView.ItemsPanel", targets);
        }
    }

    [TestMethod]
    public void TransparentDockBackdropRemovesSharedSurfaceChrome()
    {
        var control = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "DockControl.xaml"));
        var state = control.Descendants(PresentationNamespace + "VisualState")
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "TransparentBackdrop");
        var setters = state.Descendants(PresentationNamespace + "Setter")
            .ToDictionary(
                element => element.Attribute("Target")!.Value,
                element => element.Attribute("Value")?.Value,
                StringComparer.Ordinal);

        Assert.AreEqual("Transparent", setters["SurfaceHost.Background"]);
        Assert.AreEqual("Transparent", setters["SurfaceHost.BorderBrush"]);
        Assert.AreEqual("0", setters["SurfaceHost.BorderThickness"]);
    }

    [TestMethod]
    [DataRow("UIControlResources", "ShellPage.xaml", "MainCommandBar")]
    [DataRow("ThemeBuilderResources", "ThemeBuilderPreviewHost.xaml", "MainCommandBarPreview")]
    public void PaletteCommandsReserveAnAutoSizedRowBelowTheResults(string directory, string file, string name)
    {
        var document = XDocument.Load(Path.Combine(AppContext.BaseDirectory, directory, file));
        var commandBar = document.Descendants().Single(element => element.Attribute(XamlNamespace + "Name")?.Value == name);
        var rows = commandBar.Parent!.Element(PresentationNamespace + "Grid.RowDefinitions")!.Elements().ToArray();

        Assert.AreEqual("2", commandBar.Attribute("Grid.Row")?.Value);
        Assert.AreEqual("Auto", rows[2].Attribute("Height")?.Value);
        Assert.IsNull(commandBar.Attribute("Grid.RowSpan"));
    }

    [TestMethod]
    public void PalettePanelGroupsShareTheEditorAndKeepIndependentTargets()
    {
        var editor = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var groups = editor.Descendants(PresentationNamespace + "Expander")
            .Where(group => group.Attribute("Style")?.Value == "{StaticResource PanelGroupStyle}")
            .ToArray();
        var panels = Enum.GetValues<ThemePaletteRegion>().Where(region => region != ThemePaletteRegion.WholePalette).ToArray();
        Assert.HasCount(panels.Length, groups);
        for (var i = 0; i < panels.Length; i++)
        {
            var group = groups[i];
            var target = $"{{x:Bind ViewModel.{panels[i]}Background}}";
            Assert.AreEqual(target, group.Attribute("Header")?.Value);
            Assert.AreEqual(target, group.Attribute("Content")?.Value);
            Assert.AreNotEqual("True", group.Attribute("IsExpanded")?.Value);
            Assert.IsEmpty(group.Ancestors(PresentationNamespace + "Expander"));
        }

        var template = editor.Descendants(PresentationNamespace + "DataTemplate")
            .Single(item => item.Attribute(XamlNamespace + "Key")?.Value == "BackgroundEditor");
        var properties = template.Descendants()
            .Select(element => element.Attribute("AutomationProperties.AutomationId")?.Value)
            .OfType<string>()
            .ToArray();
        Assert.HasCount(8, properties);
        Assert.IsTrue(properties.All(id => id.Contains("BackgroundAutomationId(Region,", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void ForegroundEditorSharesTheMorePropertiesMenuAcrossSurfaces()
    {
        var page = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var templates = page.Descendants(PresentationNamespace + "DataTemplate");
        var background = templates.Single(item => item.Attribute(XamlNamespace + "Key")?.Value == "BackgroundEditor");
        var properties = background.Descendants(PresentationNamespace + "ContentPresenter")
            .Single(item => item.Attribute("ContentTemplate")?.Value == "{StaticResource AdditionalPropertiesEditor}");
        Assert.AreEqual("{x:Bind}", properties.Attribute("Content")?.Value);
        Assert.IsNull(properties.Attribute("Visibility"), "The surface editor also supports foreground overrides when there is no panel layout.");

        var editor = templates.Single(item => item.Attribute(XamlNamespace + "Key")?.Value == "AdditionalPropertiesEditor");
        var menu = editor.Descendants(PresentationNamespace + "MenuFlyout").Single();
        var add = menu.Elements(PresentationNamespace + "MenuFlyoutItem")
            .Single(item => item.Attribute(XamlNamespace + "Uid")?.Value == "Settings_ThemeBuilder_AddForeground");
        Assert.AreEqual("{x:Bind AddForegroundCommand}", add.Attribute("Command")?.Value);
        Assert.AreEqual("{x:Bind ForegroundEditor}", add.Attribute("Tag")?.Value);
        var row = editor.Descendants().Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "ForegroundEditor");
        Assert.AreEqual("{x:Bind IsForegroundVisible, Mode=OneWay}", row.Attribute("Visibility")?.Value);
        Assert.AreEqual("{x:Bind ResetForegroundCommand}", row.Descendants(PresentationNamespace + "Button").Single().Attribute("Command")?.Value);
        Assert.AreEqual("{x:Bind HasLowContrast, Mode=OneWay}", row.Descendants(PresentationNamespace + "TextBlock").Single().Attribute("Visibility")?.Value);
        var mode = row.Descendants(PresentationNamespace + "ComboBox").Single(item => item.Attribute("SelectedIndex")?.Value == "{x:Bind ForegroundModeIndex, Mode=TwoWay}");
        CollectionAssert.AreEqual(
            ForegroundModes,
            mode.Elements(PresentationNamespace + "ComboBoxItem").Select(item => item.Attribute(XamlNamespace + "Uid")!.Value).ToArray());
    }

    [TestMethod]
    [DataRow("Margin")]
    [DataRow("Padding")]
    public void PanelSpacingRowsUseTheMorePropertiesMenuAndFollowVisibility(string property)
    {
        var editor = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var layout = editor.Descendants(PresentationNamespace + "DataTemplate")
            .Single(item => item.Attribute(XamlNamespace + "Key")?.Value == "AdditionalPropertiesEditor");
        var row = layout.Descendants(PresentationNamespace + "ContentPresenter")
            .Single(element => element.Attribute("Content")?.Value == $"{{x:Bind Layout.{property}}}");
        Assert.AreEqual($"{{x:Bind Layout.{property}.IsVisible, Mode=OneWay, FallbackValue=Collapsed}}", row.Attribute("Visibility")?.Value);
        var menu = layout.Descendants(PresentationNamespace + "MenuFlyout").Single();
        var add = menu.Elements(PresentationNamespace + "MenuFlyoutItem")
            .Single(element => element.Attribute(XamlNamespace + "Uid")?.Value == $"Settings_ThemeBuilder_Add{property}");
        Assert.AreEqual("{x:Bind Layout.HasSpacing, FallbackValue=Collapsed}", add.Attribute("Visibility")?.Value);
        Assert.AreEqual($"{{x:Bind Layout.{property}.ShowCommand}}", add.Attribute("Command")?.Value);
        Assert.AreEqual($"{{x:Bind {property}Editor}}", add.Attribute("Tag")?.Value);
        var spacing = editor.Descendants(PresentationNamespace + "DataTemplate")
            .Single(item => item.Attribute(XamlNamespace + "Key")?.Value == "SpacingEditor");
        Assert.AreEqual("{x:Bind ResetCommand}", spacing.Descendants(PresentationNamespace + "Button").Single().Attribute("Command")?.Value);
    }

    [TestMethod]
    [DataRow("Name", "Theme", false)]
    [DataRow("CommandBarMode", "Appearance", true)]
    [DataRow("BorderColor", "Frame", false)]
    [DataRow("IslandSpacing", "Layout", true)]
    [DataRow("DockContour", "IslandEnds", false)]
    [DataRow("DockItemHoverHex", "ItemColors", true)]
    [DataRow("DockItemBorderThickness", "ItemFrame", false)]
    public void InspectorGroupsKeepRelatedPropertiesTogether(string control, string group, bool expanded)
    {
        var editor = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPage.xaml"));
        var property = editor.Descendants()
            .Single(element => element.Attribute("AutomationProperties.AutomationId")?.Value == $"CmdPal_ThemeBuilder_{control}");
        var expander = property.Ancestors(PresentationNamespace + "Expander").Single();
        Assert.AreEqual($"CmdPal_ThemeBuilder_{group}Group", expander.Attribute("AutomationProperties.AutomationId")?.Value);
        Assert.AreEqual(expanded, expander.Attribute("IsExpanded")?.Value == "True");
    }

    [TestMethod]
    public void PaletteAndPreviewUseTheSameDetailsResources()
    {
        var shell = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "ShellPage.xaml"));
        var preview = XDocument.Load(GetThemeBuilderAsset("ThemeBuilderPreviewHost.xaml"));
        foreach (var (document, name) in new[] { (shell, "DetailsContent"), (preview, "MainDetailsPreview") })
        {
            var panel = document.Descendants().Single(element => element.Attribute(XamlNamespace + "Name")?.Value == name);
            Assert.AreEqual("{ThemeResource CmdPal.MainShell.DetailsBackgroundBrush}", panel.Attribute("Background")?.Value);
            Assert.AreEqual("{ThemeResource CmdPal.MainShell.DetailsBorderBrush}", panel.Attribute("BorderBrush")?.Value);
            Assert.AreEqual("{ThemeResource CmdPal.MainShell.DetailsBorderThickness}", panel.Attribute("BorderThickness")?.Value);
            Assert.AreEqual("{ThemeResource CmdPal.MainShell.DetailsMargin}", panel.Attribute("Margin")?.Value);
            Assert.IsTrue(panel.Elements().Any(child => child.Attribute("Margin")?.Value == "{ThemeResource CmdPal.MainShell.DetailsPadding}"));
        }
    }

    [TestMethod]
    public void PaletteDividersFaceResultsAndDetailsSupportSeparateEdges()
    {
        var border = new ThemePanelBorderDefinition { Thickness = 3 };
        Assert.AreEqual(new Microsoft.UI.Xaml.Thickness(0, 0, 0, 3), ThemeResourceCompiler.GetPanelBorderThickness(ThemePaletteRegion.SearchBar, border));
        Assert.AreEqual(new Microsoft.UI.Xaml.Thickness(0, 3, 0, 0), ThemeResourceCompiler.GetPanelBorderThickness(ThemePaletteRegion.CommandBar, border));
        Assert.AreEqual(new Microsoft.UI.Xaml.Thickness(3), ThemeResourceCompiler.GetPanelBorderThickness(ThemePaletteRegion.Details, border));
        var custom = border with { Edges = new ThemeEdgeDefinition { Left = 2, Bottom = 4 } };
        Assert.AreEqual(new Microsoft.UI.Xaml.Thickness(2, 0, 0, 4), ThemeResourceCompiler.GetPanelBorderThickness(ThemePaletteRegion.Details, custom));
    }

    [TestMethod]
    [DataRow("TopBar")]
    [DataRow("Content")]
    [DataRow("CommandBar")]
    [DataRow("FloatingCommandBar")]
    public void PalettePanelsHaveDistinctBackgroundResources(string panel)
    {
        var styles = XDocument.Load(GetTestAsset("Theme.Surface.xaml"));
        var style = styles.Descendants(PresentationNamespace + "Style")
            .Single(element => element.Attribute(XamlNamespace + "Key")?.Value == $"CmdPal.MainShell.{panel}SurfaceStyle");
        var background = style.Elements(PresentationNamespace + "Setter")
            .Single(element => element.Attribute("Property")?.Value == "Background");

        Assert.AreEqual($"{{ThemeResource CmdPal.MainShell.{panel}BackgroundBrush}}", background.Attribute("Value")?.Value);
        var setters = style.Elements(PresentationNamespace + "Setter").ToDictionary(e => e.Attribute("Property")!.Value, e => e.Attribute("Value")?.Value, StringComparer.Ordinal);
        var shared = panel == "FloatingCommandBar" ? "CommandBar" : panel;
        Assert.AreEqual($"{{ThemeResource CmdPal.MainShell.{shared}Margin}}", setters["Margin"]);
        Assert.AreEqual($"{{ThemeResource CmdPal.MainShell.{panel}Padding}}", setters["Padding"]);
        if (panel != "Content")
        {
            Assert.AreEqual($"{{ThemeResource CmdPal.MainShell.{shared}BorderBrush}}", setters["BorderBrush"]);
            Assert.AreEqual($"{{ThemeResource CmdPal.MainShell.{panel}BorderThickness}}", setters["BorderThickness"]);
        }
    }

    [TestMethod]
    [DataRow("Theme.Surface.xaml", "CmdPal.CommandBar.ButtonStyle")]
    [DataRow("Theme.Classic.xaml", "CmdPal.CommandBar.ButtonStyle")]
    [DataRow("Theme.Surface.xaml", "CmdPal.MainShell.FloatingCommandButtonStyle")]
    public void CommandButtonsFillTheRowAndCenterTheirContent(string file, string key)
    {
        var style = XDocument.Load(GetTestAsset(file)).Descendants(PresentationNamespace + "Style")
            .Single(element => element.Attribute(XamlNamespace + "Key")?.Value == key);
        var setters = style.Elements(PresentationNamespace + "Setter")
            .ToDictionary(element => element.Attribute("Property")!.Value, element => element.Attribute("Value")?.Value, StringComparer.Ordinal);

        Assert.AreEqual("Stretch", setters["VerticalAlignment"]);
        Assert.AreEqual("Center", setters["VerticalContentAlignment"]);
        Assert.IsFalse(setters.ContainsKey("Height"));
    }

    [TestMethod]
    [DataRow("UIControlResources", "CommandBar.xaml", "HotkeyStyle")]
    [DataRow("ThemeBuilderResources", "ThemeBuilderPreviewHost.xaml", "PalettePreviewHotkeyStyle")]
    public void CommandShortcutBadgesReserveSpaceForBothTextAndIcons(string directory, string file, string key)
    {
        var document = XDocument.Load(Path.Combine(AppContext.BaseDirectory, directory, file));
        var style = document.Descendants(PresentationNamespace + "Style")
            .Single(element => element.Attribute(XamlNamespace + "Key")?.Value == key);
        var minHeight = style.Descendants(PresentationNamespace + "Setter")
            .Single(element => element.Attribute("Property")?.Value == "MinHeight");

        Assert.AreEqual("20", minHeight.Attribute("Value")?.Value);
    }

    [TestMethod]
    public void FloatingCommandsRestyleExistingButtonsWithoutReplacingTheirActions()
    {
        var document = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "CommandBar.xaml"));
        var state = document.Descendants(PresentationNamespace + "VisualState")
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "FloatingCommands");
        var trigger = state.Descendants(PresentationNamespace + "StateTrigger").Single();
        Assert.AreEqual("{ThemeResource CmdPal.MainShell.FloatingCommandBar}", trigger.Attribute("IsActive")?.Value);

        var targets = state.Descendants(PresentationNamespace + "Setter")
            .Where(setter => setter.Attribute("Value")?.Value == "{StaticResource CmdPal.MainShell.FloatingCommandButtonStyle}")
            .Select(setter => setter.Attribute("Target")?.Value)
            .ToList();
        foreach (var name in new[] { "SettingsIconButton", "StatusMessagesButton", "PrimaryButton", "SecondaryButton", "MoreCommandsButton" })
        {
            Assert.Contains($"{name}.Style", targets);
        }
    }

    [TestMethod]
    public void ScrollContainerRealignsWhenMeasuredContentChanges()
    {
        var control = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "ScrollContainer.xaml"));
        var contentGrid = control.Descendants()
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "ContentGrid");

        Assert.AreEqual("ContentGrid_SizeChanged", contentGrid.Attribute("SizeChanged")?.Value);
        foreach (var name in new[] { "ScrollBackBtn", "ScrollForwardBtn" })
        {
            var button = control.Descendants(PresentationNamespace + "Button")
                .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == name);
            Assert.AreEqual("ScrollButton_SizeChanged", button.Attribute("SizeChanged")?.Value);
        }
    }

    [TestMethod]
    public void DockOverflowUsesAnInsetFocusTargetAndRotatesOnlyTheIcon()
    {
        var control = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "ScrollContainer.xaml"));
        var button = control.Descendants(PresentationNamespace + "Button")
            .Single(element => element.Attribute("AutomationProperties.AutomationId")?.Value == "CmdPal_Dock_Overflow");
        var icon = button.Element(PresentationNamespace + "FontIcon");
        Assert.IsNotNull(icon);
        Assert.AreEqual("\uE712", icon.Attribute("Glyph")?.Value);
        Assert.AreEqual("Raw", icon.Attribute("AutomationProperties.AccessibilityView")?.Value);
        Assert.AreEqual("0.5,0.5", icon.Attribute("RenderTransformOrigin")?.Value);
        var rotation = icon.Descendants(PresentationNamespace + "RotateTransform").Single();
        var vertical = control.Descendants(PresentationNamespace + "VisualState")
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "VerticalState");
        var angle = vertical.Descendants(PresentationNamespace + "Setter")
            .Single(element => element.Attribute("Target")?.Value == rotation.Attribute(XamlNamespace + "Name")?.Value + ".Angle");
        Assert.AreEqual("90", angle.Attribute("Value")?.Value);

        var styles = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "Button.xaml"));
        var style = styles.Descendants(PresentationNamespace + "Style")
            .Single(element => element.Attribute(XamlNamespace + "Key")?.Value == "ScrollContainerScrollButtonStyle");
        var target = style.Descendants(PresentationNamespace + "ContentPresenter")
            .Single(element => element.Attribute("Control.IsTemplateFocusTarget")?.Value == "True");
        Assert.AreEqual("{TemplateBinding FocusVisualMargin}", target.Attribute("FocusVisualMargin")?.Value);
        Assert.AreEqual("{TemplateBinding FocusVisualPrimaryBrush}", target.Attribute("FocusVisualPrimaryBrush")?.Value);
        Assert.AreEqual("2", button.Attribute("FocusVisualMargin")?.Value);
    }

    [TestMethod]
    public void OverflowUsesTheActionSlotOutsideTheViewportAndOpensBeyondTheDockWindow()
    {
        var control = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "ScrollContainer.xaml"));
        var button = control.Descendants(PresentationNamespace + "Button")
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "OverflowButton");
        Assert.AreEqual("ActionButtonPresenter", button.Parent?.Attribute(XamlNamespace + "Name")?.Value);
        Assert.AreEqual("Dock_OverflowButton", button.Attribute(XamlNamespace + "Uid")?.Value);
        Assert.IsNotNull(button.Attribute("PointerEntered"));
        Assert.IsNotNull(button.Attribute("PointerExited"));
        Assert.IsNotNull(button.Attribute("Click"));
        Assert.IsNotNull(button.Attribute("PreviewKeyDown"));
        Assert.AreEqual("Collapsed", button.Attribute("Visibility")?.Value);

        var flyout = control.Descendants(PresentationNamespace + "Flyout").Single();
        Assert.AreEqual("False", flyout.Attribute("ShouldConstrainToRootBounds")?.Value);
        var list = flyout.Descendants(PresentationNamespace + "ListView").Single();
        Assert.IsNotNull(list.Attribute("ItemClick"));
        Assert.IsNotNull(list.Attribute("ContextRequested"));
        Assert.AreEqual(button.Attribute("PointerEntered")?.Value, list.Attribute("PointerEntered")?.Value);
        Assert.AreEqual(button.Attribute("PointerExited")?.Value, list.Attribute("PointerExited")?.Value);
        Assert.IsNotNull(list.Attribute("PreviewKeyDown"));
    }

    [DataTestMethod]
    [DataRow("Search", "Search", "")]
    [DataRow(" Files \r\n Open folder ", "Files", "Open folder")]
    [DataRow("Clock\nLocal time\nUTC", "Clock", "Local time\nUTC")]
    [DataRow("\nNotes\r\n", "Notes", "")]
    public void OverflowRowsSeparateTheCaptionAndPreserveTheFullAccessibleName(string label, string title, string subtitle)
    {
        var row = new Microsoft.CmdPal.UI.Controls.DockOverflowItem(label, null, null, null);
        Assert.AreEqual(title, row.Title);
        Assert.AreEqual(subtitle, row.Subtitle);
        Assert.AreEqual(label, row.ToString());
    }

    [TestMethod]
    public void CompressedDockPreviewKeepsAllIslandsAtIntrinsicWidth()
    {
        var control = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "DockContentControl.xaml"));
        var compressedHorizontal = control
            .Descendants(PresentationNamespace + "VisualState")
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "CompressedHorizontalState");
        var compressedVertical = control
            .Descendants(PresentationNamespace + "VisualState")
            .Single(element => element.Attribute(XamlNamespace + "Name")?.Value == "CompressedVerticalState");

        foreach (var target in new[] { "StartColumn.Width", "CenterColumn.Width", "EndColumn.Width" })
        {
            var setter = compressedHorizontal.Descendants(PresentationNamespace + "Setter")
                .Single(element => element.Attribute("Target")?.Value == target);
            Assert.AreEqual("Auto", setter.Attribute("Value")?.Value);
        }

        foreach (var target in new[] { "StartRow.Height", "CenterRow.Height", "EndRow.Height" })
        {
            var setter = compressedVertical.Descendants(PresentationNamespace + "Setter")
                .Single(element => element.Attribute("Target")?.Value == target);
            Assert.AreEqual("Auto", setter.Attribute("Value")?.Value);
        }
    }

    private static void AssertFontResources(XElement element, string prefix, string sizeRole = "", string weightRole = "")
    {
        foreach (var (property, role) in new[] { ("FontFamily", string.Empty), ("FontSize", sizeRole), ("FontWeight", weightRole) })
        {
            var value = element.Name == PresentationNamespace + "Style"
                ? element.Elements().Single(e => e.Attribute("Property")?.Value == property).Attribute("Value")
                : element.Attribute(property);
            Assert.AreEqual($"{{ThemeResource CmdPal.{prefix}{role}{property}}}", value?.Value, property);
        }
    }

    private static string GetTestAsset(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "SurfaceThemeResources", fileName);

    private static string GetThemeBuilderAsset(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "ThemeBuilderResources", fileName);

    private static void AssertResourcesExist(
        IReadOnlyCollection<string> actual,
        IEnumerable<string> expected,
        string? scope = null)
    {
        var missing = expected.Where(key => !actual.Contains(key, StringComparer.Ordinal)).ToList();
        Assert.IsEmpty(
            missing,
            $"Missing surface theme resources{(scope is null ? string.Empty : $" in {scope}")}: {string.Join(", ", missing)}");
    }

    private static void AssertNoDuplicateKeys(IEnumerable<string> keys, string? scope = null)
    {
        var duplicates = keys
            .GroupBy(key => key, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

        Assert.IsEmpty(
            duplicates,
            $"Duplicate surface theme resources{(scope is null ? string.Empty : $" in {scope}")}: {string.Join(", ", duplicates)}");
    }
}
