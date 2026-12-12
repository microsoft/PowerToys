// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Linq;
using Awake.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class FlyoutPresetTests
{
    [TestMethod]
    public void BuildPresets_WithoutCustomTrayTimes_UsesTheDefaultDurations()
    {
        IReadOnlyList<FlyoutPreset> presets = AwakeFlyoutViewModel.BuildPresets(null);

        CollectionAssert.AreEqual(new uint[] { 30, 60, 120 }, presets.Select(p => p.Minutes).ToArray());
    }

    [TestMethod]
    public void BuildPresets_WithCustomTrayTimes_KeepsThemAndFillsTheRestWithDefaults()
    {
        var customTrayTimes = new Dictionary<string, uint> { ["Lunch break"] = 5400, ["Quick call"] = 900 };

        IReadOnlyList<FlyoutPreset> presets = AwakeFlyoutViewModel.BuildPresets(customTrayTimes);

        CollectionAssert.AreEqual(new uint[] { 15, 30, 90 }, presets.Select(p => p.Minutes).ToArray());
        Assert.AreEqual("Quick call", presets[0].AccessibleName);
        Assert.AreEqual("Lunch break", presets[2].AccessibleName);
    }

    [TestMethod]
    public void BuildPresets_WithMoreThanThreeCustomTrayTimes_UsesTheShortestThree()
    {
        var customTrayTimes = new Dictionary<string, uint> { ["a"] = 14400, ["b"] = 600, ["c"] = 3600, ["d"] = 1200, ["partial"] = 90 };

        IReadOnlyList<FlyoutPreset> presets = AwakeFlyoutViewModel.BuildPresets(customTrayTimes);

        CollectionAssert.AreEqual(new uint[] { 10, 20, 60 }, presets.Select(p => p.Minutes).ToArray());
    }
}
