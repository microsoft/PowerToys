// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics.CodeAnalysis;
using ManagedCommon;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PowerDisplay.Helpers;
using PowerDisplay.Models;
using PowerDisplay.ViewModels;

namespace PowerDisplay;

/// <summary>
/// Root WinUI content hosted inside the PowerDisplay desktop flyout island.
/// </summary>
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicMethods)]
public sealed partial class PowerDisplayFlyoutContent : UserControl
{
    private const double IslandBorderThicknessDip = 2.0;
    private const double DefaultStatusBarHeightDip = 48.0;
    private const double ScaleChangeEpsilon = 0.001;

    private readonly Action _requestHide;
    private readonly Func<bool> _canDismissOnEscape;
    private readonly Func<double> _getAdaptiveSubFlyoutMaxWidthDip;

    private XamlRoot? _subscribedXamlRoot;
    private double _lastRasterizationScale;

    public PowerDisplayFlyoutContent(
        MainViewModel viewModel,
        Action requestHide,
        Func<bool> canDismissOnEscape,
        Func<double> getAdaptiveSubFlyoutMaxWidthDip)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _requestHide = requestHide ?? throw new ArgumentNullException(nameof(requestHide));
        _canDismissOnEscape = canDismissOnEscape ?? throw new ArgumentNullException(nameof(canDismissOnEscape));
        _getAdaptiveSubFlyoutMaxWidthDip = getAdaptiveSubFlyoutMaxWidthDip ?? throw new ArgumentNullException(nameof(getAdaptiveSubFlyoutMaxWidthDip));

        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        RootGrid.DataContext = ViewModel;
        Bindings.Update();
    }

    public event EventHandler? ContentSizeChanged;

    internal event EventHandler? DisplayScaleChanged;

    public MainViewModel ViewModel { get; }

    internal WindowId? TryGetHostWindowId()
    {
        var windowId = XamlRoot?.ContentIslandEnvironment?.AppWindowId;
        return windowId is { Value: not 0 } ? windowId : null;
    }

    internal void UpdateMaxHeight(int maxHeightDip)
    {
        double statusBarHeight = StatusBar.ActualHeight > 0 ? StatusBar.ActualHeight : DefaultStatusBarHeightDip;
        MainScrollViewer.MaxHeight = Math.Max(0, maxHeightDip - statusBarHeight - IslandBorderThicknessDip);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateXamlRootSubscription(XamlRoot);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        UpdateXamlRootSubscription(null);
    }

    private void UpdateXamlRootSubscription(XamlRoot? xamlRoot)
    {
        if (ReferenceEquals(_subscribedXamlRoot, xamlRoot))
        {
            return;
        }

        if (_subscribedXamlRoot is not null)
        {
            _subscribedXamlRoot.Changed -= OnXamlRootChanged;
        }

        _subscribedXamlRoot = xamlRoot;

        if (_subscribedXamlRoot is not null)
        {
            _lastRasterizationScale = _subscribedXamlRoot.RasterizationScale;
            _subscribedXamlRoot.Changed += OnXamlRootChanged;
        }
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        double scale = sender.RasterizationScale;
        if (Math.Abs(scale - _lastRasterizationScale) > ScaleChangeEpsilon)
        {
            _lastRasterizationScale = scale;
            DisplayScaleChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void MainContainer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ContentSizeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel.RefreshCommand?.CanExecute(null) == true)
            {
                ViewModel.RefreshCommand.Execute(null);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError($"OnRefreshClick failed: {ex}");
        }
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        // mainExecutableIsOnTheParentFolder = true because PowerDisplay is a WinUI 3 app
        // deployed in a subfolder (WinUI3Apps\) while PowerToys.exe is in the parent folder.
        SettingsDeepLink.OpenSettings(true);
        _requestHide();
    }

    private void EscapeAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!_canDismissOnEscape() || HasOpenLightDismissPopup())
        {
            return;
        }

        _requestHide();
        args.Handled = true;
    }

    private bool HasOpenLightDismissPopup()
    {
        if (RootGrid.XamlRoot is not { } xamlRoot)
        {
            return false;
        }

        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
        {
            if (popup.IsOpen && popup.IsLightDismissEnabled)
            {
                return true;
            }
        }

        return false;
    }

    private void ProfileListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListView listView)
        {
            return;
        }

        var selectedProfile = listView.SelectedItem as PowerDisplayProfile;
        if (selectedProfile == null || !selectedProfile.IsValid())
        {
            return;
        }

        Logger.LogInfo($"[UI] ProfileListView_SelectionChanged: Applying profile '{selectedProfile.DisplayName}'");

        if (ViewModel.ApplyProfileCommand?.CanExecute(selectedProfile) == true)
        {
            ViewModel.ApplyProfileCommand.Execute(selectedProfile);
        }

        ProfilesFlyout?.Hide();

        // Clear selection to allow reselecting the same profile.
        listView.SelectedItem = null;
    }

    private void Flyout_Opened(object sender, object e)
    {
        if (sender is Flyout flyout && flyout.Content is FrameworkElement content)
        {
            content.MaxWidth = _getAdaptiveSubFlyoutMaxWidthDip();

            // Defer until the sub-flyout content finishes rendering so keyboard focus lands cleanly.
            DispatcherQueue.TryEnqueue(() =>
            {
                var firstFocusable = FocusManager.FindFirstFocusableElement(content);
                if (firstFocusable is Control control)
                {
                    control.Focus(FocusState.Programmatic);
                }
            });
        }
    }
}
