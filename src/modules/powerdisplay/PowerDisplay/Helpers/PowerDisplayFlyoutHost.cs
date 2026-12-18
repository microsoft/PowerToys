// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using DesktopFlyouts;
using PowerDisplay.Common.Services;
using PowerDisplay.Configuration;
using PowerDisplay.ViewModels;

namespace PowerDisplay.Helpers;

internal sealed partial class PowerDisplayFlyoutHost(MainViewModel viewModel) : IDisposable
{
    private DesktopFlyout? _flyout;

    internal bool IsVisibleOrTransitioning => _flyout?.TransitionState is
        DesktopFlyoutTransitionState.Opening or DesktopFlyoutTransitionState.Open or DesktopFlyoutTransitionState.Closing;

    internal void Show(TrayIconBounds? trayIconBounds = null)
    {
        if (_flyout?.TransitionState is DesktopFlyoutTransitionState.Opening or DesktopFlyoutTransitionState.Open)
        {
            return;
        }

        if (viewModel.IsInitialized)
        {
            viewModel.RefreshDisplayModes();
        }

        _flyout ??= CreateFlyout();
        _flyout.Show(GetPosition(trayIconBounds));
    }

    internal void Toggle()
    {
        if (_flyout?.TransitionState is DesktopFlyoutTransitionState.Opening or DesktopFlyoutTransitionState.Open)
        {
            Hide();
        }
        else
        {
            Show();
        }
    }

    internal void Hide()
    {
        _flyout?.Hide();
    }

    public void Dispose()
    {
        _flyout?.Dispose();
        _flyout = null;
    }

    private static DesktopFlyoutPosition GetPosition(TrayIconBounds? trayIconBounds)
    {
        if (trayIconBounds is { IsValid: true } bounds)
        {
            // Use the physical bounds captured before opening can dismiss the Shell overflow.
            var anchor = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
            return DesktopFlyoutPosition.FromTrayIconBounds(() => anchor);
        }

        // Draft only: a physical corner keeps non-tray activation testable on 4.0.0.
        // Replace it with the notification-area corner and tray fallback before merging:
        // https://github.com/0x5bfa/DesktopFlyouts/issues/42
        return DesktopFlyoutPosition.InWorkArea(DesktopFlyoutWorkAreaPosition.BottomRight, DesktopFlyoutMonitorSelection.Cursor);
    }

    private DesktopFlyout CreateFlyout()
    {
        var flyout = new DesktopFlyout
        {
            Width = AppConstants.UI.WindowWidthDip,
            MinHeight = AppConstants.UI.WindowMinHeightDip,
            ActivationMode = DesktopFlyoutActivationMode.Activate,
        };
        flyout.Islands.Add(new DesktopFlyoutIsland { Content = new PowerDisplayFlyoutContent(viewModel, Hide) });
        return flyout;
    }
}
