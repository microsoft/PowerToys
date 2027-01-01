// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Microsoft.CmdPal.UI.Controls;

[ContentProperty(Name = nameof(Value))]
public sealed partial class ThemeBuilderPropertyRow : UserControl
{
    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(string), typeof(ThemeBuilderPropertyRow), new PropertyMetadata(string.Empty));

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public static readonly DependencyProperty LinkKeyProperty =
        DependencyProperty.Register(nameof(LinkKey), typeof(string), typeof(ThemeBuilderPropertyRow), new PropertyMetadata(string.Empty));

    public string LinkKey
    {
        get => (string)GetValue(LinkKeyProperty);
        set => SetValue(LinkKeyProperty, value);
    }

    private static bool HasLink(string key) => !string.IsNullOrEmpty(key);

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(object), typeof(ThemeBuilderPropertyRow), new PropertyMetadata(null, OnValueChanged));

    public object? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private static void OnValueChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var label = ((ThemeBuilderPropertyRow)sender).HeaderLabel;
        if (args.NewValue is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                AutomationProperties.SetLabeledBy(child, label);
            }
        }
        else if (args.NewValue is UIElement input)
        {
            AutomationProperties.SetLabeledBy(input, label);
        }
    }

    public ThemeBuilderPropertyRow()
    {
        InitializeComponent();
    }
}
