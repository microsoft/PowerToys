// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Common.Services;
using static PowerDisplay.Common.Services.PowerDisplayFlyoutState;

namespace PowerDisplay.UnitTests;

[TestClass]
public sealed class PowerDisplayFlyoutStateTests
{
    private static readonly TrayIconBounds PinnedIconBounds = new(1846, 1780, 1910, 1876);
    private static readonly TrayIconBounds OverflowIconBounds = new(1855, 1666, 1935, 1746);

    [TestMethod]
    public void RequestShow_FromClosed_PreservesTriggerSource()
    {
        var state = new PowerDisplayFlyoutState();

        var trayCommand = state.RequestShow(TriggerSource.TrayIcon);
        Assert.AreEqual(new Command(FlyoutAction.Show, TriggerSource.TrayIcon), trayCommand);

        var cursorCommand = state.RequestShow(TriggerSource.CursorWorkArea);
        Assert.AreEqual(new Command(FlyoutAction.Show, TriggerSource.CursorWorkArea), cursorCommand);
    }

    [TestMethod]
    public void RequestShow_WhileOpen_DoesNotRestartAnimation()
    {
        var state = new PowerDisplayFlyoutState();

        Assert.AreEqual(FlyoutAction.Show, state.RequestShow(TriggerSource.CursorWorkArea).Action);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);

        Assert.AreEqual(FlyoutAction.None, state.RequestShow(TriggerSource.TrayIcon).Action);
    }

    [TestMethod]
    public void RequestToggle_AlternatesBetweenShowAndHide()
    {
        var state = new PowerDisplayFlyoutState();

        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.CursorWorkArea),
            state.RequestToggle(TriggerSource.CursorWorkArea));
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);

        Assert.AreEqual(
            new Command(FlyoutAction.Hide),
            state.RequestToggle(TriggerSource.CursorWorkArea));
        state.OnTransitionStateChanged(TransitionState.Closing, 300);
        state.OnTransitionStateChanged(TransitionState.Closed, 400);

        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.TrayIcon),
            state.RequestToggle(TriggerSource.TrayIcon));
    }

    [TestMethod]
    public void RequestToggle_DuringOpening_ForwardsHide()
    {
        var state = new PowerDisplayFlyoutState();

        Assert.AreEqual(FlyoutAction.Show, state.RequestToggle(TriggerSource.CursorWorkArea).Action);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);

        Assert.AreEqual(FlyoutAction.Hide, state.RequestToggle(TriggerSource.CursorWorkArea).Action);
    }

    [TestMethod]
    public void RequestToggle_TwiceDuringOpening_CancelsDeferredHide()
    {
        var state = new PowerDisplayFlyoutState();

        Assert.AreEqual(FlyoutAction.Show, state.RequestToggle(TriggerSource.CursorWorkArea).Action);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);

        Assert.AreEqual(FlyoutAction.Hide, state.RequestToggle(TriggerSource.CursorWorkArea).Action);
        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.TrayIcon),
            state.RequestToggle(TriggerSource.TrayIcon));
        Assert.AreEqual(FlyoutAction.Hide, state.RequestToggle(TriggerSource.CursorWorkArea).Action);
    }

    [TestMethod]
    public void RequestShow_DuringOpening_ForwardsShowToCancelDeferredHide()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        Assert.AreEqual(FlyoutAction.Hide, state.RequestHide().Action);

        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.CursorWorkArea),
            state.RequestShow(TriggerSource.CursorWorkArea));
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        Assert.AreEqual(FlyoutAction.None, state.RequestShow(TriggerSource.CursorWorkArea).Action);
    }

    [TestMethod]
    public void NativeDeactivationDuringOpening_SettlesClosedAndAllowsNextShow()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);

        // DesktopFlyouts 4.0 defers focus-loss Hide() until opening finishes, skipping Open completely.
        state.OnTransitionStateChanged(TransitionState.Closing, 200);
        Assert.IsNull(state.OnTransitionStateChanged(TransitionState.Closed, 300));

        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.TrayIcon),
            state.RequestShow(TriggerSource.TrayIcon));
    }

    [TestMethod]
    public void RequestShow_DuringClosing_CoalescesWithLatestTriggerSourceWhenClosed()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300);

        // Explicit show requests coalesce and preserve the latest trigger source.
        Assert.AreEqual(FlyoutAction.None, state.RequestShow(TriggerSource.TrayIcon).Action);
        Assert.AreEqual(FlyoutAction.None, state.RequestShow(TriggerSource.CursorWorkArea).Action);

        var generation = state.OnTransitionStateChanged(TransitionState.Closed, 400);
        Assert.IsNotNull(generation);

        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.CursorWorkArea),
            state.ConsumePendingReopen(generation.Value));
        Assert.AreEqual(FlyoutAction.None, state.ConsumePendingReopen(generation.Value).Action);
    }

    [TestMethod]
    public void RequestToggle_OnceDuringClosing_ReplaysWithTriggerSourceWhenClosed()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300);

        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.TrayIcon).Action);

        var generation = state.OnTransitionStateChanged(TransitionState.Closed, 400);
        Assert.IsNotNull(generation);

        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.TrayIcon),
            state.ConsumePendingReopen(generation.Value));
    }

    [TestMethod]
    public void RequestToggle_TwiceDuringClosing_CancelsReopenAndStaysClosed()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300);

        // First toggle queues a reopen; second toggle flips requested visibility back to closed.
        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.TrayIcon).Action);
        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.CursorWorkArea).Action);

        Assert.IsNull(state.OnTransitionStateChanged(TransitionState.Closed, 400));
    }

    [TestMethod]
    public void RequestToggle_ThreeTimesDuringClosing_ReplaysWithLatestTriggerSource()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300);

        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.TrayIcon).Action);
        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.CursorWorkArea).Action);
        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.TrayIcon).Action);

        var generation = state.OnTransitionStateChanged(TransitionState.Closed, 400);
        Assert.IsNotNull(generation);
        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.TrayIcon),
            state.ConsumePendingReopen(generation.Value));
    }

    [TestMethod]
    public void RequestToggle_InClosedGapBeforeReplay_CancelsQueuedReopen()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300);
        state.RequestToggle(TriggerSource.TrayIcon);

        var generation = state.OnTransitionStateChanged(TransitionState.Closed, 400);
        Assert.IsNotNull(generation);

        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.CursorWorkArea).Action);
        Assert.AreEqual(FlyoutAction.None, state.ConsumePendingReopen(generation.Value).Action);
    }

    [TestMethod]
    public void HideDuringClosing_CancelsPendingReopen()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300);

        Assert.AreEqual(FlyoutAction.None, state.RequestShow(TriggerSource.TrayIcon).Action);
        Assert.AreEqual(FlyoutAction.None, state.RequestHide().Action);
        Assert.IsNull(state.OnTransitionStateChanged(TransitionState.Closed, 400));
    }

    [TestMethod]
    public void HideInClosedGapBeforeReplay_CancelsQueuedReopen()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300);
        state.RequestShow(TriggerSource.TrayIcon);

        var generation = state.OnTransitionStateChanged(TransitionState.Closed, 400);
        Assert.IsNotNull(generation);

        Assert.AreEqual(FlyoutAction.None, state.RequestHide().Action);
        Assert.AreEqual(FlyoutAction.None, state.ConsumePendingReopen(generation.Value).Action);
    }

    [TestMethod]
    public void DirectShowInClosedGapBeforeReplay_SupersedesQueuedReopen()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300);
        state.RequestShow(TriggerSource.TrayIcon);

        var generation = state.OnTransitionStateChanged(TransitionState.Closed, 400);
        Assert.IsNotNull(generation);

        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.CursorWorkArea),
            state.RequestShow(TriggerSource.CursorWorkArea));
        Assert.AreEqual(FlyoutAction.None, state.ConsumePendingReopen(generation.Value).Action);
    }

    [TestMethod]
    public void TrayLeftButtonDown_WhileOpen_SuppressesButtonUpAndHides()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);

        var result = state.HandleTrayLeftButtonDown(300);
        Assert.IsTrue(result.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.Hide, result.FlyoutCommand.Action);
    }

    [TestMethod]
    public void TrayLeftButtonDown_WhileOpeningWithPendingHide_AllowsButtonUpToCancelHide()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);

        // Explicit hide (e.g., Escape or hotkey) is pending while Opening is still animating.
        Assert.AreEqual(FlyoutAction.Hide, state.RequestHide().Action);

        // Clicking the tray icon must not re-hide or swallow WM_LBUTTONUP.
        var press = state.HandleTrayLeftButtonDown(140);
        Assert.IsFalse(press.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, press.FlyoutCommand.Action);

        // Matching WM_LBUTTONUP toggles back to visible and cancels DesktopFlyout's deferred hide.
        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.TrayIcon),
            state.RequestToggle(TriggerSource.TrayIcon));
    }

    [TestMethod]
    public void TrayLeftButtonDown_WhileOpeningWithPendingHide_ReopensIfClosingStartsBeforeButtonUp()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        Assert.AreEqual(FlyoutAction.Hide, state.RequestHide().Action);

        var press = state.HandleTrayLeftButtonDown(140);
        Assert.IsFalse(press.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, press.FlyoutCommand.Action);

        // Opening finishes and enters Closing before WM_LBUTTONUP arrives.
        state.OnTransitionStateChanged(TransitionState.Closing, 160, PinnedIconBounds);
        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.TrayIcon).Action);

        var generation = state.OnTransitionStateChanged(TransitionState.Closed, 300);
        Assert.IsNotNull(generation);
        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.TrayIcon),
            state.ConsumePendingReopen(generation.Value));
    }

    [TestMethod]
    public void TrayLeftButtonDown_WhileClosingFromTrayFocusLoss_SuppressesOnlyDismissingClick()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300, PinnedIconBounds);

        var dismissPress = state.HandleTrayLeftButtonDown(310, PinnedIconBounds);
        Assert.IsTrue(dismissPress.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, dismissPress.FlyoutCommand.Action);

        // A second tray click while the close animation is still running is a new reopen gesture.
        var reopenPress = state.HandleTrayLeftButtonDown(350, PinnedIconBounds);
        Assert.IsFalse(reopenPress.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, reopenPress.FlyoutCommand.Action);
        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.TrayIcon).Action);

        var generation = state.OnTransitionStateChanged(TransitionState.Closed, 400);
        Assert.IsNotNull(generation);
        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.TrayIcon),
            state.ConsumePendingReopen(generation.Value));
    }

    [TestMethod]
    public void TrayLeftButtonDown_WhileClosingFromUnrelatedFocusLoss_AllowsButtonUpToQueueReopen()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);

        // User switched to another window (not a press on the PowerDisplay tray icon).
        state.OnTransitionStateChanged(TransitionState.Closing, 300, activeTrayPressBounds: null);

        var press = state.HandleTrayLeftButtonDown(320, PinnedIconBounds);
        Assert.IsFalse(press.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, press.FlyoutCommand.Action);
        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.TrayIcon).Action);

        var generation = state.OnTransitionStateChanged(TransitionState.Closed, 400);
        Assert.IsNotNull(generation);
        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.TrayIcon),
            state.ConsumePendingReopen(generation.Value));
    }

    [TestMethod]
    public void TrayLeftButtonDown_ImmediatelyAfterUnrelatedSynchronousClose_DoesNotSuppress()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);

        // Animations disabled: switching to another window closes synchronously to Closed.
        state.OnTransitionStateChanged(TransitionState.Closing, 300, activeTrayPressBounds: null);
        state.OnTransitionStateChanged(TransitionState.Closed, 300, activeTrayPressBounds: null);

        var press = state.HandleTrayLeftButtonDown(320, PinnedIconBounds);
        Assert.IsFalse(press.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, press.FlyoutCommand.Action);
    }

    [TestMethod]
    public void TrayLeftButtonDown_WhenBoundsChangedSinceTrayDismiss_DoesNotSuppress()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300, PinnedIconBounds);

        // E.g. dismiss hit the overflow chevron, then the subsequent click targeted the icon inside overflow.
        var press = state.HandleTrayLeftButtonDown(360, OverflowIconBounds);
        Assert.IsFalse(press.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, press.FlyoutCommand.Action);
    }

    [TestMethod]
    public void TrayLeftButtonDown_WhenCurrentBoundsLookupFails_DoesNotSuppress()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300, PinnedIconBounds);

        // Without confirmed matching bounds (e.g. Shell_NotifyIconGetRect failed), do not swallow the click.
        var press = state.HandleTrayLeftButtonDown(320, currentTrayBounds: null);
        Assert.IsFalse(press.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, press.FlyoutCommand.Action);
    }

    [TestMethod]
    public void TrayLeftButtonDown_AfterClosingFromTrayPressHeldUntilClosed_SuppressesOnce()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);

        // Windows 11 taskbar activates on mouse-down (t=300), user holds for 500ms past Closing,
        // and Explorer emits WM_LBUTTONDOWN on mouse-up (t=800 -> t=805).
        state.OnTransitionStateChanged(TransitionState.Closing, 300, PinnedIconBounds);
        state.OnTransitionStateChanged(TransitionState.Closed, 480);
        Assert.IsTrue(state.OnPhysicalPrimaryButtonUp(800, releasedInsideDismissBounds: true));

        var dismissPress = state.HandleTrayLeftButtonDown(805, PinnedIconBounds);
        Assert.IsTrue(dismissPress.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, dismissPress.FlyoutCommand.Action);
        Assert.IsFalse(state.HasPendingTrayDismiss);

        // A follow-up click right after is a genuine reopen gesture.
        var reopenPress = state.HandleTrayLeftButtonDown(840, PinnedIconBounds);
        Assert.IsFalse(reopenPress.SuppressLeftButtonUp);
    }

    [TestMethod]
    public void TrayLeftButtonDown_AfterCanceledPressReleasedOutsideIcon_DoesNotSuppressNextClickOnSameIcon()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300, PinnedIconBounds);

        // User drags off the tray icon before releasing, so no tray notification is sent for that press.
        Assert.IsFalse(state.OnPhysicalPrimaryButtonUp(340, releasedInsideDismissBounds: false));
        Assert.IsFalse(state.HasPendingTrayDismiss);

        // A new click on the exact same icon well within the grace period must not be suppressed.
        var nextClick = state.HandleTrayLeftButtonDown(380, PinnedIconBounds);
        Assert.IsFalse(nextClick.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, nextClick.FlyoutCommand.Action);
    }

    [TestMethod]
    public void TrayLeftButtonDown_AfterUnnotifiedPressFollowedByNewPhysicalPress_DoesNotSuppressNextClickOnSameIcon()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300, PinnedIconBounds);
        state.OnTransitionStateChanged(TransitionState.Closed, 300, PinnedIconBounds);

        // Dismissing press ends inside the bounds without emitting a tray button notification.
        Assert.IsTrue(state.OnPhysicalPrimaryButtonUp(340, releasedInsideDismissBounds: true));
        Assert.IsTrue(state.HasPendingTrayDismiss);

        // User starts a new physical click on the same icon within the grace period.
        state.OnPhysicalPrimaryButtonDown();
        Assert.IsFalse(state.HasPendingTrayDismiss);

        // The new click's tray notification must not be treated as the earlier dismissing press.
        var nextClick = state.HandleTrayLeftButtonDown(390, PinnedIconBounds);
        Assert.IsFalse(nextClick.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, nextClick.FlyoutCommand.Action);
    }

    [TestMethod]
    public void TrayDismissReleaseGracePeriodElapsed_ClearsPendingDismissOnlyAfterWindow()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300, PinnedIconBounds);
        state.OnTransitionStateChanged(TransitionState.Closed, 300, PinnedIconBounds);

        Assert.IsTrue(state.OnPhysicalPrimaryButtonUp(320, releasedInsideDismissBounds: true));
        state.OnTrayDismissReleaseGracePeriodElapsed(320 + ImplicitDismissGracePeriodMs);
        Assert.IsTrue(state.HasPendingTrayDismiss);

        state.OnTrayDismissReleaseGracePeriodElapsed(320 + ImplicitDismissGracePeriodMs + 1);
        Assert.IsFalse(state.HasPendingTrayDismiss);
    }

    [TestMethod]
    public void TrayLeftButtonDown_WhileClosingFromExplicitHide_AllowsButtonUpToQueueReopen()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);

        // Explicit hide (e.g., Escape) is still animating when the user clicks the tray icon.
        Assert.AreEqual(FlyoutAction.Hide, state.RequestHide().Action);
        state.OnTransitionStateChanged(TransitionState.Closing, 300);

        var press = state.HandleTrayLeftButtonDown(320, PinnedIconBounds);
        Assert.IsFalse(press.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, press.FlyoutCommand.Action);

        // Matching WM_LBUTTONUP toggles the flyout and queues a tray-anchored reopen.
        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.TrayIcon).Action);

        var generation = state.OnTransitionStateChanged(TransitionState.Closed, 400);
        Assert.IsNotNull(generation);
        Assert.AreEqual(
            new Command(FlyoutAction.Show, TriggerSource.TrayIcon),
            state.ConsumePendingReopen(generation.Value));
    }

    [TestMethod]
    public void TrayLeftButtonDown_SecondClickWhileClosingFromExplicitHide_CancelsQueuedReopen()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        Assert.AreEqual(FlyoutAction.Hide, state.RequestHide().Action);
        state.OnTransitionStateChanged(TransitionState.Closing, 300);

        // First tray click queues reopen.
        Assert.IsFalse(state.HandleTrayLeftButtonDown(320, PinnedIconBounds).SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.TrayIcon).Action);

        // Second tray click during the same Closing transition flips back to closed.
        Assert.IsFalse(state.HandleTrayLeftButtonDown(350, PinnedIconBounds).SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, state.RequestToggle(TriggerSource.TrayIcon).Action);

        Assert.IsNull(state.OnTransitionStateChanged(TransitionState.Closed, 400));
    }

    [TestMethod]
    public void TrayLeftButtonDown_ImmediatelyAfterSynchronousImplicitClose_SuppressesButtonUpOnce()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);

        // Animations disabled: focus-loss Hide() from tray press transitions synchronously to Closed before WM_LBUTTONDOWN.
        state.OnTransitionStateChanged(TransitionState.Closing, 300, PinnedIconBounds);
        state.OnTransitionStateChanged(TransitionState.Closed, 300, PinnedIconBounds);
        Assert.IsTrue(state.OnPhysicalPrimaryButtonUp(315, releasedInsideDismissBounds: true));

        var dismissPress = state.HandleTrayLeftButtonDown(320, PinnedIconBounds);
        Assert.IsTrue(dismissPress.SuppressLeftButtonUp);
        Assert.AreEqual(FlyoutAction.None, dismissPress.FlyoutCommand.Action);

        // A subsequent genuine click after the dismiss gesture is consumed must reopen immediately.
        var reopenPress = state.HandleTrayLeftButtonDown(360, PinnedIconBounds);
        Assert.IsFalse(reopenPress.SuppressLeftButtonUp);
    }

    [TestMethod]
    public void TrayLeftButtonDown_AfterImplicitCloseGracePeriod_DoesNotSuppress()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.TrayIcon);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);
        state.OnTransitionStateChanged(TransitionState.Closing, 300, PinnedIconBounds);
        state.OnTransitionStateChanged(TransitionState.Closed, 300, PinnedIconBounds);
        Assert.IsTrue(state.OnPhysicalPrimaryButtonUp(300, releasedInsideDismissBounds: true));

        var press = state.HandleTrayLeftButtonDown(300 + ImplicitDismissGracePeriodMs + 1, PinnedIconBounds);
        Assert.IsFalse(press.SuppressLeftButtonUp);
    }

    [TestMethod]
    public void TrayLeftButtonDown_ImmediatelyAfterExplicitHide_DoesNotSuppress()
    {
        var state = new PowerDisplayFlyoutState();

        state.RequestShow(TriggerSource.CursorWorkArea);
        state.OnTransitionStateChanged(TransitionState.Opening, 100);
        state.OnTransitionStateChanged(TransitionState.Open, 200);

        // Explicit hide (e.g., Escape key) must not block an immediate tray click to reopen.
        Assert.AreEqual(FlyoutAction.Hide, state.RequestHide().Action);
        state.OnTransitionStateChanged(TransitionState.Closing, 300);
        state.OnTransitionStateChanged(TransitionState.Closed, 300);

        var press = state.HandleTrayLeftButtonDown(310);
        Assert.IsFalse(press.SuppressLeftButtonUp);
    }

    [TestMethod]
    public void EarlyReturnFromShow_DoesNotWedgeState()
    {
        var state = new PowerDisplayFlyoutState();

        Assert.AreEqual(FlyoutAction.Show, state.RequestShow(TriggerSource.TrayIcon).Action);

        // If DesktopFlyout.Show() returns early without transitioning to Opening, state stays Closed.
        Assert.AreEqual(FlyoutAction.None, state.RequestHide().Action);
        Assert.AreEqual(FlyoutAction.Show, state.RequestShow(TriggerSource.TrayIcon).Action);
    }
}
