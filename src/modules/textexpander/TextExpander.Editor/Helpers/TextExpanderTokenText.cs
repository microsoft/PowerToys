// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    /// <summary>
    /// The plain-text rules behind the snippet editor's replacement box: where its variables are,
    /// what Backspace and Delete remove next to one, where Insert variable puts a new one, and how
    /// the box's text maps to the replacement that is saved.
    /// </summary>
    internal static class TextExpanderTokenText
    {
        private const string DatePrefix = "{{date:";
        private const string Closing = "}}";

        /// <summary>Gets the variables in <paramref name="text"/>, in order, as start and end positions.</summary>
        public static IReadOnlyList<(int Start, int End)> FindVariables(string text)
            => SnippetTemplate.FindVariables(text ?? string.Empty);

        /// <summary>Whether the menu can insert a variable without adding a second cursor marker.</summary>
        public static bool CanInsertVariable(string text, string variable)
            => variable != Variables.CursorMarker || !(text?.Contains(Variables.CursorMarker, StringComparison.Ordinal) ?? false);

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
        /// Gets the variable that the selection covers exactly, or that a collapsed caret falls strictly inside, if any.
        /// </summary>
        public static (int Start, int End)? VariableAtSelection(string text, int selectionStart, int selectionEnd)
        {
            int start = Math.Min(selectionStart, selectionEnd);
            int end = Math.Max(selectionStart, selectionEnd);
            foreach ((int Start, int End) variable in FindVariables(text))
            {
                bool selected = start == variable.Start && end == variable.End;
                bool caretInside = start == end && variable.Start < start && start < variable.End;
                if (selected || caretInside)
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
            int normalizedStart = Math.Min(selectionStart, selectionEnd);
            int normalizedEnd = Math.Max(selectionStart, selectionEnd);
            (int Start, int End)? first = null;
            (int Start, int End)? last = null;
            foreach ((int Start, int End) variable in FindVariables(text))
            {
                if (variable.Start < normalizedStart && normalizedStart < variable.End)
                {
                    first = variable;
                }

                if (variable.Start < normalizedEnd && normalizedEnd < variable.End)
                {
                    last = variable;
                }
            }

            if (first == null && last == null)
            {
                return (normalizedStart, normalizedEnd);
            }

            int after = Math.Max(first?.End ?? 0, last?.End ?? 0);
            return (after, after);
        }

        /// <summary>
        /// Gets the selection after <paramref name="variable"/> is inserted at <paramref name="insertedAt"/>:
        /// a custom date's format, ready to type over, or otherwise the caret just after it.
        /// </summary>
        public static (int Start, int Length) SelectionAfterInsert(string variable, int insertedAt)
        {
            if (variable.Length >= DatePrefix.Length + Closing.Length
                && variable.StartsWith(DatePrefix, StringComparison.Ordinal)
                && variable.EndsWith(Closing, StringComparison.Ordinal))
            {
                return (insertedAt + DatePrefix.Length, variable.Length - DatePrefix.Length - Closing.Length);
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

            int end = 0;
            while (end < shorter - start && before[before.Length - 1 - end] == after[after.Length - 1 - end])
            {
                end++;
            }

            return (start, before.Length - start - end, after.Substring(start, after.Length - start - end));
        }
    }
}
