// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.ViewModels;

/// <summary>
/// Specifies which text lines the page layout enables for each item.
/// </summary>
/// <remarks>
/// Grouping both flags lets <see cref="ListItemViewModel.TextLayout"/> notify bindings once per layout change.
/// Gallery tiles reserve space for each enabled line even when its text is blank.
/// </remarks>
public readonly record struct ListItemTextLayout
{
    /// <summary>
    /// Gets or initializes a value indicating whether the layout enables the title line.
    /// </summary>
    public bool ShowTitle { get; init; }

    /// <summary>
    /// Gets or initializes a value indicating whether the layout enables the subtitle line.
    /// </summary>
    public bool ShowSubtitle { get; init; }

    /// <summary>
    /// Gets a value indicating whether the layout enables at least one text line.
    /// </summary>
    public bool ShowText => ShowTitle || ShowSubtitle;

    /// <summary>
    /// Initializes a new instance of the <see cref="ListItemTextLayout"/> struct.
    /// </summary>
    /// <param name="showTitle">Whether to enable the title line.</param>
    /// <param name="showSubtitle">Whether to enable the subtitle line.</param>
    public ListItemTextLayout(bool showTitle, bool showSubtitle)
    {
        ShowTitle = showTitle;
        ShowSubtitle = showSubtitle;
    }
}
