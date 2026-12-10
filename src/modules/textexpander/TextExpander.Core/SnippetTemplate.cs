// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Text.RegularExpressions;

namespace Microsoft.PowerToys.TextExpander;

internal static class SnippetTemplate
{
    // {{clipboard}}, or with :pick one of the recent copies in clipboard history; then, for only part of it, which kind. Its
    // groups don't capture, since every group costs every match an allocation; ClipboardVariable.TryParse reads the token.
    private const string ValuePatternText = @"\{\{(?:(?<fixed>date|time|datetime|isodate)|date:(?<format>[^}]*)|prompt(?<optional>\?)?:(?<label>[^}]*)|clipboard(?::pick)?(?::(?:email|link|phone|number))?)\}\}";

    // Without backtracking, a text full of unclosed "{{prompt:" takes linear time, not quadratic. The regex source
    // generator can't build that engine, so this is constructed once.
    private static readonly Regex VariablePattern = new(@"\$\|\$|" + ValuePatternText, RegexOptions.NonBacktracking);

    internal static IReadOnlyList<(int Start, int End)> FindVariables(string text)
    {
        var variables = new List<(int Start, int End)>();
        bool cursorPlaced = false;
        foreach (Match match in VariablePattern.Matches(text))
        {
            if (match.ValueSpan.SequenceEqual(Variables.CursorMarker))
            {
                if (cursorPlaced)
                {
                    continue;
                }

                cursorPlaced = true;
            }

            variables.Add((match.Index, match.Index + match.Length));
        }

        return variables;
    }

    internal static IReadOnlyList<SnippetToken> Parse(string text)
    {
        var tokens = new List<SnippetToken>();
        bool cursorPlaced = false;
        int last = 0;
        foreach (Match match in VariablePattern.Matches(text))
        {
            if (match.ValueSpan.SequenceEqual(Variables.CursorMarker))
            {
                if (cursorPlaced)
                {
                    continue;
                }

                AddLiteral(text.AsSpan(last, match.Index - last), tokens);
                tokens.Add(new(SnippetTokenKind.Cursor));
                cursorPlaced = true;
                last = match.Index + match.Length;
                continue;
            }

            AddLiteral(text.AsSpan(last, match.Index - last), tokens);
            if (match.ValueSpan.StartsWith("{{" + ClipboardVariable.Name, StringComparison.Ordinal))
            {
                _ = ClipboardVariable.TryParse(match.ValueSpan, out ClipboardVariable clipboard);
                tokens.Add(new(SnippetTokenKind.Clipboard, Clipboard: clipboard));
            }
            else if (match.Groups["label"].Success)
            {
                tokens.Add(new(SnippetTokenKind.Prompt, match.Groups["label"].Value, !match.Groups["optional"].Success));
            }
            else if (match.Groups["format"].Success)
            {
                tokens.Add(new(SnippetTokenKind.Date, match.Groups["format"].Value));
            }
            else
            {
                // {{date}}, {{time}}, {{datetime}} and {{isodate}} keep their name; Variables.FormatToken formats each.
                string name = match.Groups["fixed"].Value;
                tokens.Add(new(name == "time" ? SnippetTokenKind.Time : SnippetTokenKind.Date, name, Fixed: true));
            }

            last = match.Index + match.Length;
        }

        AddLiteral(text.AsSpan(last), tokens);
        return tokens;
    }

    internal static bool PicksFromClipboardHistory(string? text)
        => !string.IsNullOrEmpty(text)
            && text.Contains("{{clipboard:pick", StringComparison.Ordinal)
            && PicksFromClipboardHistory(Parse(text));

    internal static bool PicksFromClipboardHistory(IReadOnlyList<SnippetToken> tokens)
    {
        foreach (SnippetToken token in tokens)
        {
            if (token.Kind == SnippetTokenKind.Clipboard && token.Clipboard.PickCopy)
            {
                return true;
            }
        }

        return false;
    }

    private static void AddLiteral(ReadOnlySpan<char> text, List<SnippetToken> tokens)
    {
        while (!text.IsEmpty)
        {
            int next = text.IndexOfAny('\n', '\t');
            if (next < 0)
            {
                tokens.Add(new(SnippetTokenKind.Text, text.ToString()));
                return;
            }

            if (next > 0)
            {
                tokens.Add(new(SnippetTokenKind.Text, text[..next].ToString()));
            }

            tokens.Add(new(text[next] == '\n' ? SnippetTokenKind.LineBreak : SnippetTokenKind.Tab));
            text = text[(next + 1)..];
        }
    }
}
