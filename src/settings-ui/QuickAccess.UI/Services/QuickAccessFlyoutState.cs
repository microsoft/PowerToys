// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.QuickAccess.Services;

internal enum QuickAccessFlyoutAction
{
    None,
    Show,
    Hide,
}

internal enum QuickAccessFlyoutTransitionState
{
    Closed,
    Opening,
    Open,
    Closing,
}

internal sealed class QuickAccessFlyoutState
{
    private QuickAccessFlyoutTransitionState _state;
    private bool _reopenPending;
    private int _reopenGeneration;

    public QuickAccessFlyoutAction RequestShow()
    {
        if (_state == QuickAccessFlyoutTransitionState.Open)
        {
            return QuickAccessFlyoutAction.None;
        }

        if (_state == QuickAccessFlyoutTransitionState.Closing)
        {
            _reopenPending = true;
            return QuickAccessFlyoutAction.None;
        }

        if (_state == QuickAccessFlyoutTransitionState.Closed)
        {
            _reopenPending = false;
            _reopenGeneration++;
        }

        // Forward Show in Closed (open) and Opening (cancel DesktopFlyout's deferred hide without restarting animation).
        return QuickAccessFlyoutAction.Show;
    }

    public QuickAccessFlyoutAction RequestHide()
    {
        _reopenPending = false;
        _reopenGeneration++;

        if (_state is QuickAccessFlyoutTransitionState.Opening or QuickAccessFlyoutTransitionState.Open)
        {
            return QuickAccessFlyoutAction.Hide;
        }

        return QuickAccessFlyoutAction.None;
    }

    public int? OnTransitionStateChanged(QuickAccessFlyoutTransitionState state)
    {
        _state = state;

        if (state is QuickAccessFlyoutTransitionState.Opening or QuickAccessFlyoutTransitionState.Open)
        {
            _reopenPending = false;
            _reopenGeneration++;
            return null;
        }

        if (state == QuickAccessFlyoutTransitionState.Closed && _reopenPending)
        {
            return _reopenGeneration;
        }

        return null;
    }

    public QuickAccessFlyoutAction ConsumePendingReopen(int generation)
    {
        if (_state == QuickAccessFlyoutTransitionState.Closed && _reopenPending && generation == _reopenGeneration)
        {
            _reopenPending = false;
            return QuickAccessFlyoutAction.Show;
        }

        return QuickAccessFlyoutAction.None;
    }
}
