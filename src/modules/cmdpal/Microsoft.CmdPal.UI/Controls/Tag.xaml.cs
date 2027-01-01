// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CommandPalette.Extensions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.CmdPal.UI.Controls;

[TemplatePart(Name = TagIconBox, Type = typeof(IconBox))]

public partial class Tag : Control
{
    internal const string TagIconBox = "PART_Icon";

    public OptionalColor? BackgroundColor
    {
        get => (OptionalColor?)GetValue(BackgroundColorProperty);
        set => SetValue(BackgroundColorProperty, value);
    }

    public OptionalColor? ForegroundColor
    {
        get => (OptionalColor?)GetValue(ForegroundColorProperty);
        set => SetValue(ForegroundColorProperty, value);
    }

    public bool HasIcon => Icon?.HasIcon(this.ActualTheme == ElementTheme.Light) ?? false;

    public IconInfoViewModel? Icon
    {
        get => (IconInfoViewModel?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string? Text
    {
        get => (string?)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public static readonly DependencyProperty ForegroundColorProperty =
        DependencyProperty.Register(nameof(ForegroundColor), typeof(OptionalColor), typeof(Tag), new PropertyMetadata(null, OnForegroundColorPropertyChanged));

    public static readonly DependencyProperty BackgroundColorProperty =
        DependencyProperty.Register(nameof(BackgroundColor), typeof(OptionalColor), typeof(Tag), new PropertyMetadata(null, OnBackgroundColorPropertyChanged));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(IconInfoViewModel), typeof(Tag), new PropertyMetadata(null));

    public static readonly DependencyProperty TextProperty =
    DependencyProperty.Register(nameof(Text), typeof(string), typeof(Tag), new PropertyMetadata(null));

    public Tag()
    {
        this.DefaultStyleKey = typeof(Tag);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        if (GetTemplateChild(TagIconBox) is IconBox iconBox)
        {
            iconBox.SourceRequested += IconProvider.SourceRequested20;
            iconBox.Visibility = HasIcon ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static void OnForegroundColorPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Tag tag)
        {
            return;
        }

        if (tag.ForegroundColor is not null &&
            OptionalColorBrushCacheProvider.Convert(tag.ForegroundColor.Value) is SolidColorBrush brush)
        {
            tag.Foreground = brush;

            // If we have a BG color, then don't apply a border.
            if (tag.BackgroundColor is OptionalColor bg && bg.HasValue)
            {
                tag.ClearValue(BorderBrushProperty);
            }
            else
            {
                // Otherwise (no background), use the FG as the border
                tag.BorderBrush = brush;
            }
        }
        else
        {
            tag.ClearValue(ForegroundProperty);
            tag.ClearValue(BorderBrushProperty);
        }
    }

    private static void OnBackgroundColorPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Tag tag)
        {
            return;
        }

        if (tag.BackgroundColor is not null &&
            OptionalColorBrushCacheProvider.Convert(tag.BackgroundColor.Value) is SolidColorBrush brush)
        {
            tag.Background = brush;

            // If we have a FG color, then don't apply a border.
            if (tag.ForegroundColor is OptionalColor fg && fg.HasValue)
            {
                tag.ClearValue(BorderBrushProperty);
            }
            else
            {
                // Otherwise (no foreground), use the FG as the border
                tag.BorderBrush = brush;
            }
        }
        else
        {
            // No BG color here.
            tag.ClearValue(BackgroundProperty);

            // If we have a FG color, then don't apply a border.
            if (tag.ForegroundColor is OptionalColor fg && fg.HasValue)
            {
                tag.BorderBrush = tag.Foreground;
            }
            else
            {
                // Otherwise (no foreground), use the FG as the border
                tag.ClearValue(BorderBrushProperty);
            }
        }
    }
}
