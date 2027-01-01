// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class ThemeFontResolverTests
{
    [TestMethod]
    public void MissingElementFamilyInheritsWithoutDiscardingTheOverride()
    {
        var theme = new ThemeFontDefinition
        {
            Family = "Georgia",
            Size = 18,
            Weight = 500,
            ItemSubtitle = new() { Family = "Unavailable", Weight = 300 },
            ItemTitle = new() { Family = "Consolas", Size = 20 },
        };
        var surface = ThemeFontResolver.ForSurface(theme, Installed);
        Assert.AreEqual(new ThemeFontResolver("Georgia", 18, 300), surface.ForElement(theme.ItemSubtitle, Installed));
        Assert.AreEqual(new ThemeFontResolver("Consolas", 20, 500), surface.ForElement(theme.ItemTitle, Installed));
        Assert.AreEqual("Unavailable", theme.ItemSubtitle.Family);
    }

    [TestMethod]
    public void MissingSurfaceFamilyFallsBackToThemeAndDoesNotMaskInstalledElement()
    {
        var surface = ThemeFontResolver.ForSurface(new() { Family = "Unavailable" }, Installed);
        Assert.AreEqual(default(ThemeFontResolver), surface.ForElement(null, Installed));
        Assert.AreEqual(new ThemeFontResolver("Consolas", null, null), surface.ForElement(new() { Family = "Consolas" }, Installed));
    }

    [TestMethod]
    [DataRow(10, null, 10)]
    [DataRow(14, null, 12)]
    [DataRow(14, 14, 14)]
    [DataRow(null, 11, 11)]
    public void CaptionReductionAppliesOnlyToInheritedSizes(int? size, int? customSize, int expected)
    {
        var surface = new ThemeFontResolver("Georgia", size, 400);
        var caption = surface.ForElement(new() { Size = customSize }, Installed, caption: true);
        Assert.AreEqual(expected, caption.Size);
    }

    [TestMethod]
    [DataRow(10, 22, true, 50)]
    [DataRow(21, 12, false, 48)]
    [DataRow(12, 12, true, 32)]
    [DataRow(16, 10, false, 44)]
    public void RowHeightAccommodatesBothLabels(int title, int subtitle, bool classic, int expected)
    {
        Assert.AreEqual((double)expected, ThemeFontResolver.RowHeight(new(null, title, null), new(null, subtitle, null), classic));
    }

    private static bool Installed(string name) => name is "Consolas" or "Georgia";
}
