// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Common.Text;

namespace Microsoft.CmdPal.UI.ViewModels;

/// <summary>
/// Provides the original list-item text and its presentation-ready forms.
/// </summary>
/// <remarks>Retains the full text for search and accessibility while exposing bounded label and tooltip
/// text.</remarks>
public readonly struct ListItemText
{
    private const int MaxLabelLength = 512;
    private const int MaxToolTipLength = 1024;

    private readonly string? _text;

    public ListItemText(string? text)
    {
        _text = text;
    }

    /// <summary>
    /// Gets the label text, limited to the maximum supported length.
    /// </summary>
    /// <remarks>
    /// Limit the input before WinUI lays out long lines with CharacterSpacing (#52777), TextTrimming handles the visible ellipsis.
    /// </remarks>
    /// <remarks>When truncation is required, a trailing unmatched high surrogate is excluded.</remarks>
    public string Label
    {
        get
        {
            if (_text is null || _text.Length <= MaxLabelLength)
            {
                return _text ?? string.Empty;
            }

            var length = MaxLabelLength;
            if (char.IsHighSurrogate(_text[length - 1]))
            {
                length--;
            }

            return _text[..length];
        }
    }

    /// <summary>
    /// Gets the label displayed for the gallery item.
    /// </summary>
    public string GalleryLabel
    {
        get
        {
            var label = Label;
            return string.IsNullOrWhiteSpace(label) ? " " : label;
        }
    }

    /// <summary>
    /// Gets the tooltip text for the gallery item, truncated to a maximum length.
    /// </summary>
    public string ToolTip => TextPreview.Truncate(_text ?? string.Empty, MaxToolTipLength);

    /// <summary>
    /// Converts a string to a <see cref="ListItemText"/>.
    /// </summary>
    /// <remarks>
    /// Let x:Bind use the original Title and Subtitle notifications without a function binding.
    /// </remarks>
    /// <param name="value">The string to convert.</param>
    public static explicit operator ListItemText(string? value)
    {
        return new ListItemText(value);
    }
}
