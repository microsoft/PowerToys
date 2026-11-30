// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml;

namespace Microsoft.CmdPal.UI.Helpers;

public static class TextBoxDeleteButton
{
    public static readonly DependencyProperty SlotVisibilityProperty =
        DependencyProperty.RegisterAttached("SlotVisibility", typeof(Visibility), typeof(TextBoxDeleteButton), new PropertyMetadata(Visibility.Visible))!;

    public static Visibility GetSlotVisibility(DependencyObject obj) => (Visibility)obj.GetValue(SlotVisibilityProperty);

    public static void SetSlotVisibility(DependencyObject obj, Visibility value) => obj.SetValue(SlotVisibilityProperty, value);
}
