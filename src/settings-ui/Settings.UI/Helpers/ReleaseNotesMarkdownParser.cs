// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Microsoft.PowerToys.Settings.UI.Helpers
{
    /// <summary>
    /// Splits release notes markdown into regular markdown segments and GitHub-flavored Markdown
    /// (GFM) alert segments (<c>[!NOTE]</c>, <c>[!TIP]</c>, <c>[!IMPORTANT]</c>, <c>[!WARNING]</c>,
    /// and <c>[!CAUTION]</c>) so What's New can render alerts as native styled callouts.
    /// </summary>
    public static class ReleaseNotesMarkdownParser
    {
        private static readonly Regex LinkReferenceDefinitionRegex = new Regex(
            @"^[ ]{0,3}\[([^\]\r\n]+)\]:[ \t]+\S",
            RegexOptions.Compiled);

        private static readonly Regex OrderedListStartRegex = new Regex(
            @"^\d{1,9}[.)](?:[ \t]|$)",
            RegexOptions.Compiled);

        private static readonly Regex ThematicBreakRegex = new Regex(
            @"^(?:-[ \t]*){3,}$|^(?:\*[ \t]*){3,}$|^(?:_[ \t]*){3,}$",
            RegexOptions.Compiled);

        private static readonly Regex SetextUnderlineRegex = new Regex(
            @"^(?:=+|-+)[ \t]*$",
            RegexOptions.Compiled);

        public enum AlertKind
        {
            Note,
            Tip,
            Important,
            Warning,
            Caution,
        }

        public readonly record struct Segment(AlertKind? Alert, string Markdown)
        {
            public bool IsAlert => Alert.HasValue;
        }

        public static IReadOnlyList<Segment> Parse(string markdown)
        {
            if (string.IsNullOrWhiteSpace(markdown))
            {
                return Array.Empty<Segment>();
            }

            string[] lines = SplitLines(markdown);
            var rawSegments = new List<Segment>();
            var markdownBuffer = new List<string>();
            var referenceDefinitions = new List<(string Label, string Line)>();

            bool inFencedCode = false;
            char fenceChar = '\0';
            int fenceLength = 0;
            bool inRegularBlockquote = false;
            bool foundAlert = false;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];

                if (inFencedCode)
                {
                    markdownBuffer.Add(line);
                    if (IsClosingFence(line, fenceChar, fenceLength))
                    {
                        inFencedCode = false;
                    }

                    continue;
                }

                if (TryParseOpeningFence(line, out char openedChar, out int openedLength))
                {
                    inFencedCode = true;
                    fenceChar = openedChar;
                    fenceLength = openedLength;
                    inRegularBlockquote = false;
                    markdownBuffer.Add(line);
                    continue;
                }

                if (TryExtractReferenceDefinition(line, out string refLabel))
                {
                    referenceDefinitions.Add((refLabel, line));
                }

                if (!inRegularBlockquote && TryParseAlertHeader(line, out AlertKind alertKind))
                {
                    foundAlert = true;
                    FlushMarkdownBuffer(markdownBuffer, rawSegments);

                    var alertLines = new List<string>();
                    bool lastAlertLineWasParagraph = true;
                    bool inAlertCodeFence = false;
                    char alertFenceChar = '\0';
                    int alertFenceLength = 0;

                    while (i + 1 < lines.Length)
                    {
                        string nextLine = lines[i + 1];
                        if (TryStripBlockquoteMarker(nextLine, out string stripped))
                        {
                            i++;
                            alertLines.Add(stripped);

                            if (inAlertCodeFence)
                            {
                                if (IsClosingFence(stripped, alertFenceChar, alertFenceLength))
                                {
                                    inAlertCodeFence = false;
                                }

                                lastAlertLineWasParagraph = false;
                            }
                            else if (TryParseOpeningFence(stripped, out char innerFenceChar, out int innerFenceLen))
                            {
                                inAlertCodeFence = true;
                                alertFenceChar = innerFenceChar;
                                alertFenceLength = innerFenceLen;
                                lastAlertLineWasParagraph = false;
                            }
                            else
                            {
                                lastAlertLineWasParagraph = !string.IsNullOrWhiteSpace(stripped)
                                    && !IsNonParagraphBlockLine(stripped);
                            }
                        }
                        else if (!inAlertCodeFence
                            && lastAlertLineWasParagraph
                            && !string.IsNullOrWhiteSpace(nextLine)
                            && !StartsBlockConstruct(nextLine))
                        {
                            i++;
                            alertLines.Add(nextLine);
                            lastAlertLineWasParagraph = true;
                        }
                        else
                        {
                            break;
                        }
                    }

                    string alertBody = TrimEmptyEdgeLines(alertLines);
                    rawSegments.Add(new Segment(alertKind, alertBody));
                    inRegularBlockquote = false;
                    continue;
                }

                if (TryStripBlockquoteMarker(line, out _))
                {
                    inRegularBlockquote = true;
                }
                else if (string.IsNullOrWhiteSpace(line) || StartsBlockConstruct(line))
                {
                    inRegularBlockquote = false;
                }

                markdownBuffer.Add(line);
            }

            if (!foundAlert)
            {
                return new[] { new Segment(null, markdown) };
            }

            FlushMarkdownBuffer(markdownBuffer, rawSegments);

            if (referenceDefinitions.Count == 0)
            {
                return rawSegments;
            }

            return AppendMissingReferenceDefinitions(rawSegments, referenceDefinitions);
        }

        private static string[] SplitLines(string text)
        {
            return text.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace("\r", "\n", StringComparison.Ordinal)
                .Split('\n');
        }

        private static void FlushMarkdownBuffer(List<string> buffer, List<Segment> segments)
        {
            if (buffer.Count == 0)
            {
                return;
            }

            string text = TrimEmptyEdgeLines(buffer);
            buffer.Clear();

            if (!string.IsNullOrWhiteSpace(text))
            {
                segments.Add(new Segment(null, text));
            }
        }

        private static string TrimEmptyEdgeLines(List<string> lines)
        {
            int start = 0;
            while (start < lines.Count && string.IsNullOrWhiteSpace(lines[start]))
            {
                start++;
            }

            int end = lines.Count - 1;
            while (end >= start && string.IsNullOrWhiteSpace(lines[end]))
            {
                end--;
            }

            if (start > end)
            {
                return string.Empty;
            }

            return string.Join("\r\n", lines.GetRange(start, end - start + 1));
        }

        private static bool TryStripBlockquoteMarker(string line, out string content)
        {
            int idx = SkipUpToThreeSpaces(line);
            if (idx < 0 || idx >= line.Length || line[idx] != '>')
            {
                content = null;
                return false;
            }

            idx++;
            if (idx < line.Length && line[idx] == ' ')
            {
                idx++;
                content = line.Substring(idx);
                return true;
            }

            if (idx < line.Length && line[idx] == '\t')
            {
                // CommonMark §5.1: a tab after '>' expands to a 4-column tab stop; one space is consumed by the blockquote marker.
                int spacesAfterMarker = Math.Max(0, 4 - (idx % 4) - 1);
                content = spacesAfterMarker == 0
                    ? line.Substring(idx + 1)
                    : string.Concat("   ".AsSpan(0, spacesAfterMarker), line.AsSpan(idx + 1));
                return true;
            }

            content = line.Substring(idx);
            return true;
        }

        private static bool TryParseAlertHeader(string line, out AlertKind kind)
        {
            kind = default;
            if (!TryStripBlockquoteMarker(line, out string content))
            {
                return false;
            }

            ReadOnlySpan<char> trimmed = content.AsSpan().Trim();
            if (trimmed.Length < 6 || trimmed[0] != '[' || trimmed[1] != '!' || trimmed[^1] != ']')
            {
                return false;
            }

            ReadOnlySpan<char> token = trimmed.Slice(2, trimmed.Length - 3);
            if (token.Equals("NOTE", StringComparison.OrdinalIgnoreCase))
            {
                kind = AlertKind.Note;
                return true;
            }

            if (token.Equals("TIP", StringComparison.OrdinalIgnoreCase))
            {
                kind = AlertKind.Tip;
                return true;
            }

            if (token.Equals("IMPORTANT", StringComparison.OrdinalIgnoreCase))
            {
                kind = AlertKind.Important;
                return true;
            }

            if (token.Equals("WARNING", StringComparison.OrdinalIgnoreCase))
            {
                kind = AlertKind.Warning;
                return true;
            }

            if (token.Equals("CAUTION", StringComparison.OrdinalIgnoreCase))
            {
                kind = AlertKind.Caution;
                return true;
            }

            return false;
        }

        private static bool TryParseOpeningFence(string line, out char fenceChar, out int fenceLength)
        {
            fenceChar = '\0';
            fenceLength = 0;

            int idx = SkipUpToThreeSpaces(line);
            if (idx < 0 || idx >= line.Length)
            {
                return false;
            }

            char ch = line[idx];
            if (ch != '`' && ch != '~')
            {
                return false;
            }

            int count = 0;
            while (idx + count < line.Length && line[idx + count] == ch)
            {
                count++;
            }

            if (count < 3)
            {
                return false;
            }

            // Backtick code fences cannot contain backticks in their info string (CommonMark §4.5).
            if (ch == '`' && line.IndexOf('`', idx + count) >= 0)
            {
                return false;
            }

            fenceChar = ch;
            fenceLength = count;
            return true;
        }

        private static bool IsClosingFence(string line, char fenceChar, int minLength)
        {
            int idx = SkipUpToThreeSpaces(line);
            if (idx < 0 || idx >= line.Length || line[idx] != fenceChar)
            {
                return false;
            }

            int count = 0;
            while (idx + count < line.Length && line[idx + count] == fenceChar)
            {
                count++;
            }

            if (count < minLength)
            {
                return false;
            }

            for (int i = idx + count; i < line.Length; i++)
            {
                if (line[i] != ' ' && line[i] != '\t')
                {
                    return false;
                }
            }

            return true;
        }

        private static bool StartsBlockConstruct(string line)
        {
            int idx = SkipUpToThreeSpaces(line);
            if (idx < 0 || idx >= line.Length)
            {
                return false;
            }

            string rest = line.Substring(idx);
            char first = rest[0];

            // ATX heading
            if (first == '#')
            {
                int hashes = 0;
                while (hashes < rest.Length && rest[hashes] == '#')
                {
                    hashes++;
                }

                if (hashes <= 6 && (hashes == rest.Length || rest[hashes] == ' ' || rest[hashes] == '\t'))
                {
                    return true;
                }
            }

            // Fenced code block
            if (TryParseOpeningFence(line, out _, out _))
            {
                return true;
            }

            // Thematic break or setext underline
            if (ThematicBreakRegex.IsMatch(rest) || SetextUnderlineRegex.IsMatch(rest))
            {
                return true;
            }

            // Unordered list item
            if ((first == '-' || first == '*' || first == '+')
                && (rest.Length == 1 || rest[1] == ' ' || rest[1] == '\t'))
            {
                return true;
            }

            // Ordered list item
            if (char.IsAsciiDigit(first) && OrderedListStartRegex.IsMatch(rest))
            {
                return true;
            }

            // HTML block or blockquote
            if (first == '<' || first == '>')
            {
                return true;
            }

            return false;
        }

        private static bool IsNonParagraphBlockLine(string line)
        {
            int idx = SkipUpToThreeSpaces(line);
            if (idx < 0 || idx >= line.Length)
            {
                return false;
            }

            string rest = line.Substring(idx);
            if (rest[0] == '#')
            {
                int hashes = 0;
                while (hashes < rest.Length && rest[hashes] == '#')
                {
                    hashes++;
                }

                if (hashes <= 6 && (hashes == rest.Length || rest[hashes] == ' ' || rest[hashes] == '\t'))
                {
                    return true;
                }
            }

            return ThematicBreakRegex.IsMatch(rest);
        }

        private static int SkipUpToThreeSpaces(string line)
        {
            int spaces = 0;
            while (spaces < line.Length && line[spaces] == ' ')
            {
                spaces++;
                if (spaces > 3)
                {
                    return -1;
                }
            }

            return spaces;
        }

        private static bool TryExtractReferenceDefinition(string line, out string label)
        {
            Match match = LinkReferenceDefinitionRegex.Match(line);
            if (match.Success)
            {
                label = match.Groups[1].Value;
                return true;
            }

            label = null;
            return false;
        }

        private static List<Segment> AppendMissingReferenceDefinitions(
            List<Segment> segments,
            List<(string Label, string Line)> referenceDefinitions)
        {
            var result = new List<Segment>(segments.Count);

            foreach (Segment segment in segments)
            {
                if (string.IsNullOrWhiteSpace(segment.Markdown) || !segment.Markdown.Contains('[', StringComparison.Ordinal))
                {
                    result.Add(segment);
                    continue;
                }

                StringBuilder missingDefinitions = null;
                HashSet<string> appendedLabels = null;
                foreach ((string label, string defLine) in referenceDefinitions)
                {
                    if (!segment.Markdown.Contains($"[{label}]", StringComparison.OrdinalIgnoreCase)
                        || segment.Markdown.Contains($"[{label}]:", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    appendedLabels ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (!appendedLabels.Add(label))
                    {
                        continue;
                    }

                    missingDefinitions ??= new StringBuilder();
                    missingDefinitions.AppendLine(defLine);
                }

                if (missingDefinitions is null)
                {
                    result.Add(segment);
                }
                else
                {
                    result.Add(new Segment(segment.Alert, $"{segment.Markdown}\r\n\r\n{missingDefinitions.ToString().TrimEnd()}"));
                }
            }

            return result;
        }
    }
}
