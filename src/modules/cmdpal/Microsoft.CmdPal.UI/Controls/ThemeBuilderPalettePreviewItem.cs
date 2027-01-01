// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.CmdPal.UI.Controls;

public sealed partial class ThemeBuilderPalettePreviewItem : ObservableObject
{
    private readonly string _subtitle;
    private string? _sampleSubtitle;

    public ThemeBuilderPalettePreviewItem(
        string title,
        string subtitle,
        string glyph,
        string shortcut = "",
        IconInfoViewModel? icon = null)
    {
        Title = title;
        _subtitle = subtitle;
        Glyph = glyph;
        Shortcut = shortcut;

        // A null source key clears IconBox, including its fallback. Give sample
        // commands a local glyph key so IconBox always owns the displayed source.
        if (icon is null)
        {
            icon = new IconInfoViewModel(new IconInfo(glyph));
            icon.InitializeProperties();
        }

        Icon = icon;
    }

    public string Title { get; }

    public string Subtitle => _sampleSubtitle ?? _subtitle;

    public string Glyph { get; }

    public IconInfoViewModel Icon { get; }

    public IconSource PlaceholderSource => new FontIconSource { Glyph = Glyph, FontSize = 20 };

    public string Shortcut { get; }

    public bool HasShortcut => Shortcut.Length > 0;

    internal void SetSampleSubtitle(string? sample)
    {
        if (string.IsNullOrWhiteSpace(_subtitle))
        {
            SetProperty(ref _sampleSubtitle, sample, nameof(Subtitle));
        }
    }
}
