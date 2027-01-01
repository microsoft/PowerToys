// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.Dock;

public sealed partial class Dock2GoItemLayout : NonVirtualizingLayout
{
    private const double ItemSpacing = 2;

    private double[] _widths = [];
    private double _stripWidth;
    private Button? _overflowButton;

    internal int VisibleItemCount { get; private set; }

    internal void SetOverflowButton(Button button)
    {
        _overflowButton = button;
        InvalidateArrange();
    }

    protected override Size MeasureOverride(NonVirtualizingLayoutContext context, Size availableSize)
    {
        var children = context.Children;
        if (_widths.Length != children.Count)
        {
            _widths = new double[children.Count];
        }

        var itemConstraint = new Size(double.PositiveInfinity, availableSize.Height);
        var height = 0d;
        for (var index = 0; index < children.Count; index++)
        {
            var item = children[index];
            item.Measure(itemConstraint);
            _widths[index] = item.DesiredSize.Width;
            height = Math.Max(height, item.DesiredSize.Height);
        }

        _stripWidth = Dock2GoLayout.GetItemStripWidth(_widths, ItemSpacing);
        return new Size(Math.Min(_stripWidth, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(NonVirtualizingLayoutContext context, Size finalSize)
    {
        var children = context.Children;
        var overflow = _overflowButton;
        VisibleItemCount = Dock2GoLayout.CountVisibleItems(_widths, finalSize.Width, ItemSpacing, overflow?.Width ?? 0);
        var hasOverflow = VisibleItemCount < children.Count;
        var x = hasOverflow ? 0 : (finalSize.Width - _stripWidth) / 2;
        Control? displacedFocus = null;

        for (var index = 0; index < children.Count; index++)
        {
            var item = (DockItemControl)children[index];
            var visible = index < VisibleItemCount;
            if (item.IsTabStop != visible)
            {
                if (!visible && item.FocusState != FocusState.Unfocused)
                {
                    displacedFocus = item;
                }

                // Keep measuring hidden commands so live labels can move back into the band.
                item.IsTabStop = visible;
                item.IsHitTestVisible = visible;
                item.Opacity = visible ? 1 : 0;
                AutomationProperties.SetAccessibilityView(item, visible ? AccessibilityView.Content : AccessibilityView.Raw);
            }

            var width = _widths[index];
            item.Arrange(new Rect(visible ? x : finalSize.Width, 0, width, finalSize.Height));
            x += width + ItemSpacing;
        }

        if (overflow is not null)
        {
            var visibility = hasOverflow ? Visibility.Visible : Visibility.Collapsed;
            if (overflow.Visibility != visibility)
            {
                if (!hasOverflow)
                {
                    if (overflow.FocusState != FocusState.Unfocused || overflow.Flyout.IsOpen)
                    {
                        displacedFocus = overflow;
                    }

                    overflow.Flyout.Hide();
                }

                overflow.Visibility = visibility;
            }

            if (displacedFocus is { } previous && children.Count > 0)
            {
                var target = hasOverflow ? overflow : (Control)children[^1];
                target.DispatcherQueue.TryEnqueue(() =>
                {
                    if (target.IsLoaded && target.IsTabStop &&
                        (previous.FocusState != FocusState.Unfocused || (target.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is null)))
                    {
                        target.Focus(FocusState.Keyboard);
                    }
                });
            }
        }

        return finalSize;
    }
}
