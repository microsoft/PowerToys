// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public class ThemeModeTests
{
    [DataTestMethod]
    [DataRow(UserTheme.Default, UserTheme.Default, "day", "day", "night", "night")]
    [DataRow(UserTheme.Default, UserTheme.Light, "day", "day", "night", "day")]
    [DataRow(UserTheme.Dark, UserTheme.Default, "night", "day", "night", "night")]
    [DataRow(UserTheme.Light, UserTheme.Dark, "day", "night", "day", "night")]
    public void WindowsModeChangesRespectIndependentPaletteAndDockPreferences(
        UserTheme palette,
        UserTheme dock,
        string lightPalette,
        string lightDock,
        string darkPalette,
        string darkDock)
    {
        var settings = new SettingsModel
        {
            UseSeparateThemes = true,
            ActiveCustomThemeId = "day",
            DarkCustomThemeId = "night",
        };

        string? SelectedTheme(UserTheme preference, bool isSystemDark) =>
            settings.GetCustomThemeId(ThemeResourceCompiler.ResolveMode(preference, isSystemDark) == ElementTheme.Dark);

        Assert.AreEqual(lightPalette, SelectedTheme(palette, false));
        Assert.AreEqual(lightDock, SelectedTheme(dock, false));
        Assert.AreEqual(darkPalette, SelectedTheme(palette, true));
        Assert.AreEqual(darkDock, SelectedTheme(dock, true));
    }

    [TestMethod]
    public void SharedThemeKeepsItsIdAndChangesVariantWithWindows()
    {
        var settings = new SettingsModel { ActiveCustomThemeId = "shared" };
        var light = ThemeResourceCompiler.ResolveMode(UserTheme.Default, isSystemDark: false);
        var dark = ThemeResourceCompiler.ResolveMode(UserTheme.Default, isSystemDark: true);

        Assert.AreEqual(ElementTheme.Light, light);
        Assert.AreEqual(ElementTheme.Dark, dark);
        Assert.AreEqual("shared", settings.GetCustomThemeId(light == ElementTheme.Dark));
        Assert.AreEqual("shared", settings.GetCustomThemeId(dark == ElementTheme.Dark));
    }
}
