// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using CommunityToolkit.WinUI;
using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using VirtualKey = Windows.System.VirtualKey;

namespace Microsoft.CmdPal.UI.Controls;

public sealed partial class ScrollContainer
{
    private DispatcherQueueTimer? _hoverTimer;
    private bool _openedByHover;
    private Action? _afterOverflowClosed;
    private int _hiddenCount = -1;
    private bool _refreshPending;

    internal DockContentControl? Dock { get; set; }

    internal bool HasOpenOverflow => OverflowFlyout.IsOpen;

    internal Button? VisibleOverflowButton => OverflowButton.Visibility == Visibility.Visible ? OverflowButton : null;

    private bool UseOverflow => ActionButtonVisibility == Visibility.Collapsed && Source is ListView or ItemsRepeater;

    internal void CloseOverflow()
    {
        CancelHover();
        _afterOverflowClosed = null;
        if (OverflowFlyout.IsOpen)
        {
            OverflowFlyout.Hide();
        }
    }

    // A band can replace or resize individual pins without changing its extent.
    // Coalesce the resulting notifications until all pins have been arranged.
    internal void OnPinLayoutChanged()
    {
        if (IsLoaded && !_refreshPending && OverflowButton.Visibility == Visibility.Visible)
        {
            _refreshPending = DispatcherQueue.TryEnqueue(() =>
            {
                _refreshPending = false;
                if (IsLoaded && OverflowButton.Visibility == Visibility.Visible)
                {
                    UpdateOverflow();
                    UpdateOverflowClip();
                }
            });
        }
    }

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateOverflow();

    private void UpdateOverflow()
    {
        // Compare against the whole island, including the space occupied by More.
        // Using the reduced viewport would keep More visible after a resize.
        var horizontal = Orientation == Orientation.Horizontal;
        var available = horizontal ? RootGrid.ActualWidth : RootGrid.ActualHeight;
        var extent = horizontal ? ContentGrid.ActualWidth : ContentGrid.ActualHeight;
        var show = UseOverflow && available > 0 && extent > available + 0.5 && CountCommands() > 0;
        if (!show && OverflowButton.Visibility == Visibility.Visible)
        {
            VisiblePinsPosition.X = VisiblePinsPosition.Y = 0;
            OverflowPosition.X = OverflowPosition.Y = 0;
            foreach (var item in ContentGrid.FindDescendants().OfType<DockItemControl>())
            {
                item.IsTabStop = true;
            }
        }

        OverflowButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
        {
            CloseOverflow();
        }
    }

    private void Scroller_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
    {
        if (UseOverflow && !e.IsIntermediate)
        {
            UpdateOverflowClip();
        }
    }

    // The full list stays in place for keyboard navigation, drag and drop, and
    // extension updates. Only whole commands are painted in the resting viewport.
    private void UpdateOverflowClip(HashSet<object>? visible = null)
    {
        if (OverflowButton.Visibility != Visibility.Visible)
        {
            scroller.Clip = null;
            return;
        }

        var horizontal = Orientation == Orientation.Horizontal;
        var viewport = horizontal ? scroller.ActualWidth : scroller.ActualHeight;
        var first = viewport;
        var last = 0d;
        var visibleCount = 0;
        foreach (var item in ContentGrid.FindDescendants().OfType<DockItemControl>())
        {
            var position = item.TransformToVisual(scroller).TransformPoint(default);
            var start = horizontal ? position.X : position.Y;
            var length = horizontal ? item.ActualWidth : item.ActualHeight;
            var fits = DockGeometry.FitsViewport(start, length, viewport);
            if (item.IsTabStop != fits)
            {
                item.IsTabStop = fits;
            }

            if (fits)
            {
                first = Math.Min(first, start);
                last = Math.Max(last, start + length);
                if (item.Tag is { } model)
                {
                    visibleCount++;
                    visible?.Add(model);
                }
            }
        }

        var clip = scroller.Clip ??= new RectangleGeometry();
        var span = Math.Max(0, last - first);
        clip.Rect = horizontal
            ? new Rect(first, 0, span, scroller.ActualHeight)
            : new Rect(0, first, scroller.ActualWidth, span);

        var offsets = DockGeometry.GetOverflowOffsets(viewport, first, span, ContentAlignment == ScrollContentAlignment.End);
        VisiblePinsPosition.X = horizontal ? offsets.Pins : 0;
        VisiblePinsPosition.Y = horizontal ? 0 : offsets.Pins;
        OverflowPosition.X = horizontal ? offsets.Button : 0;
        OverflowPosition.Y = horizontal ? 0 : offsets.Button;

        var hiddenCount = Math.Max(0, CountCommands() - visibleCount);
        if (_hiddenCount != hiddenCount)
        {
            _hiddenCount = hiddenCount;
            AutomationProperties.SetItemStatus(OverflowButton, hiddenCount == 0 ? string.Empty : hiddenCount.ToString(CultureInfo.CurrentCulture));
        }
    }

    private int CountCommands()
    {
        var count = 0;
        if (Source is ListView list)
        {
            foreach (var item in list.Items)
            {
                if (item is DockBandViewModel band)
                {
                    count += band.Items.Count;
                }
            }
        }
        else if (Source is ItemsRepeater { ItemsSourceView: { } source })
        {
            for (var index = 0; index < source.Count; index++)
            {
                if (source.GetAt(index) is ThemeBuilderDockPreviewBand band)
                {
                    count += band.Items.Count;
                }
            }
        }

        return count;
    }

    private void Overflow_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse)
        {
            return;
        }

        CancelHover();
        if (ReferenceEquals(sender, OverflowButton) && !HasOpenOverflow && UseOverflow && !e.GetCurrentPoint(OverflowButton).IsInContact)
        {
            // Ignore quick passes across the dock.
            StartHoverTimer(320);
        }
    }

    private void Overflow_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse)
        {
            return;
        }

        CancelHover();
        if (_openedByHover)
        {
            // The windowed flyout sits a few pixels outside the dock. Give the
            // pointer time to cross that gap in either direction.
            StartHoverTimer(280);
        }
    }

    private void StartHoverTimer(int milliseconds)
    {
        _hoverTimer = DispatcherQueue.CreateTimer();
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _hoverTimer.IsRepeating = false;
        _hoverTimer.Tick += HoverTimer_Tick;
        _hoverTimer.Start();
    }

    private void CancelHover()
    {
        if (_hoverTimer is not null)
        {
            _hoverTimer.Stop();
            _hoverTimer.Tick -= HoverTimer_Tick;
            _hoverTimer = null;
        }
    }

    private void HoverTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (sender != _hoverTimer)
        {
            return;
        }

        CancelHover();
        if (_openedByHover)
        {
            OverflowFlyout.Hide();
            return;
        }

        if (!OverflowButton.IsPointerOver || OverflowButton.IsPressed ||
            Dock is not { IsEditMode: false, HasOpenOverflow: false } dock)
        {
            return;
        }

        var owner = dock.FindAscendant<DockControl>();
        if (owner?.IsDragOperationActive != true && owner?.HasOpenTransientUi != true)
        {
            ShowOverflow(FlyoutShowMode.Transient);
        }
    }

    private void OverflowButton_Click(object sender, RoutedEventArgs e)
    {
        CancelHover();
        if (HasOpenOverflow)
        {
            _openedByHover = false;
            OverflowFlyout.ShowMode = FlyoutShowMode.Standard;
            OverflowList.Focus(FocusState.Programmatic);
            return;
        }

        ShowOverflow(FlyoutShowMode.Standard);
    }

    private void ShowOverflow(FlyoutShowMode mode)
    {
        if (Dock is null || !IsLoaded || !UseOverflow || !OverflowButton.IsEnabled ||
            OverflowButton.Visibility != Visibility.Visible || OverflowButton.XamlRoot is null || _afterOverflowClosed is not null)
        {
            return;
        }

        var visible = new HashSet<object>(ReferenceEqualityComparer.Instance);
        UpdateOverflowClip(visible);

        // Walk the data in pin order, including items the repeater has not realized.
        var rows = new List<DockOverflowItem>();
        if (Source is ListView list)
        {
            foreach (var band in list.Items.OfType<DockBandViewModel>())
            {
                foreach (var item in band.Items)
                {
                    if (!visible.Contains(item))
                    {
                        var label = string.IsNullOrWhiteSpace(item.Tooltip) ? item.Name : item.Tooltip;
                        rows.Add(new(label, item.Icon, null, item));
                    }
                }
            }
        }
        else if (Source is ItemsRepeater { ItemsSourceView: { } source })
        {
            for (var index = 0; index < source.Count; index++)
            {
                if (source.GetAt(index) is ThemeBuilderDockPreviewBand band)
                {
                    foreach (var item in band.Items)
                    {
                        if (!visible.Contains(item))
                        {
                            var label = string.IsNullOrWhiteSpace(item.Tooltip)
                                ? string.Join("\n", new[] { item.Title, item.Subtitle }.Where(text => !string.IsNullOrWhiteSpace(text)))
                                : item.Tooltip;
                            if (string.IsNullOrWhiteSpace(label))
                            {
                                label = item.AutomationName;
                            }

                            rows.Add(new(label, item.Icon, item.PlaceholderSource, null));
                        }
                    }
                }
            }
        }

        if (rows.Count == 0)
        {
            return;
        }

        OverflowList.ItemsSource = rows;
        var placement = Dock.DockSide switch
        {
            DockSide.Bottom => FlyoutPlacementMode.Top,
            DockSide.Left => FlyoutPlacementMode.RightEdgeAlignedTop,
            DockSide.Right => FlyoutPlacementMode.LeftEdgeAlignedTop,
            _ => FlyoutPlacementMode.Bottom,
        };
        UIHelper.PreparePopupForShow(OverflowFlyout, OverflowButton);
        _openedByHover = mode == FlyoutShowMode.Transient;
        OverflowFlyout.ShowAt(OverflowButton, new FlyoutShowOptions { Placement = placement, ShowMode = mode });
    }

    private void OverflowButton_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        CancelHover();
        if (e.Key == VirtualKey.Escape && HasOpenOverflow)
        {
            OverflowFlyout.Hide();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape && Dock?.IsPreview == false)
        {
            Dock.RequestOverflowEscape();
            e.Handled = true;
        }
    }

    private void OverflowText_IsTextTrimmedChanged(TextBlock sender, object args)
    {
        ToolTipService.SetToolTip(sender, sender.IsTextTrimmed ? sender.Text : null);
    }

    private void OverflowList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is DockOverflowItem { Command: { } item })
        {
            InvokeAfterClose(item, item);
        }
        else
        {
            // Preview commands are snapshots, never executable commands.
            CloseOverflow();
        }
    }

    private static DockItemViewModel? GetOverflowCommand(object? source)
    {
        var row = source as ListViewItem ?? (source as DependencyObject)?.FindAscendant<ListViewItem>();
        return (row?.Content as DockOverflowItem)?.Command;
    }

    private void OverflowList_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (GetOverflowCommand(e.OriginalSource) is { CanOpenContextMenu: true } item)
        {
            e.Handled = true;
            ShowContextAfterClose(item, null);
        }
    }

    private void OverflowList_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape || GetOverflowCommand(e.OriginalSource) is not { } item)
        {
            return;
        }

        var modifiers = KeyModifiers.GetCurrent();
        var chord = KeyChordHelpers.FromModifiers(modifiers.Ctrl, modifiers.Alt, modifiers.Shift, modifiers.Win, e.Key, 0);
        e.Handled = DockItemActions.TryHandleKey(
            item,
            chord,
            command => InvokeAfterClose(item, command),
            submenu => ShowContextAfterClose(item, submenu));
    }

    private void InvokeAfterClose(DockItemViewModel item, CommandItemViewModel command)
    {
        _afterOverflowClosed = () => Dock?.InvokeOverflow(OverflowButton, item, command);
        OverflowFlyout.Hide();
    }

    private void ShowContextAfterClose(DockItemViewModel item, CommandContextItemViewModel? submenu)
    {
        _afterOverflowClosed = () => Dock?.RequestOverflowContext(OverflowButton, item, submenu);
        OverflowFlyout.Hide();
    }

    private void OverflowFlyout_Closed(object sender, object args)
    {
        CancelHover();
        _openedByHover = false;
        OverflowList.ItemsSource = null;
        var action = _afterOverflowClosed;
        _afterOverflowClosed = null;
        action?.Invoke();
    }
}
