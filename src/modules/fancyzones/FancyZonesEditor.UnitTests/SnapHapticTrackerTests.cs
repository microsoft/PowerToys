// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using FancyZonesEditor;

namespace UnitTestsFancyZonesEditor;

[TestClass]
public class SnapHapticTrackerTests
{
    [TestMethod]
    public void EnteringSnapPulsesOnce()
    {
        var tracker = new SnapHapticTracker();
        Assert.IsFalse(tracker.Update(null, null));
        Assert.IsTrue(tracker.Update(100, null));
        Assert.IsFalse(tracker.Update(100, null));
    }

    [TestMethod]
    public void MovingToAnotherSnapPulsesAgain()
    {
        var tracker = new SnapHapticTracker();
        Assert.IsTrue(tracker.Update(100, null));
        Assert.IsTrue(tracker.Update(200, null));
    }

    [TestMethod]
    public void LeavingAndReenteringSameSnapPulsesAgain()
    {
        var tracker = new SnapHapticTracker();
        Assert.IsTrue(tracker.Update(null, 50));
        Assert.IsFalse(tracker.Update(null, null));
        Assert.IsTrue(tracker.Update(null, 50));
    }

    [TestMethod]
    public void BothAxesSnappingTogetherPulsesOnce()
    {
        var tracker = new SnapHapticTracker();
        Assert.IsTrue(tracker.Update(100, 50));
        Assert.IsFalse(tracker.Update(100, 50));
    }

    [TestMethod]
    public void SecondAxisSnappingWhileFirstStaysPulses()
    {
        var tracker = new SnapHapticTracker();
        Assert.IsTrue(tracker.Update(100, null));
        Assert.IsTrue(tracker.Update(100, 50));
    }

    [TestMethod]
    public void ResetForgetsCurrentSnap()
    {
        var tracker = new SnapHapticTracker();
        Assert.IsTrue(tracker.Update(100, 50));
        tracker.Reset();
        Assert.IsTrue(tracker.Update(100, 50));
    }
}
