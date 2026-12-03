// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    /// <summary>
    /// The plain-text rules behind the snippet editor's replacement box: where its variables are,
    /// what Backspace and Delete remove next to one, where Insert variable puts a new one, and how
    /// the box's text maps to the replacement that is saved.
    /// </summary>
    internal static class TextExpanderTokenText
    {
        private const string Closing = "}}";

        /// <summary>Variables whose middle part Insert variable selects, ready to type over.</summary>
        private static readonly string[] EditablePrefixes = { "{{prompt:", "{{prompt?:", "{{date:" };

        /// <summary>Gets the variables in <paramref name="text"/>, in order, as start and end positions.</summary>
        public static IReadOnlyList<(int Start, int End)> FindVariables(string text)
            => SnippetTemplate.FindVariables(text ?? string.Empty);

        /// <summary>Whether the menu can insert a variable without adding a second cursor marker.</summary>
        public static bool CanInsertVariable(string text, string variable)
        {
            if (variable != Variables.CursorMarker)
            {
                return true;
            }

            if (string.IsNullOrEmpty(text) || !text.Contains(Variables.CursorMarker, StringComparison.Ordinal))
            {
                return true;
            }

            return !SnippetTemplate.Parse(text).Any(token => token.Kind == SnippetTokenKind.Cursor);
        }

        /// <summary>
        /// Finds the variable that the selection covers exactly or that a collapsed caret falls strictly inside.
        /// </summary>
        public static bool TryFindVariableAtSelection(string text, int selectionStart, int selectionEnd, out int tokenStart, out int tokenEnd)
        {
            text ??= string.Empty;
            int start = Math.Min(selectionStart, selectionEnd);
            int end = Math.Max(selectionStart, selectionEnd);
            foreach ((int variableStart, int variableEnd) in FindVariables(text))
            {
                bool selected = start == variableStart && end == variableEnd;
                bool caretInside = start == end && variableStart < start && start < variableEnd;
                if (selected || caretInside)
                {
                    tokenStart = variableStart;
                    tokenEnd = variableEnd;
                    return true;
                }
            }

            tokenStart = 0;
            tokenEnd = 0;
            return false;
        }

        /// <summary>Gets the variable that <paramref name="position"/> falls strictly inside, if any.</summary>
        public static (int Start, int End)? VariableAround(string text, int position)
        {
            foreach ((int Start, int End) variable in FindVariables(text))
            {
                if (variable.Start < position && position < variable.End)
                {
                    return variable;
                }
            }

            return null;
        }

        /// <summary>
        /// Gets the variable that Backspace (just before the caret) or Delete (just after it)
        /// removes whole, so a variable is never left half deleted. Null when the key acts as usual.
        /// </summary>
        public static (int Start, int End)? VariableToDelete(string text, int caret, bool backward)
        {
            foreach ((int Start, int End) variable in FindVariables(text))
            {
                if (backward ? variable.End == caret : variable.Start == caret)
                {
                    return variable;
                }
            }

            return null;
        }

        /// <summary>
        /// Gets the range Insert variable replaces. That is normally the selection, but never part of
        /// another variable: then the new one goes straight after it and nothing is replaced.
        /// </summary>
        public static (int Start, int End) InsertionRange(string text, int selectionStart, int selectionEnd)
        {
            (int Start, int End)? first = VariableAround(text, selectionStart);
            (int Start, int End)? last = VariableAround(text, selectionEnd);
            if (first == null && last == null)
            {
                return (selectionStart, selectionEnd);
            }

            int after = Math.Max(first?.End ?? 0, last?.End ?? 0);
            return (after, after);
        }

        /// <summary>
        /// Gets the selection after <paramref name="variable"/> is inserted at <paramref name="insertedAt"/>:
        /// a question's label or a date's format, ready to type over, or otherwise the caret just after it.
        /// </summary>
        public static (int Start, int Length) SelectionAfterInsert(string variable, int insertedAt)
        {
            foreach (string prefix in EditablePrefixes)
            {
                if (variable.Length >= prefix.Length + Closing.Length
                    && variable.StartsWith(prefix, StringComparison.Ordinal)
                    && variable.EndsWith(Closing, StringComparison.Ordinal))
                {
                    return (insertedAt + prefix.Length, variable.Length - prefix.Length - Closing.Length);
                }
            }

            return (insertedAt + variable.Length, 0);
        }

        /// <summary>
        /// Gets where Insert variable puts <paramref name="variable"/> (see <see cref="InsertionRange"/>) and what
        /// it selects then (see <see cref="SelectionAfterInsert"/>); with <paramref name="selectEditablePart"/>
        /// false, the caret goes after it. Returns null when a cursor marker is already present.
        /// </summary>
        public static (int Start, int End, int SelectionStart, int SelectionEnd)? PlanInsert(string text, int selectionStart, int selectionEnd, string variable, bool selectEditablePart)
        {
            if (!CanInsertVariable(text, variable))
            {
                return null;
            }

            (int start, int end) = InsertionRange(text, selectionStart, selectionEnd);
            (int selectStart, int selectLength) = selectEditablePart ? SelectionAfterInsert(variable, start) : (start + variable.Length, 0);
            return (start, end, selectStart, selectStart + selectLength);
        }

        /// <summary>
        /// Converts the box's text, as RichEdit reports it, to the replacement: paragraph \r becomes \n and the
        /// final extra \r is dropped. Every other character maps one to one, so positions stay valid.
        /// </summary>
        public static string FromEditor(string raw, int storyLength)
        {
            raw ??= string.Empty;
            if (raw.Length > 0 && raw.Length >= storyLength && raw[^1] == '\r')
            {
                raw = raw[..^1];
            }

            return raw.Replace('\r', '\n');
        }

        /// <summary>Converts a replacement's line breaks, in any form, to the box's paragraph marks.</summary>
        public static string ToEditor(string text)
            => SnippetFile.NormaliseNewlines(text ?? string.Empty).Replace('\n', '\r');

        /// <summary>
        /// Finds the one stretch that differs between two texts: where it starts, how many
        /// characters of <paramref name="before"/> it removed and what it put in their place.
        /// Keeps UTF-16 surrogate pairs whole so emojis and supplementary characters are never split.
        /// </summary>
        public static (int Start, int RemovedLength, string Inserted) Diff(string before, string after)
        {
            before ??= string.Empty;
            after ??= string.Empty;
            int shorter = Math.Min(before.Length, after.Length);

            int start = 0;
            while (start < shorter && before[start] == after[start])
            {
                start++;
            }

            if (start > 0 && char.IsHighSurrogate(before[start - 1]))
            {
                start--;
            }

            int end = 0;
            while (end < shorter - start && before[before.Length - 1 - end] == after[after.Length - 1 - end])
            {
                end++;
            }

            if (end > 0 && char.IsLowSurrogate(before[before.Length - end]))
            {
                end--;
            }

            return (start, before.Length - start - end, after.Substring(start, after.Length - start - end));
        }
    }
}
