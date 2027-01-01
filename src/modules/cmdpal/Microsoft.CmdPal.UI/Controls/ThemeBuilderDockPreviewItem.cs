// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.CmdPal.UI.Controls;

public sealed record ThemeBuilderDockPreviewItem(
    string Title,
    string Subtitle,
    bool ShowTitle,
    bool ShowSubtitle,
    string Glyph,
    string AutomationName,
    IconInfoViewModel? Icon = null,
    DockLabelWidthConstraints? LabelWidthConstraints = null,
    bool UseTabularDigits = false,
    bool UseTrailingLabelAlignment = false,
    string? Tooltip = null)
{
    public IconSource PlaceholderSource => new FontIconSource { Glyph = Glyph, FontSize = 16 };

    internal static ThemeBuilderDockPreviewItem FromSettings(
        DockBandSettings band,
        bool showLabels,
        string glyph,
        string unavailable,
        string? title,
        string? subtitle,
        IconInfoViewModel? icon)
    {
        // A settings snapshot has no live items. Keep missing commands icon-only
        // instead of reserving label space for internal command or provider IDs.
        var name = DisplayText(title);
        var detail = DisplayText(subtitle);
        var showTitle = name.Length > 0 && band.ResolveShowTitles(showLabels);
        var showSubtitle = detail.Length > 0 && band.ResolveShowSubtitles(showLabels);
        var tooltip = (name.Length, detail.Length) switch
        {
            (0, 0) => unavailable,
            (0, _) => detail,
            (_, 0) => name,
            _ => $"{name}\n{detail}",
        };

        return new(
            showTitle ? name : string.Empty,
            showSubtitle ? detail : string.Empty,
            showTitle,
            showSubtitle,
            glyph,
            tooltip,
            icon,
            Tooltip: tooltip);

        string DisplayText(string? text)
        {
            var value = text?.Trim() ?? string.Empty;
            return value == band.CommandId || value == band.ProviderId ? string.Empty : value;
        }
    }
}
