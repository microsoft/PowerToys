// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Threading;
using Microsoft.PowerToys.QuickAccess;
using Microsoft.PowerToys.QuickAccess.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Settings.UI.UnitTests;

[TestClass]
public sealed class QuickAccessFlyoutStateTests
{
    [TestMethod]
    public void ShowImmediatelyAfterImplicitDismissalReopens()
    {
        var state = new QuickAccessFlyoutState();
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closing);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closed);
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
    }

    [TestMethod]
    public void RepeatedShowWhileOpenDoesNotRestartAnimation()
    {
        var state = new QuickAccessFlyoutState();
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestShow());
    }

    [TestMethod]
    public void NativeDeactivationDuringOpeningSettlesClosedAndAllowsNextShow()
    {
        var state = new QuickAccessFlyoutState();
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);

        // DesktopFlyouts 4.0 defers focus-loss Hide() until opening finishes, skipping Open completely.
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closing);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closed);

        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
    }

    [TestMethod]
    public void ShowDuringOpeningForwardsToCancelDeferredHide()
    {
        var state = new QuickAccessFlyoutState();
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);

        // Forwarding Show during Opening cancels DesktopFlyout's deferred hide without restarting animation.
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestShow());
    }

    [TestMethod]
    public void ActionDuringOpeningForwardsHideAndSupersedingShow()
    {
        var state = new QuickAccessFlyoutState();
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);
        Assert.AreEqual(QuickAccessFlyoutAction.Hide, state.RequestHide());
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestShow());
    }

    [TestMethod]
    public void ShowDuringImplicitClosingReplaysOnceWhenClosed()
    {
        var state = new QuickAccessFlyoutState();
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);

        // Implicit focus-loss dismissal transitions directly to Closing without RequestHide().
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closing);
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestShow());

        var generation = state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closed);
        Assert.IsNotNull(generation);
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.ConsumePendingReopen(generation.Value));
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.ConsumePendingReopen(generation.Value));

        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestShow());
    }

    [TestMethod]
    public void ShowDuringExplicitCloseReplaysOnceWhenClosed()
    {
        var state = new QuickAccessFlyoutState();
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);
        Assert.AreEqual(QuickAccessFlyoutAction.Hide, state.RequestHide());
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closing);
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestShow());

        var generation = state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closed);
        Assert.IsNotNull(generation);
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.ConsumePendingReopen(generation.Value));

        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);
        Assert.AreEqual(QuickAccessFlyoutAction.Hide, state.RequestHide());
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closing);
        Assert.IsNull(state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closed));
    }

    [TestMethod]
    public void HideDuringClosingCancelsPendingReopen()
    {
        var state = new QuickAccessFlyoutState();
        state.RequestShow();
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closing);
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestShow());
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestHide());
        Assert.IsNull(state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closed));
    }

    [TestMethod]
    public void HideAfterCloseBeforeReopenStartsCancelsPendingReopen()
    {
        var state = new QuickAccessFlyoutState();
        state.RequestShow();
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closing);
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestShow());

        var generation = state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closed);
        Assert.IsNotNull(generation);

        // Hide arriving in the Closed gap before the queued replay runs must cancel it.
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestHide());
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.ConsumePendingReopen(generation.Value));
    }

    [TestMethod]
    public void ShowAfterCloseBeforeReopenStartsSupersedesQueuedReplay()
    {
        var state = new QuickAccessFlyoutState();
        state.RequestShow();
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closing);
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestShow());

        var generation = state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closed);
        Assert.IsNotNull(generation);

        // A direct Show arriving in the Closed gap opens immediately and invalidates the queued replay.
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.ConsumePendingReopen(generation.Value));
    }

    [TestMethod]
    public void TrayHideArrivingAfterImplicitCloseDoesNotReopen()
    {
        var state = new QuickAccessFlyoutState();
        state.RequestShow();
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Opening);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Open);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closing);
        state.OnTransitionStateChanged(QuickAccessFlyoutTransitionState.Closed);
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestHide());
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
    }

    [TestMethod]
    public void EarlyReturnFromShowDoesNotWedgeState()
    {
        var state = new QuickAccessFlyoutState();
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());

        // If DesktopFlyout.Show() returns early without transitioning to Opening, state stays Closed.
        Assert.AreEqual(QuickAccessFlyoutAction.None, state.RequestHide());
        Assert.AreEqual(QuickAccessFlyoutAction.Show, state.RequestShow());
    }

    [TestMethod]
    public void LaunchContextParsesVisibilityEvents()
    {
        var context = QuickAccessLaunchContext.Parse(["--visibility-state-event=state", "--visibility-changed-event=changed", "--exit-event=exit"]);
        Assert.AreEqual("state", context.VisibilityStateEventName);
        Assert.AreEqual("changed", context.VisibilityChangedEventName);
        Assert.AreEqual("exit", context.ExitEventName);
    }

    [TestMethod]
    public void LaunchContextParsesPipeArgumentsWithoutVisibilityEvents()
    {
        var context = QuickAccessLaunchContext.Parse(["--runner-pipe=runner", "--app-pipe=app", "--exit-event=exit"]);
        Assert.IsNull(context.VisibilityStateEventName);
        Assert.IsNull(context.VisibilityChangedEventName);
        Assert.AreEqual("runner", context.RunnerPipeName);
        Assert.AreEqual("app", context.AppPipeName);
    }

    [TestMethod]
    public void CoalescedVisibilitySignalsExposeLatestRequestedState()
    {
        AssertLatestVisibilityState(false, true, expected: true);
        AssertLatestVisibilityState(true, false, expected: false);
    }

    private static void AssertLatestVisibilityState(bool firstRequest, bool latestRequest, bool expected)
    {
        using var stateEvent = new EventWaitHandle(false, EventResetMode.ManualReset);
        using var changedEvent = new EventWaitHandle(false, EventResetMode.AutoReset);

        SetVisibilityRequest(firstRequest, stateEvent, changedEvent);
        SetVisibilityRequest(latestRequest, stateEvent, changedEvent);

        Assert.AreEqual(0, WaitHandle.WaitAny([changedEvent], 0));
        Assert.AreEqual(expected, stateEvent.WaitOne(0));
    }

    private static void SetVisibilityRequest(bool isVisible, EventWaitHandle stateEvent, EventWaitHandle changedEvent)
    {
        if (isVisible)
        {
            stateEvent.Set();
        }
        else
        {
            stateEvent.Reset();
        }

        changedEvent.Set();
    }
}
