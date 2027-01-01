// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class CompactModeLayoutTests
{
    [TestMethod]
    public void ContentHeight_HoldsThePreviousHeightUntilTheLatestMeasurementSettles()
    {
        var sizing = new CompactContentHeight();
        Assert.IsTrue(sizing.Observe(88, 448));
        Assert.AreEqual(448d, sizing.GetHeight(448));
        Assert.IsTrue(sizing.Observe(180, 448));
        Assert.IsFalse(sizing.Observe(180.2, 448));
        Assert.AreEqual(448d, sizing.GetHeight(448));
        Assert.IsTrue(sizing.TryCommit());
        Assert.AreEqual(180d, sizing.GetHeight(448));

        Assert.IsTrue(sizing.Observe(256, 448));
        Assert.AreEqual(180d, sizing.GetHeight(448));
        Assert.IsTrue(sizing.TryCommit());
        Assert.AreEqual(256d, sizing.GetHeight(448));
        Assert.IsFalse(sizing.TryCommit());
    }

    [TestMethod]
    public void ContentHeight_LoadingCancelsPendingResizeAndBackRestoresTheExpandedPage()
    {
        var sizing = new CompactContentHeight();
        Assert.IsTrue(sizing.Observe(180, 448));
        sizing.Cancel();
        Assert.IsFalse(sizing.TryCommit());
        Assert.AreEqual(448d, sizing.GetHeight(448));

        Assert.IsTrue(sizing.Observe(180, 448));
        Assert.IsTrue(sizing.TryCommit());
        Assert.IsTrue(sizing.Observe(88, 448));
        sizing.Cancel();
        Assert.AreEqual(180d, sizing.GetHeight(448));
        Assert.IsTrue(sizing.Observe(240, 448));
        Assert.IsTrue(sizing.Reset());
        Assert.IsFalse(sizing.TryCommit());
        Assert.AreEqual(448d, sizing.GetHeight(448));
        Assert.IsFalse(sizing.Reset());
    }

    [TestMethod]
    public void ContentHeight_IgnoresTransientMeasurementsAndFitsWithinTheViewport()
    {
        var sizing = new CompactContentHeight();
        Assert.IsFalse(sizing.Observe(600, 448));
        Assert.IsTrue(sizing.Observe(180, 448));
        Assert.IsFalse(sizing.Observe(448, 448));
        Assert.IsFalse(sizing.TryCommit());
        Assert.IsTrue(sizing.Observe(180, 448));
        Assert.IsTrue(sizing.TryCommit());
        Assert.AreEqual(160d, sizing.GetHeight(160));
        Assert.IsFalse(sizing.Observe(160, 160));
        Assert.IsFalse(sizing.Observe(0, 448));
        Assert.IsTrue(sizing.Observe(600, 448));
        Assert.IsFalse(sizing.Observe(700, 448));
        Assert.IsTrue(sizing.TryCommit());
        Assert.AreEqual(448d, sizing.GetHeight(448));
    }

    [DataTestMethod]
    [DataRow(56.0, 448.0)]
    [DataRow(448.0, 56.0)]
    [DataRow(448.0, 180.0)]
    [DataRow(180.0, 448.0)]
    public void Resize_StalledFramesStillShowIntermediateHeights(double from, double to)
    {
        var resize = new CompactResize(from, to, TimeSpan.FromMilliseconds(140));
        Assert.AreEqual(to < from, resize.IsCollapsing);
        var previous = from;
        for (var i = 0; i < 5; i++)
        {
            Assert.IsFalse(resize.IsComplete);
            var height = resize.Advance(TimeSpan.FromMilliseconds(200));
            Assert.IsTrue(Math.Abs(height - to) < Math.Abs(previous - to));
            Assert.IsTrue(Math.Abs(height - previous) < Math.Abs(to - from) / 3);
            previous = height;
        }

        Assert.IsTrue(resize.IsComplete);
        Assert.AreEqual(to, previous);
    }

    [TestMethod]
    public void Resize_RecognizesTheSameTargetAfterLayoutRounding()
    {
        var resize = new CompactResize(448, 210.5, TimeSpan.FromMilliseconds(140));
        resize.Advance(TimeSpan.FromMilliseconds(16));
        Assert.IsTrue(resize.HasTarget(210));
        Assert.IsTrue(resize.HasTarget(211));
        Assert.IsFalse(resize.HasTarget(184));
        Assert.IsFalse(resize.HasTarget(448));
    }

    [TestMethod]
    public void Resize_UsesElapsedTimeAndReversesFromTheRenderedHeight()
    {
        var duration = TimeSpan.FromMilliseconds(140);
        var expand = new CompactResize(56, 448, duration);
        var height = expand.Advance(TimeSpan.Zero);
        Assert.AreEqual(56, height);
        for (var i = 0; i < 5; i++)
        {
            height = expand.Advance(TimeSpan.FromMilliseconds(14));
        }

        Assert.AreEqual(252, height, 0.001);
        var collapse = new CompactResize(height, 56, duration);
        Assert.AreEqual(height, collapse.Advance(TimeSpan.Zero));
        Assert.IsTrue(collapse.Advance(TimeSpan.FromMilliseconds(14)) < height);
        Assert.AreEqual(56, new CompactResize(height, 56, TimeSpan.Zero).Advance(TimeSpan.Zero));
    }

    [DataTestMethod]
    [DataRow(true, true, false, true, true)]
    [DataRow(true, false, true, true, false)]
    [DataRow(true, true, true, true, false)]
    [DataRow(true, false, false, true, false)]
    [DataRow(false, true, false, true, false)]
    [DataRow(true, true, false, false, false)]
    public void ShouldDebounceCollapse_OnlyDelaysVisibleSearchCollapse(
        bool isSearchUpdate,
        bool isExpanded,
        bool requestedExpanded,
        bool isVisible,
        bool expected)
    {
        Assert.AreEqual(
            expected,
            CompactModeLayout.ShouldDebounceCollapse(isSearchUpdate, isExpanded, requestedExpanded, isVisible));
    }

    [DataTestMethod]
    [DataRow(true, true, false, true)]
    [DataRow(true, false, true, false)]
    [DataRow(false, false, true, true)]
    [DataRow(false, false, false, false)]
    public void ShouldUpdateForPageChange_PreservesManuallyExpandedRootPage(
        bool isRootPage,
        bool queryChanged,
        bool contentChanged,
        bool expected)
    {
        Assert.AreEqual(
            expected,
            CompactModeLayout.ShouldUpdateForPageChange(isRootPage, queryChanged, contentChanged));
    }

    [DataTestMethod]
    [DataRow(false, false, true, false, false, false, true)]
    [DataRow(true, true, true, false, false, false, true)]
    [DataRow(true, false, false, false, true, false, false)]
    [DataRow(true, false, true, false, true, false, true)]
    [DataRow(true, false, true, false, false, false, false)]
    [DataRow(true, false, true, false, false, true, true)]
    [DataRow(true, false, true, true, false, false, true)]
    public void ShouldExpand_UsesPageVisibilityState(
        bool compactMode,
        bool isTransient,
        bool isNested,
        bool hasQuery,
        bool hasPageContent,
        bool isPageLoading,
        bool expected)
    {
        Assert.AreEqual(
            expected,
            CompactModeLayout.ShouldExpand(compactMode, isTransient, isNested, hasQuery, hasPageContent, isPageLoading));
    }
}
