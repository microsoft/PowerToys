// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.Controls;

public sealed partial class ScrollContainer : UserControl
{
    public enum ScrollContentAlignment
    {
        Start,
        End,
    }

    public ScrollContainer()
    {
        InitializeComponent();
        Loaded += ScrollContainer_Loaded;
        Unloaded += (_, _) => CloseOverflow();
    }

    private void ScrollContainer_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateOrientationState();
        UpdateLayoutState();
        ScrollToAlignment();
    }

    public object Source
    {
        get => (object)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(nameof(Source), typeof(object), typeof(ScrollContainer), new PropertyMetadata(null));

    public Orientation Orientation
    {
        get => (Orientation)GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public static readonly DependencyProperty OrientationProperty =
        DependencyProperty.Register(nameof(Orientation), typeof(Orientation), typeof(ScrollContainer), new PropertyMetadata(Orientation.Horizontal, OnOrientationChanged));

    public ScrollContentAlignment ContentAlignment
    {
        get => (ScrollContentAlignment)GetValue(ContentAlignmentProperty);
        set => SetValue(ContentAlignmentProperty, value);
    }

    public static readonly DependencyProperty ContentAlignmentProperty =
        DependencyProperty.Register(nameof(ContentAlignment), typeof(ScrollContentAlignment), typeof(ScrollContainer), new PropertyMetadata(ScrollContentAlignment.Start, OnContentAlignmentChanged));

    public object ActionButton
    {
        get => (object)GetValue(ActionButtonProperty);
        set => SetValue(ActionButtonProperty, value);
    }

    public static readonly DependencyProperty ActionButtonProperty =
        DependencyProperty.Register(nameof(ActionButton), typeof(object), typeof(ScrollContainer), new PropertyMetadata(null));

    public Visibility ActionButtonVisibility
    {
        get => (Visibility)GetValue(ActionButtonVisibilityProperty);
        set => SetValue(ActionButtonVisibilityProperty, value);
    }

    public static readonly DependencyProperty ActionButtonVisibilityProperty =
        DependencyProperty.Register(nameof(ActionButtonVisibility), typeof(Visibility), typeof(ScrollContainer), new PropertyMetadata(Visibility.Collapsed, OnActionVisibilityChanged));

    private static void OnActionVisibilityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ScrollContainer { IsLoaded: true } control)
        {
            control.CloseOverflow();
            control.ScrollToAlignment();
        }
    }

    private static void OnContentAlignmentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ScrollContainer control)
        {
            control.UpdateLayoutState();
            control.ScrollToAlignment();
        }
    }

    private void ScrollToAlignment()
    {
        UpdateOverflow();

        // Reset button visibility
        ScrollBackBtn.Visibility = Visibility.Collapsed;
        ScrollForwardBtn.Visibility = Visibility.Collapsed;
        scroller.Clip = null;

        if (ContentAlignment == ScrollContentAlignment.End)
        {
            // Scroll to the end
            if (Orientation == Orientation.Horizontal)
            {
                scroller.ChangeView(scroller.ScrollableWidth, null, null, true);
            }
            else
            {
                scroller.ChangeView(null, scroller.ScrollableHeight, null, true);
            }
        }
        else
        {
            // Scroll to the beginning
            scroller.ChangeView(0, 0, null, true);
        }

        scroller.LayoutUpdated -= ScrollerArranged;
        scroller.LayoutUpdated += ScrollerArranged;
    }

    private void ScrollerArranged(object? sender, object args)
    {
        scroller.LayoutUpdated -= ScrollerArranged;
        UpdateScrollButtonsVisibility();
        UpdateViewportClip();
    }

    private static void OnOrientationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ScrollContainer control)
        {
            control.UpdateOrientationState();
            control.UpdateLayoutState();
            control.ScrollToAlignment();
        }
    }

    private void UpdateOrientationState()
    {
        var stateName = Orientation == Orientation.Horizontal ? "HorizontalState" : "VerticalState";
        VisualStateManager.GoToState(this, stateName, true);
    }

    private void UpdateLayoutState()
    {
        var isHorizontal = Orientation == Orientation.Horizontal;
        var isStart = ContentAlignment == ScrollContentAlignment.Start;

        var stateName = (isHorizontal, isStart) switch
        {
            (true, true) => "HorizontalStartState",
            (true, false) => "HorizontalEndState",
            (false, true) => "VerticalStartState",
            (false, false) => "VerticalEndState",
        };

        VisualStateManager.GoToState(this, stateName, true);
    }

    private void Scroller_ViewChanging(object sender, ScrollViewerViewChangingEventArgs e)
    {
        UpdateScrollButtonsVisibility(e.FinalView.HorizontalOffset, e.FinalView.VerticalOffset);
    }

    private void ScrollBackBtn_Click(object sender, RoutedEventArgs e)
    {
        if (Orientation == Orientation.Horizontal)
        {
            scroller.ChangeView(scroller.HorizontalOffset - PageLength(), null, null);
        }
        else
        {
            scroller.ChangeView(null, scroller.VerticalOffset - PageLength(), null);
        }

        if (ScrollBackBtn.Visibility == Visibility.Collapsed)
        {
            ScrollForwardBtn.Focus(FocusState.Programmatic);
        }
    }

    private void ScrollForwardBtn_Click(object sender, RoutedEventArgs e)
    {
        if (Orientation == Orientation.Horizontal)
        {
            scroller.ChangeView(scroller.HorizontalOffset + PageLength(), null, null);
        }
        else
        {
            scroller.ChangeView(null, scroller.VerticalOffset + PageLength(), null);
        }

        if (ScrollForwardBtn.Visibility == Visibility.Collapsed)
        {
            ScrollBackBtn.Focus(FocusState.Programmatic);
        }
    }

    private void ScrollButton_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateViewportClip();
    }

    private double ButtonSpace(Button button)
    {
        if (button.Visibility != Visibility.Visible)
        {
            return 0;
        }

        // DesiredSize includes the outside margin. Leave a small gap on the item side too.
        var horizontal = Orientation == Orientation.Horizontal;
        var length = horizontal ? button.DesiredSize.Width : button.DesiredSize.Height;
        var available = horizontal ? scroller.ActualWidth : scroller.ActualHeight;
        return Math.Min(length + 2, available / 3);
    }

    private double PageLength()
    {
        // The opposite arrow appears as we leave an end. Overlap pages by both
        // button widths so no part of an item is permanently hidden between pages.
        var button = Math.Max(ButtonSpace(ScrollBackBtn), ButtonSpace(ScrollForwardBtn));
        var viewport = Orientation == Orientation.Horizontal ? scroller.ViewportWidth : scroller.ViewportHeight;
        return Math.Max(1, viewport - (2 * button));
    }

    private void UpdateViewportClip()
    {
        if (UseOverflow)
        {
            UpdateOverflowClip();
            return;
        }

        var before = ButtonSpace(ScrollBackBtn);
        var after = ButtonSpace(ScrollForwardBtn);
        if (before + after == 0)
        {
            scroller.Clip = null;
            return;
        }

        // Keep the viewport stable as arrows appear and disappear. Only the items
        // beneath the arrows are clipped, leaving the buttons and their focus rings intact.
        var clip = scroller.Clip ??= new RectangleGeometry();
        clip.Rect = Orientation == Orientation.Horizontal
            ? new Rect(before, 0, Math.Max(0, scroller.ActualWidth - before - after), scroller.ActualHeight)
            : new Rect(0, before, scroller.ActualWidth, Math.Max(0, scroller.ActualHeight - before - after));
    }

    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (UseOverflow)
        {
            if (IsLoaded)
            {
                ScrollToAlignment();
            }

            return;
        }

        UpdateScrollButtonsVisibility();
        UpdateViewportClip();
    }

    private void ContentGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        _ = DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded)
            {
                ScrollToAlignment();
            }
        });
    }

    private void UpdateScrollButtonsVisibility(double? horizontalOffset = null, double? verticalOffset = null)
    {
        if (UseOverflow)
        {
            return;
        }

        var previousBack = ScrollBackBtn.Visibility;
        var previousForward = ScrollForwardBtn.Visibility;
        var hOffset = horizontalOffset ?? scroller.HorizontalOffset;
        var vOffset = verticalOffset ?? scroller.VerticalOffset;

        if (Orientation == Orientation.Horizontal)
        {
            ScrollBackBtn.Visibility = hOffset > 1 ? Visibility.Visible : Visibility.Collapsed;
            ScrollForwardBtn.Visibility = scroller.ScrollableWidth > 0 && hOffset < scroller.ScrollableWidth - 1
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        else
        {
            ScrollBackBtn.Visibility = vOffset > 1 ? Visibility.Visible : Visibility.Collapsed;
            ScrollForwardBtn.Visibility = scroller.ScrollableHeight > 0 && vOffset < scroller.ScrollableHeight - 1
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        if (previousBack != ScrollBackBtn.Visibility || previousForward != ScrollForwardBtn.Visibility)
        {
            // A just-revealed button still has a zero DesiredSize. Its arranged
            // size can be unchanged, so SizeChanged alone misses this transition.
            scroller.LayoutUpdated -= ButtonsArranged;
            scroller.LayoutUpdated += ButtonsArranged;
        }
    }

    private void ButtonsArranged(object? sender, object args)
    {
        scroller.LayoutUpdated -= ButtonsArranged;
        UpdateViewportClip();
    }
}
