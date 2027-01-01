// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.CmdPal.Common.Text;

namespace Microsoft.CmdPal.Ext.ClipboardHistory.Helpers;

/// <summary>
/// Provides methods for formatting clipboard details as Markdown.
/// </summary>
internal static class DetailsMarkdownHelper
{
    private const int MaxPreviewLength = 16_384;

    /// <summary>
    /// Formats a text preview as a fenced Markdown block.
    /// </summary>
    /// <remarks>The fence length is extended as needed to avoid conflicts with backticks in the preview.</remarks>
    /// <param name="text">The text to format, or <see langword="null"/>.</param>
    /// <returns>
    /// An empty string if <paramref name="text"/> is <see langword="null"/> or empty; otherwise, a fenced Markdown block
    /// containing the truncated preview.
    /// </returns>
    public static string BuildTextBody(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        // Bound only the preview, before fencing it so the Markdown stays valid
        var preview = TextPreview.Truncate(text, MaxPreviewLength);
        var fenceLength = 3;
        var run = 0;
        foreach (var character in preview)
        {
            run = character == '`' ? run + 1 : 0;
            fenceLength = Math.Max(fenceLength, run + 1);
        }

        var fence = new string('`', fenceLength);
        return $"{fence}text\n{preview}\n{fence}";
    }
}
