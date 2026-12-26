// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Buffers;

namespace AdvancedPaste.Helpers;

public static class SingleLineTextHelper
{
    // CR, LF, VT, FF, NEL, LS and PS. Every other char.IsWhiteSpace character is a space separator or tab.
    private static readonly SearchValues<char> LineBreaks = SearchValues.Create("\n\r\v\f\u0085\u2028\u2029");

    public static string Convert(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        ReadOnlySpan<char> input = text.AsSpan().Trim();
        if (!input.ContainsAny(LineBreaks))
        {
            return input.Length == text.Length ? text : input.ToString();
        }

        return string.Create(Collapse(input, default), text, static (destination, source) => Collapse(source.AsSpan().Trim(), destination));
    }

    // Replaces each whitespace run that contains a line break with one space and keeps everything else.
    // Measures the result when destination is empty, otherwise writes it; a changed result is never empty.
    private static int Collapse(ReadOnlySpan<char> input, Span<char> destination)
    {
        int written = 0;
        int segment = 0;
        int found;
        while ((found = input[segment..].IndexOfAny(LineBreaks)) >= 0)
        {
            int start = segment + found;
            while (start > segment && char.IsWhiteSpace(input[start - 1]))
            {
                start--;
            }

            int end = segment + found + 1;
            while (end < input.Length && char.IsWhiteSpace(input[end]))
            {
                end++;
            }

            int length = start - segment;
            if (!destination.IsEmpty)
            {
                input[segment..start].CopyTo(destination[written..]);
                destination[written + length] = ' ';
            }

            written += length + 1;
            segment = end;
        }

        if (!destination.IsEmpty)
        {
            input[segment..].CopyTo(destination[written..]);
        }

        return written + input.Length - segment;
    }
}
