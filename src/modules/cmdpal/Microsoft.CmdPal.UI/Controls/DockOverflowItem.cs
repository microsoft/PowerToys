// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.CmdPal.UI.Controls;

public sealed record DockOverflowItem(string Label, IconInfoViewModel? Icon, IconSource? Placeholder, DockItemViewModel? Command)
{
    private readonly (string Title, string Subtitle) _lines = SplitLabel(Label);

    public string Title => _lines.Title;

    public string Subtitle => _lines.Subtitle;

    // ListViewItem uses the item's string representation as its accessible name.
    public override string ToString() => Label;

    private static (string Title, string Subtitle) SplitLabel(string label)
    {
        var text = label.Trim();
        var separator = text.AsSpan().IndexOfAny('\r', '\n');
        return separator < 0
            ? (text, string.Empty)
            : (text[..separator].TrimEnd(), text[(separator + 1)..].TrimStart());
    }
}
