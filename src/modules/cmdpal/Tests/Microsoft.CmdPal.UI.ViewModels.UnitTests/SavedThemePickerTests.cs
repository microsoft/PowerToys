// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Text.Json;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public sealed class SavedThemePickerTests
{
    [TestMethod]
    public void SharedSelection_RetainsExistingSettingsFormatAndSupportsBuiltInForOneMode()
    {
        var type = JsonSerializationContext.Default.SettingsModel;
        var shared = JsonSerializer.Deserialize("""{"ActiveCustomThemeId":"forest"}""", type)!;
        Assert.AreEqual("forest", shared.GetCustomThemeId(dark: false));
        Assert.AreEqual("forest", shared.GetCustomThemeId(dark: true));
        var json = JsonSerializer.SerializeToElement(shared, type);
        Assert.IsFalse(json.TryGetProperty(nameof(SettingsModel.UseSeparateThemes), out _));
        Assert.IsFalse(json.TryGetProperty(nameof(SettingsModel.DarkCustomThemeId), out _));

        var split = shared.WithSeparateThemes(enabled: true, isDark: true).WithCustomTheme(dark: true, id: null);
        var restored = JsonSerializer.Deserialize(JsonSerializer.Serialize(split, type), type)!;
        Assert.IsTrue(restored.UseSeparateThemes);
        Assert.AreEqual("forest", restored.GetCustomThemeId(dark: false));
        Assert.IsNull(restored.GetCustomThemeId(dark: true));
    }

    [DataTestMethod]
    [DataRow(UserTheme.Light, "forest")]
    [DataRow(UserTheme.Dark, "ocean")]
    public void SeparateSelections_StartSharedAndMergeUsingTheCurrentPalette(UserTheme mode, string expected)
    {
        var settings = CreateSettings(new SettingsModel { Theme = mode, ActiveCustomThemeId = "forest" });
        using var picker = new SavedThemePickerViewModel(settings.Object, CreateCatalog().Object, Mock.Of<IThemeService>(), "Built-in");
        picker.UseSeparateThemes = true;
        Assert.AreEqual(1, picker.LightSelectedIndex);
        Assert.AreEqual(1, picker.DarkSelectedIndex);

        picker.DarkSelectedIndex = 2;
        picker.LightSelectedIndex = 0;
        Assert.IsNull(settings.Object.Settings.ActiveCustomThemeId);
        Assert.AreEqual("ocean", settings.Object.Settings.DarkCustomThemeId);
        picker.LightSelectedIndex = 1;
        picker.UseSeparateThemes = true;
        Assert.AreEqual(expected, picker.ActiveThemeId);

        picker.UseSeparateThemes = false;
        Assert.AreEqual(expected, settings.Object.Settings.ActiveCustomThemeId);
        Assert.IsNull(settings.Object.Settings.DarkCustomThemeId);
        Assert.AreEqual(expected, settings.Object.Settings.GetCustomThemeId(dark: true));
        Assert.IsFalse(settings.Object.Settings.UseSeparateThemes);
    }

    [TestMethod]
    public void SharedGallery_FollowsTheColorModeOfTheSelectedSurface()
    {
        var settings = CreateSettings(new SettingsModel
        {
            Theme = UserTheme.Light,
            DockSettings = new DockSettings { Theme = UserTheme.Dark },
        });
        using var picker = new SavedThemePickerViewModel(settings.Object, CreateCatalog().Object, Mock.Of<IThemeService>(), "Built-in");

        picker.PreviewDark = true;
        Assert.IsFalse(picker.PreviewDark);
        picker.Target = ThemeTarget.Dock;
        Assert.IsTrue(picker.PreviewDark);
        picker.Target = ThemeTarget.Flyout;
        Assert.IsTrue(picker.PreviewDark);
        picker.Target = ThemeTarget.Palette;
        Assert.IsFalse(picker.PreviewDark);
        settings.Verify(s => s.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()), Times.Never);
    }

    [TestMethod]
    public void SeparateAssignments_OnlyChangeTheChosenThemeAndReleaseThePreviewWhenMerged()
    {
        var original = new SettingsModel
        {
            UseSeparateThemes = true,
            ActiveCustomThemeId = "forest",
            Theme = UserTheme.Light,
            DockSettings = new DockSettings { Theme = UserTheme.Dark },
        };
        var settings = CreateSettings(original);
        using var picker = new SavedThemePickerViewModel(settings.Object, CreateCatalog().Object, Mock.Of<IThemeService>(), "Built-in");

        picker.PreviewDark = true;
        settings.Verify(s => s.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()), Times.Never);
        picker.Apply("ocean");
        Assert.AreEqual(ThemeSelection.All("forest"), picker.GetSelection(false));
        Assert.AreEqual(ThemeSelection.All("ocean"), picker.GetSelection(true));
        Assert.AreEqual(original.Theme, settings.Object.Settings.Theme);
        Assert.AreEqual(original.DockSettings, settings.Object.Settings.DockSettings);

        picker.UseSeparateThemes = false;
        Assert.IsFalse(picker.PreviewDark);
        Assert.AreEqual(ThemeSelection.All("ocean"), picker.Selection);
        picker.Undo();
        Assert.IsTrue(picker.UseSeparateThemes);
        Assert.AreEqual(ThemeSelection.All("forest"), picker.Selection);
    }

    [TestMethod]
    public void Builder_UsesTheSurfacePreferenceUnlessEditingASeparateAssignment()
    {
        var settings = CreateSettings(new SettingsModel
        {
            Theme = UserTheme.Default,
            DockSettings = new DockSettings { Theme = UserTheme.Dark },
        });
        using var picker = new SavedThemePickerViewModel(settings.Object, CreateCatalog().Object, Mock.Of<IThemeService>(), "Built-in");

        Assert.IsNull(picker.BuilderDark);
        picker.Target = ThemeTarget.Dock;
        Assert.AreEqual(true, picker.BuilderDark);
        picker.Target = ThemeTarget.Flyout;
        Assert.AreEqual(true, picker.BuilderDark);
        picker.UseSeparateThemes = true;
        picker.PreviewDark = false;
        Assert.AreEqual(false, picker.BuilderDark);
        picker.Target = ThemeTarget.Palette;
        Assert.AreEqual(false, picker.BuilderDark);
        picker.PreviewDark = true;
        Assert.AreEqual(true, picker.BuilderDark);
        picker.UseSeparateThemes = false;
        Assert.IsNull(picker.BuilderDark);
    }

    [TestMethod]
    public void FollowWindows_ClearsBothModeOverridesAndPreservesSelectionsAndDockLayout()
    {
        var original = new SettingsModel
        {
            UseSeparateThemes = true,
            ActiveCustomThemeId = "forest",
            DarkCustomThemeId = "ocean",
            Theme = UserTheme.Dark,
            DockSettings = new DockSettings { Theme = UserTheme.Light, AutoHide = true },
        };
        var settings = CreateSettings(original);
        using var picker = new SavedThemePickerViewModel(settings.Object, CreateCatalog().Object, Mock.Of<IThemeService>(), "Built-in");
        Assert.IsTrue(picker.HasPinnedMode);
        picker.FollowWindowsCommand.Execute(null);

        Assert.IsFalse(picker.HasPinnedMode);
        Assert.AreEqual(original with { Theme = UserTheme.Default, DockSettings = original.DockSettings with { Theme = UserTheme.Default } }, settings.Object.Settings);
        settings.Verify(service => service.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), true), Times.Once);
    }

    [TestMethod]
    public void SystemAndCatalogChanges_RefreshSelectionsWithoutWritingTransientValuesBack()
    {
        var settings = CreateSettings(new SettingsModel { UseSeparateThemes = true, ActiveCustomThemeId = "forest", DarkCustomThemeId = "ocean" });
        var service = new Mock<IThemeService>();
        service.SetupGet(s => s.Current).Returns(Snapshot(ElementTheme.Light));
        var catalog = CreateCatalog();
        using var picker = new SavedThemePickerViewModel(settings.Object, catalog.Object, service.Object, "Built-in");
        Assert.AreEqual("forest", picker.ActiveThemeId);
        Assert.IsFalse(picker.PreviewDark);
        string? active = null;
        picker.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(picker.ActiveThemeId))
            {
                active = picker.ActiveThemeId;
            }
            else if (args.PropertyName == nameof(picker.Names))
            {
                picker.LightSelectedIndex = 0;
                picker.DarkSelectedIndex = -1;
            }
        };

        service.SetupGet(s => s.Current).Returns(Snapshot(ElementTheme.Dark));
        var themes = catalog.Object.Catalog.Themes;
        catalog.SetupGet(c => c.Catalog).Returns(new ThemeCatalog { Themes = [themes[1], themes[0]] });
        service.Raise(s => s.ThemeChanged += null, new ThemeChangedEventArgs());
        Assert.AreEqual("ocean", active);
        Assert.IsTrue(picker.PreviewDark);
        Assert.AreEqual(2, picker.LightSelectedIndex);
        Assert.AreEqual(1, picker.DarkSelectedIndex);
        settings.Verify(s => s.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()), Times.Never);
    }

    private static Mock<ISettingsService> CreateSettings(SettingsModel model)
    {
        var settings = new Mock<ISettingsService>();
        settings.SetupGet(s => s.Settings).Returns(() => model);
        settings.Setup(s => s.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()))
            .Callback<Func<SettingsModel, SettingsModel>, bool>((update, _) => model = update(model));
        return settings;
    }

    private static Mock<IThemeCatalogService> CreateCatalog()
    {
        var catalog = new Mock<IThemeCatalogService>();
        var forest = new ThemeDefinition { Id = "forest", Name = "Forest" };
        var ocean = new ThemeDefinition { Id = "ocean", Name = "Ocean" };
        catalog.SetupGet(c => c.Catalog).Returns(new ThemeCatalog { Themes = [forest, ocean] });
        catalog.Setup(c => c.TryGetTheme(It.IsAny<string>(), out It.Ref<ThemeDefinition?>.IsAny)).Returns(true);
        return catalog;
    }

    private static ThemeSnapshot Snapshot(ElementTheme theme) => new()
    {
        Theme = theme,
        Tint = default,
        TintIntensity = 0,
        BackgroundImageSource = null,
        BackgroundImageStretch = default,
        BackgroundImageOpacity = 0,
        BackdropParameters = new BackdropParameters(default, default, 0, 0),
        BackdropOpacity = 0,
        BlurAmount = 0,
        BackgroundBrightness = 0,
        HasColorization = false,
    };
}
