// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Xml.Linq;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class MotionPreferencesTests
{
    [DataTestMethod]
    [DataRow(false, true, true)]
    [DataRow(true, true, false)]
    [DataRow(false, false, false)]
    [DataRow(true, false, false)]
    public void AreAnimationsEnabled_RespectsUserAndSystemPreferences(
        bool disableAnimationsSetting,
        bool systemAnimationsEnabled,
        bool expected)
    {
        Assert.AreEqual(
            expected,
            MotionPreferences.AreAnimationsEnabled(disableAnimationsSetting, systemAnimationsEnabled));
    }

    [TestMethod]
    public void NavigationAndPaletteCanBeEnabledIndependently()
    {
        Assert.IsTrue(MotionPreferences.AreAnimationsEnabled(disableAnimationsSetting: false, systemAnimationsEnabled: true));
        Assert.IsFalse(MotionPreferences.ShouldFadePage(animatePageNavigation: false, systemAnimationsEnabled: true, withAnimation: true, isVisible: true));

        Assert.IsFalse(MotionPreferences.AreAnimationsEnabled(disableAnimationsSetting: true, systemAnimationsEnabled: true));
        Assert.IsTrue(MotionPreferences.ShouldFadePage(animatePageNavigation: true, systemAnimationsEnabled: true, withAnimation: true, isVisible: true));
    }

    [DataTestMethod]
    [DataRow(false, true, true)]
    [DataRow(true, false, true)]
    [DataRow(true, true, false)]
    public void PageFadeRespectsWindowsNavigationRequestAndWindowVisibility(bool systemAnimations, bool withAnimation, bool isVisible)
    {
        Assert.IsFalse(MotionPreferences.ShouldFadePage(true, systemAnimations, withAnimation, isVisible));
    }

    [TestMethod]
    public void PageNavigationDoesNotAnimateHeaderElementsIndependently()
    {
        var shell = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "ShellPage.xaml"));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var header = shell.Descendants().Single(element => element.Attribute(xaml + "Name")?.Value == "TopBarSurface");
        Assert.IsFalse(header.Descendants().Any(child => child.Name.LocalName is "Implicit.ShowAnimations" or "Implicit.HideAnimations" or "RepositionThemeTransition"));
        Assert.IsFalse(shell.Descendants().Any(child => child.Name.LocalName == "VisualTransition" && child.Attribute("To")?.Value == "SearchBarCollapsed"));

        var progress = header.Descendants().Single(element => element.Name.LocalName == "ProgressBar");
        Assert.AreEqual("Collapsed", progress.Attribute("Visibility")?.Value);
    }

    [TestMethod]
    public void DetailsDoNotHaveImplicitAnimationsThatBypassMotionPreferences()
    {
        var shell = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "ShellPage.xaml"));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var details = shell.Descendants().Single(element => element.Attribute(xaml + "Name")?.Value == "DetailsContent");
        Assert.IsFalse(details.Elements().Any(child => child.Name.LocalName is "Implicit.ShowAnimations" or "Implicit.HideAnimations"));
    }

    [DataTestMethod]
    [DataRow("ListView")]
    [DataRow("GridView")]
    public void ResultChangesKeepEmptyContainerTransitions(string view)
    {
        var results = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "UIControlResources", "ListItemsView.xaml"));
        var transitions = results.Descendants().Single(element => element.Name.LocalName == $"{view}.ItemContainerTransitions");
        var collection = transitions.Elements().Single();
        Assert.AreEqual("TransitionCollection", collection.Name.LocalName);
        Assert.IsFalse(collection.HasElements);
    }
}
