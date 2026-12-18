// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;

namespace Microsoft.CmdPal.Common.Text;

/// <summary>
/// Provides text truncation for previews.
/// </summary>
public static class TextPreview
{
    /// <summary>
    /// Truncates text to the specified maximum length, appending an ellipsis when truncated.
    /// </summary>
    /// <param name="text">The text to truncate.</param>
    /// <param name="maxLength">The maximum length of the returned text. Must be greater than zero.</param>
    /// <returns>
    /// The original text if it does not exceed <paramref name="maxLength"/>; otherwise, a truncated prefix followed by
    /// an ellipsis.
    /// </returns>
    public static string Truncate(string text, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);

        if (text.Length <= maxLength)
        {
            return text;
        }

        // Two adjacent printable ASCII characters always have a break between them
        // Avoid scanning the whole prefix for long lines such as base64
        var cut = maxLength - 1;
        if (cut > 0 && text[cut - 1] is >= ' ' and <= '~' && text[cut] is >= ' ' and <= '~')
        {
            return string.Concat(text.AsSpan(0, cut), "…");
        }

        // Include the next rune when checking the boundary so we don't split a text element
        var prefix = text.AsSpan(0, maxLength + 1);
        var length = 0;
        while (length < cut)
        {
            var next = length + StringInfo.GetNextTextElementLength(prefix[length..]);
            if (next >= maxLength)
            {
                break;
            }

            length = next;
        }

        return string.Concat(prefix[..length], "…");
    }
}
