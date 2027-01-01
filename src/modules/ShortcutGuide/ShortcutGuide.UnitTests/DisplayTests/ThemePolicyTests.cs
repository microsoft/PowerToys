// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ShortcutGuide.Helpers;

namespace ShortcutGuide.UnitTests.DisplayTests;

[TestClass]
public sealed class ThemePolicyTests
{
    [TestMethod]
    [DataRow("dark", ElementTheme.Dark)]
    [DataRow("light", ElementTheme.Light)]
    [DataRow("system", ElementTheme.Default)]
    public void GetRequestedTheme_KnownSetting_ReturnsTheme(string setting, ElementTheme expected)
    {
        Assert.AreEqual(expected, ThemePolicy.GetRequestedTheme(setting));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("blue")]
    public void GetRequestedTheme_UnknownSetting_ReturnsNull(string setting)
    {
        Assert.IsNull(ThemePolicy.GetRequestedTheme(setting));
    }
}
