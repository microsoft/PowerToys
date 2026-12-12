// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Dock;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Microsoft.CmdPal.UI.Tray;

internal sealed partial class TrayDockPageHost(ContentControl host) : IDockPageHost
{
    public event EventHandler? Opened;

    public event EventHandler? Closed;

    /// <summary>
    /// Raised when the hosted page's details pane needs a different width.
    /// </summary>
    public event EventHandler? DetailsPaneWidthChanged;

    public bool IsOpen { get; private set; }

    public int DetailsPaneWidth => Content?.DetailsPaneWidth ?? 0;

    public DockPageControl? Content
    {
        get => host.Content as DockPageControl;
        set
        {
            if (Content is { } previous)
            {
                previous.DetailsPaneWidthChanged -= Content_DetailsPaneWidthChanged;
            }

            host.Content = value;
            if (value is not null)
            {
                value.DetailsPaneWidthChanged += Content_DetailsPaneWidthChanged;
            }
        }
    }

    private void Content_DetailsPaneWidthChanged(object? sender, EventArgs e)
    {
        DetailsPaneWidthChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Show(FrameworkElement anchor, FlyoutPlacementMode placement)
    {
        IsOpen = true;
        host.Visibility = Visibility.Visible;
        Opened?.Invoke(this, EventArgs.Empty);
    }

    public void Hide()
    {
        if (!IsOpen)
        {
            return;
        }

        IsOpen = false;
        host.Visibility = Visibility.Collapsed;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose() => Hide();
}
