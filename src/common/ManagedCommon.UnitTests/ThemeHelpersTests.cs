// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ManagedCommon.UnitTests;

[TestClass]
public sealed class ThemeHelpersTests
{
    [TestMethod]
    public void ParseAppThemeReturnsDarkForZero()
    {
        Assert.AreEqual(AppTheme.Dark, ThemeHelpers.ParseAppTheme(0));
    }

    [TestMethod]
    public void ParseAppThemeReturnsLightForOne()
    {
        Assert.AreEqual(AppTheme.Light, ThemeHelpers.ParseAppTheme(1));
    }

    [TestMethod]
    public void ParseAppThemeReturnsLightForNull()
    {
        Assert.AreEqual(AppTheme.Light, ThemeHelpers.ParseAppTheme(null));
    }

    [TestMethod]
    public void ParseAppThemeReturnsLightForNonIntOrUnexpectedValues()
    {
        Assert.AreEqual(AppTheme.Light, ThemeHelpers.ParseAppTheme("0"));
        Assert.AreEqual(AppTheme.Light, ThemeHelpers.ParseAppTheme(0L));
        Assert.AreEqual(AppTheme.Light, ThemeHelpers.ParseAppTheme(2));
        Assert.AreEqual(AppTheme.Light, ThemeHelpers.ParseAppTheme(new object()));
    }

    [TestMethod]
    public void GetWindowsBaseColorMapsAppTheme()
    {
        Assert.AreEqual("Dark", ThemeHelpers.GetWindowsBaseColor(AppTheme.Dark));
        Assert.AreEqual("Light", ThemeHelpers.GetWindowsBaseColor(AppTheme.Light));
    }

    [TestMethod]
    public void GetWindowsBaseColorReturnsValidValue()
    {
        string baseColor = ThemeHelpers.GetWindowsBaseColor();
        Assert.IsTrue(baseColor == "Dark" || baseColor == "Light");
    }
}
