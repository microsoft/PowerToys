// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.UI;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public sealed class DockThemeSnapshotTests
{
    [TestMethod]
    public void ReloadAndFlyoutOnlyChangesDoNotTransitionTheDock()
    {
        var current = CreateSnapshot();
        Assert.IsTrue(current.HasSameAppearance(CreateSnapshot()));
        Assert.IsTrue(current.HasSameAppearance(CreateSnapshot(flyoutFont: new() { Family = "Verdana" })));
    }

    [TestMethod]
    public void SurfaceIslandMaterialAndModeChangesTransitionTheDock()
    {
        var current = CreateSnapshot();
        Assert.IsFalse(current.HasSameAppearance(CreateSnapshot(color: "#FF634471")));
        Assert.IsFalse(current.HasSameAppearance(CreateSnapshot(spacing: 14)));
        Assert.IsFalse(current.HasSameAppearance(CreateSnapshot(material: ThemeMaterialPreset.Acrylic)));
        Assert.IsFalse(current.HasSameAppearance(CreateSnapshot(mode: ElementTheme.Light)));
        Assert.IsFalse(current.HasSameAppearance(CreateSnapshot(imagePath: "forest.png")));
    }

    [TestMethod]
    public void ExplicitMaterialClearsThePreviousTransparentOverlayInTheSameUpdate()
    {
        var window = new DockWindowViewModel();
        var initial = CreateSnapshot();
        window.ApplyTheme(initial);
        Assert.IsTrue(window.ShowColorizationOverlay);
        Assert.AreEqual(initial.Tint, window.ColorizationColor);
        Assert.AreEqual(initial.TintIntensity, window.ColorizationOpacity);

        window.ApplyTheme(CreateSnapshot(material: ThemeMaterialPreset.Solid));
        Assert.IsFalse(window.ShowColorizationOverlay);
        Assert.IsFalse(window.ShowBackgroundImage);
    }

    private static DockThemeSnapshot CreateSnapshot(
        ThemeFontDefinition? flyoutFont = null,
        string color = "#FF202020",
        int spacing = 8,
        ThemeMaterialPreset material = ThemeMaterialPreset.Inherit,
        ElementTheme mode = ElementTheme.Dark,
        string? imagePath = null) => new()
        {
            Theme = mode,
            Surface = new() { BackgroundColor = color },
            Appearance = new() { Enabled = true, IslandSpacing = spacing },
            FlyoutFont = flyoutFont,
            Material = material,
            Tint = Color.FromArgb(255, 17, 34, 51),
            TintIntensity = 0.5f,
            Backdrop = DockBackdrop.Transparent,
            BackdropParameters = new(default, default, 0.5f, 0.3f),
            BackgroundImagePath = imagePath,
            BackgroundImageSource = null,
            BackgroundImageStretch = Stretch.Fill,
            BackgroundImageOpacity = 0.5,
            BackgroundBrightness = 0,
            BlurAmount = 0,
        };
}
