// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics.CodeAnalysis;
using ManagedCommon;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PowerDisplay.Configuration;
using PowerDisplay.Helpers;
using PowerDisplay.Models;
using PowerDisplay.ViewModels;

namespace PowerDisplay;

[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicMethods)]
public sealed partial class PowerDisplayFlyoutContent : UserControl
{
    private readonly Action _dismiss;

    internal PowerDisplayFlyoutContent(MainViewModel viewModel, Action dismiss)
    {
        ViewModel = viewModel;
        _dismiss = dismiss;
        InitializeComponent();
        RootGrid.DataContext = viewModel;
    }

    public MainViewModel ViewModel { get; }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel.RefreshCommand.CanExecute(null))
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
        SettingsDeepLink.OpenSettings(true);
    }

    private void EscapeAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (RootGrid.XamlRoot is not { } xamlRoot)
        {
            return;
        }

        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
        {
            if (popup.IsOpen && popup.IsLightDismissEnabled)
            {
                return;
            }
        }

        _dismiss();
        args.Handled = true;
    }

    private void ProfileListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListView listView || listView.SelectedItem is not PowerDisplayProfile profile || !profile.IsValid())
        {
            return;
        }

        if (ViewModel.ApplyProfileCommand.CanExecute(profile))
        {
            Logger.LogInfo($"[UI] Applying profile '{profile.DisplayName}'");
            ViewModel.ApplyProfileCommand.Execute(profile);
        }

        ProfilesFlyout.Hide();
        listView.SelectedItem = null;
    }

    private void Flyout_Opened(object sender, object e)
    {
        if (sender is Flyout flyout && flyout.Content is FrameworkElement content)
        {
            content.MaxWidth = AppConstants.UI.FlyoutContextMenuMaxWidthDip;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (flyout.IsOpen && FocusManager.FindFirstFocusableElement(content) is Control control)
                {
                    control.Focus(FocusState.Programmatic);
                }
            });
        }
    }
}
