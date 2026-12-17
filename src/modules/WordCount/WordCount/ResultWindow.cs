// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.ApplicationModel.Resources;
using Windows.System;
using WinUIEx;

namespace WordCount
{
    internal sealed class ResultWindow : WindowEx
    {
        public ResultWindow(string message, ResourceLoader resources)
        {
            Title = resources.GetString("Title");
            Width = 440;
            Height = 260;
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsMaximizable = false;
                presenter.IsResizable = false;
            }

            var panel = new StackPanel
            {
                Padding = new Thickness(24),
                Spacing = 20,
            };
            panel.Children.Add(new TextBlock
            {
                Text = message,
                FontSize = 24,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            });
            var close = new Button { Content = resources.GetString("Close") };
            close.Click += (_, _) => Close();
            close.Loaded += (_, _) => close.Focus(FocusState.Programmatic);
            panel.Children.Add(close);
            var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
            escape.Invoked += (_, args) =>
            {
                args.Handled = true;
                Close();
            };
            panel.KeyboardAccelerators.Add(escape);
            Content = new ScrollViewer
            {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            this.CenterOnScreen();
        }
    }
}
