// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.UI.Models;

namespace Peek.UI.UnitTests;

[TestClass]
public sealed class PreviewPlacementStateTests
{
    private static readonly bool[] FirstThenSwitches = [false, true, true];
    private static readonly bool[] FirstOnly = [false];
    private static readonly bool[] SwitchThenReopen = [true, false];

    [TestMethod]
    public void UnpinnedFirstPreviewCentersAndSwitchesKeepCenter()
    {
        var state = new PreviewPlacementState();
        var requests = new List<bool>();
        state.ApplyPreviewSize(false, requests.Add);
        state.ApplyPreviewSize(false, requests.Add);
        state.ApplyPreviewSize(false, requests.Add);
        CollectionAssert.AreEqual(FirstThenSwitches, requests);
    }

    [TestMethod]
    public void PinSwitchAndReopenNeverRequestPositionOrSizeChanges()
    {
        var state = new PreviewPlacementState();
        var requests = new List<bool>();
        state.ApplyPreviewSize(false, requests.Add);
        state.ApplyPreviewSize(true, requests.Add);
        state.ApplyPreviewSize(true, requests.Add);
        state.Reset();
        state.ApplyPreviewSize(true, requests.Add);
        CollectionAssert.AreEqual(FirstOnly, requests);
    }

    [TestMethod]
    public void UnpinSwitchKeepsCenterButUnpinReopenCentersAgain()
    {
        var state = new PreviewPlacementState();
        var requests = new List<bool>();
        state.ApplyPreviewSize(true, requests.Add);
        state.ApplyPreviewSize(false, requests.Add);
        state.Reset();
        state.ApplyPreviewSize(false, requests.Add);
        CollectionAssert.AreEqual(SwitchThenReopen, requests);
    }

    [TestMethod]
    public void FailedPlacementDoesNotMarkSessionPositioned()
    {
        var state = new PreviewPlacementState();
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            state.ApplyPreviewSize(false, _ => throw new InvalidOperationException("Controlled placement failure")));
        var requests = new List<bool>();
        state.ApplyPreviewSize(false, requests.Add);
        CollectionAssert.AreEqual(FirstOnly, requests);
    }
}
