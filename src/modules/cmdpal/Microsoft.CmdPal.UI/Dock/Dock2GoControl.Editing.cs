// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using CommunityToolkit.WinUI;
using ManagedCommon;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Dock;

internal sealed partial class Dock2GoControl
{
    private const string EditGripName = "BandEditGrip";
    private const double EditHandleOverhang = Dock2GoLayout.Spacing;

    private MenuFlyout? _bandEditMenu;

    internal bool IsEditing => ViewModel.IsEditing;

    private bool IsEditMenuOpen => _bandEditMenu?.IsOpen == true || EditAddBandButton.Flyout?.IsOpen == true;

    private void InitializeBandEditing(TopLevelCommandManager commands)
    {
        EditAddBandButton.Flyout = AddDockBandFlyout.CreateForDock2Go(
            commands,
            () => ViewModel.DisplayedPins,
            band => ViewModel.SetDraftPin(new(band.CommandProviderId, band.Id), pin: true));
    }

    internal void BeginEditing(PinnedCommandSettings? band)
    {
        if (!IsEditing)
        {
            CancelBandDrag();
            CloseMenu();
            ViewModel.BeginEditing();
            var saveHint = RS_.GetString(ViewModel.IsEditingTrayPins ? "Dock2Go_Edit_SaveToTray" : "Dock2Go_Edit_SaveToDock2Go");
            ToolTipService.SetToolTip(EditSaveButton, saveHint);
            AutomationProperties.SetHelpText(EditSaveButton, saveHint);
            BandScrollerContent.Padding = new Thickness(_bandPadding.Left, EditHandleOverhang, _bandPadding.Right, _bandPadding.Bottom);
            EditToolbarCard.Visibility = Visibility.Visible;
            ApplyBandBackdrop(EditToolbarCard);
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        QueueEditFocus(band);
    }

    internal bool EndEditing(bool save)
    {
        if (!IsEditing)
        {
            return false;
        }

        CancelBandDrag();
        CloseMenu();
        ViewModel.EndEditing(save);
        EditToolbarCard.Visibility = Visibility.Collapsed;
        BandScrollerContent.Padding = _bandPadding;
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        FocusReturnRequested?.Invoke(this, EventArgs.Empty);

        return true;
    }

    internal static string GetUnpinBandName(string title, string id)
    {
        return FormatBandAction("Dock2Go_Edit_Unpin", title, id);
    }

    internal static string GetBandOptionsName(string title, string id)
    {
        return FormatBandAction("Dock2Go_Edit_BandOptions", title, id);
    }

    private static string FormatBandAction(string resource, string title, string id)
    {
        var band = Dock2GoBandDisplayName.Resolve(title, id, RS_.GetString("Dock2Go_Edit_UnavailableBand"));
        return string.Format(CultureInfo.CurrentCulture, RS_.GetString(resource), band);
    }

    private void CloseEditMenus()
    {
        _bandEditMenu?.Hide();
        EditAddBandButton.Flyout?.Hide();
    }

    private void QueueEditFocus(PinnedCommandSettings? band = null)
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!IsEditing || !_isInputActive)
            {
                return;
            }

            var grip = band is null ? null : FocusableItems.OfType<Button>().FirstOrDefault(button =>
                button is { Name: EditGripName, Tag: DockBandViewModel model } && model.Dock2GoPin == band);
            if (grip is null || !FocusItem(grip))
            {
                TryFocusBand();
            }
        });
    }

    private void SaveEditing_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            EndEditing(save: true);
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to save Dock 2 Go band edits.", ex);
        }
    }

    private void DiscardEditing_Click(object sender, RoutedEventArgs e)
    {
        EndEditing(save: false);
    }

    private void BandUnpin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DockBandViewModel { Dock2GoPin: { } band } })
        {
            ViewModel.SetDraftPin(band, pin: false);
            QueueEditFocus();
        }
    }

    private void BandEditGrip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button grip)
        {
            ShowBandEditMenu(grip);
        }
    }

    private static Rect GetEditHandleBounds(Rect bounds)
    {
        return new(bounds.X - EditHandleOverhang, bounds.Y - EditHandleOverhang, bounds.Width + (2 * EditHandleOverhang), bounds.Height + EditHandleOverhang);
    }

    private void BandEditChrome_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var canvas = (Canvas)sender;
        foreach (var button in canvas.Children.OfType<Button>())
        {
            if (button.Name == EditGripName)
            {
                Canvas.SetTop(button, (e.NewSize.Height - button.Height) / 2);
            }
            else if (button.Name == "BandUnpinButton")
            {
                Canvas.SetLeft(button, e.NewSize.Width - button.Width + EditHandleOverhang);
            }
        }
    }

    private void Band_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (IsEditing && sender.FindDescendants().OfType<Button>().FirstOrDefault(button => button.Name == EditGripName) is { } grip)
        {
            ShowBandEditMenu(grip);
            e.Handled = true;
        }
    }

    private void ShowBandEditMenu(Button grip)
    {
        if (!IsEditing || !grip.IsLoaded || grip.Tag is not DockBandViewModel { Dock2GoPin: { } pin } band)
        {
            return;
        }

        _bandEditMenu?.Hide();
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.Bottom };
        var titles = new ToggleMenuFlyoutItem { Text = RS_.GetString("Dock2Go_Edit_ShowTitle/Text"), IsChecked = band.ShowTitles };
        titles.Click += (_, _) => ViewModel.SetDraftLabels(pin, showTitles: titles.IsChecked);
        menu.Items.Add(titles);

        if (!BandPanel.BandLayout.IsCompact)
        {
            var subtitles = new ToggleMenuFlyoutItem { Text = RS_.GetString("Dock2Go_Edit_ShowSubtitle/Text"), IsChecked = band.ShowSubtitles };
            subtitles.Click += (_, _) => ViewModel.SetDraftLabels(pin, showSubtitles: subtitles.IsChecked);
            menu.Items.Add(subtitles);
        }

        menu.Items.Add(new MenuFlyoutSeparator());

        var index = Array.IndexOf(_visibleBands, band);
        menu.Items.Add(CreateEditMoveItem(band, -1, index > 0, "Dock2Go_Edit_MoveEarlier"));
        menu.Items.Add(CreateEditMoveItem(band, 1, index >= 0 && index < _visibleBands.Length - 1, "Dock2Go_Edit_MoveLater"));
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_bandEditMenu, menu))
            {
                _bandEditMenu = null;
            }
        };
        _bandEditMenu = menu;
        menu.ShowAt(grip);
    }

    private MenuFlyoutItem CreateEditMoveItem(DockBandViewModel band, int offset, bool isEnabled, string resource)
    {
        var item = new MenuFlyoutItem { Text = RS_.GetString(resource), IsEnabled = isEnabled };
        item.Click += (_, _) =>
        {
            var index = Array.IndexOf(_visibleBands, band);
            var target = index + offset;
            if (IsEditing && index >= 0 && target >= 0 && target < _visibleBands.Length)
            {
                ViewModel.MoveBand(band, _visibleBands[target], after: offset > 0);
                QueueEditFocus(band.Dock2GoPin);
            }
        };
        return item;
    }
}
