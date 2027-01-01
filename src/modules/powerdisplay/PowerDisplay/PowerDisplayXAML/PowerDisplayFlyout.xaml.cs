// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using DesktopFlyouts;
using Microsoft.UI.Windowing;
using PowerDisplay.ViewModels;

namespace PowerDisplay;

/// <summary>
/// DesktopFlyout host for PowerDisplay's monitor control surface.
/// </summary>
public sealed partial class PowerDisplayFlyout : DesktopFlyout
{
    private readonly PowerDisplayFlyoutContent _content;

    public PowerDisplayFlyout(
        MainViewModel viewModel,
        Action requestHide,
        Func<double> getAdaptiveSubFlyoutMaxWidthDip)
    {
        InitializeComponent();

        _content = new PowerDisplayFlyoutContent(
            viewModel,
            requestHide,
            () => TransitionState is DesktopFlyoutTransitionState.Opening or DesktopFlyoutTransitionState.Open,
            getAdaptiveSubFlyoutMaxWidthDip);
        _content.ContentSizeChanged += OnContentSizeChanged;
        _content.DisplayScaleChanged += OnContentDisplayScaleChanged;
        MainIsland.Content = _content;
    }

    internal event EventHandler? ContentSizeChanged;

    internal event EventHandler? DisplayScaleChanged;

    internal DisplayArea? TryGetCurrentDisplayArea()
    {
        return _content.TryGetHostWindowId() is { } windowId
            ? DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Nearest)
            : null;
    }

    internal bool UpdateAdaptiveMaxHeight(int maxHeightDip)
    {
        bool maxHeightChanged = MaxHeight != maxHeightDip;
        _content.UpdateMaxHeight(maxHeightDip);
        MaxHeight = maxHeightDip;
        return maxHeightChanged;
    }

    internal void RefreshOpenLayout()
    {
        // DesktopFlyouts 4.0.0 checks _placementUpdatePending in CompleteOpen() but omits
        // _layoutUpdatePending. If content resized during the opening animation, toggling
        // MaxHeight synchronously invokes OnConfigurationChanged -> UpdateOpenFlyoutLayout()
        // so the host region is re-measured on the next CompositionTarget.Rendering frame.
        double currentMaxHeight = MaxHeight;
        if (double.IsFinite(currentMaxHeight))
        {
            MaxHeight = currentMaxHeight + 1.0;
            MaxHeight = currentMaxHeight;
        }
    }

    private void OnContentSizeChanged(object? sender, EventArgs e)
    {
        ContentSizeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnContentDisplayScaleChanged(object? sender, EventArgs e)
    {
        DisplayScaleChanged?.Invoke(this, EventArgs.Empty);
    }
}
