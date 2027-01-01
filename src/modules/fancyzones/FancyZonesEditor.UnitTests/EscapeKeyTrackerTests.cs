// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using FancyZonesEditor;

namespace UnitTestsFancyZonesEditor;

[TestClass]
public class EscapeKeyTrackerTests
{
    [TestMethod]
    public void DialogOpenOnKeyDown_UnhandledKeyDown_KeyUpWhileStillOpen_ReturnsHideDialog()
    {
        var tracker = new EscapeKeyTracker();
        tracker.OnEscapeKeyDown(isDialogOpen: true, isRepeat: false, isHandled: false);

        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.HideDialog,
            tracker.OnEscapeKeyUp(isDialogOpen: true));
    }

    [TestMethod]
    public void DialogOpenOnKeyDown_HandledKeyDown_KeyUpWhileStillOpen_ReturnsNone()
    {
        var tracker = new EscapeKeyTracker();
        tracker.OnEscapeKeyDown(isDialogOpen: true, isRepeat: false, isHandled: true);

        // Models ComboBox dropdown or ContentDialog handling KeyDown(Esc) with e.Handled = true.
        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.None,
            tracker.OnEscapeKeyUp(isDialogOpen: true));
    }

    [TestMethod]
    public void DialogOpenOnKeyDown_DialogClosesBeforeKeyUp_ReturnsNone()
    {
        var tracker = new EscapeKeyTracker();
        tracker.OnEscapeKeyDown(isDialogOpen: true, isRepeat: false, isHandled: false);

        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.None,
            tracker.OnEscapeKeyUp(isDialogOpen: false));

        tracker.OnEscapeKeyDown(isDialogOpen: true, isRepeat: false, isHandled: true);

        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.None,
            tracker.OnEscapeKeyUp(isDialogOpen: false));
    }

    [TestMethod]
    public void DialogOpenOnKeyDown_RepeatKeyDownAfterDialogCloses_StillReturnsNone()
    {
        var tracker = new EscapeKeyTracker();
        tracker.OnEscapeKeyDown(isDialogOpen: true, isRepeat: false, isHandled: true);
        tracker.OnEscapeKeyDown(isDialogOpen: false, isRepeat: true, isHandled: false);

        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.None,
            tracker.OnEscapeKeyUp(isDialogOpen: false));

        tracker.OnEscapeKeyDown(isDialogOpen: true, isRepeat: false, isHandled: false);
        tracker.OnEscapeKeyDown(isDialogOpen: false, isRepeat: true, isHandled: false);

        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.None,
            tracker.OnEscapeKeyUp(isDialogOpen: false));
    }

    [TestMethod]
    public void NoDialogOnKeyDown_UnhandledKeyDown_KeyUpWithNoDialog_ReturnsCloseWindow()
    {
        var tracker = new EscapeKeyTracker();
        tracker.OnEscapeKeyDown(isDialogOpen: false, isRepeat: false, isHandled: false);

        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.CloseWindow,
            tracker.OnEscapeKeyUp(isDialogOpen: false));
    }

    [TestMethod]
    public void NoDialogOnKeyDown_HandledKeyDown_KeyUpWithNoDialog_ReturnsNone()
    {
        var tracker = new EscapeKeyTracker();
        tracker.OnEscapeKeyDown(isDialogOpen: false, isRepeat: false, isHandled: true);

        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.None,
            tracker.OnEscapeKeyUp(isDialogOpen: false));
    }

    [TestMethod]
    public void KeyUpWithoutMatchingKeyDown_ReturnsNone()
    {
        var tracker = new EscapeKeyTracker();

        // Models ContextMenu / separate-popup routing where MainWindow does not receive KeyDown(Esc).
        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.None,
            tracker.OnEscapeKeyUp(isDialogOpen: true));
        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.None,
            tracker.OnEscapeKeyUp(isDialogOpen: false));
    }

    [TestMethod]
    public void Reset_ClearsPendingStateOnDeactivatedOrPreviewKeyDown()
    {
        var tracker = new EscapeKeyTracker();
        tracker.OnEscapeKeyDown(isDialogOpen: false, isRepeat: false, isHandled: false);
        tracker.Reset();

        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.None,
            tracker.OnEscapeKeyUp(isDialogOpen: false));

        tracker.OnEscapeKeyDown(isDialogOpen: true, isRepeat: false, isHandled: false);
        tracker.Reset();

        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.None,
            tracker.OnEscapeKeyUp(isDialogOpen: true));
    }

    [TestMethod]
    public void StaleDialogKeyDown_OverwrittenBySubsequentNonRepeatWindowKeyDown_ReturnsCloseWindow()
    {
        var tracker = new EscapeKeyTracker();
        tracker.OnEscapeKeyDown(isDialogOpen: true, isRepeat: false, isHandled: false);

        // Simulate lost KeyUp followed by a fresh non-repeat Escape press with no dialog open.
        tracker.Reset();
        tracker.OnEscapeKeyDown(isDialogOpen: false, isRepeat: false, isHandled: false);

        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.CloseWindow,
            tracker.OnEscapeKeyUp(isDialogOpen: false));
    }

    [TestMethod]
    public void WindowKeyDown_DialogOpensBeforeKeyUp_ReturnsNone()
    {
        var tracker = new EscapeKeyTracker();
        tracker.OnEscapeKeyDown(isDialogOpen: false, isRepeat: false, isHandled: false);

        Assert.AreEqual(
            EscapeKeyTracker.EscapeKeyAction.None,
            tracker.OnEscapeKeyUp(isDialogOpen: true));
    }
}
