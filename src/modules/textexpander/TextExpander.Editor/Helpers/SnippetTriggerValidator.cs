// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    /// <summary>Validates snippet triggers and suggests reachable duplicate triggers.</summary>
    internal static class SnippetTriggerValidator
    {
        public static string ValidateSnippet(
            SnippetFile file,
            int? id,
            string trigger,
            bool caseSensitive,
            Func<string, string> getResourceString,
            string unloadedFileError)
        {
            if (!SnippetFile.IsValidTrigger(trigger, out SnippetProblem problem))
            {
                return DescribeProblem(problem, getResourceString);
            }

            if (file == null)
            {
                return unloadedFileError;
            }

            SnippetFile.Entry clash = file.FindDuplicate(trigger, ignoringId: id, caseSensitive);
            if (clash != null)
            {
                return string.Format(
                    CultureInfo.CurrentCulture,
                    getResourceString("TextExpander_DuplicateTrigger"),
                    clash.Trigger);
            }

            return null;
        }

        public static string SuggestDuplicateTrigger(SnippetFile file, int id, bool requireWordBoundary, bool caseSensitive)
        {
            if (file == null)
            {
                return null;
            }

            SnippetFile.Entry source = file.Snippets.FirstOrDefault(s => s.Id == id);
            return source == null
                ? null
                : SuggestCopyTrigger(source.Trigger, file.Snippets.Select(s => s.Trigger), requireWordBoundary, caseSensitive);
        }

        /// <summary>
        /// Gets a numbered copy of <paramref name="trigger"/> that isn't taken and, by the engine's rules in the
        /// current mode, can fire without blocking a longer trigger. The number goes after any leading symbols
        /// (<c>!mysig</c> gives <c>!2mysig</c>, not <c>!mysig2</c>, which typing <c>!mysig</c> would fire first).
        /// Empty when no number up to 999 works.
        /// </summary>
        public static string SuggestCopyTrigger(string trigger, IEnumerable<string> triggers, bool wordMode, bool caseSensitive = true)
        {
            var taken = new TextExpanderTriggerSet(triggers, caseSensitive);
            StringComparison comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

            int insertAt = 0;
            while (insertAt < trigger.Length && !char.IsLetterOrDigit(trigger[insertAt]))
            {
                insertAt++;
            }

            if (insertAt == trigger.Length)
            {
                // Only symbols, so a number after them would extend the trigger itself.
                insertAt = 0;
            }

            // A copy made here before already has its number in that place.
            int digits = 0;
            while (insertAt + digits < trigger.Length && char.IsAsciiDigit(trigger[insertAt + digits]))
            {
                digits++;
            }

            int first = 2;
            if (digits is > 0 and <= 3 && trigger[insertAt] != '0')
            {
                first = int.Parse(trigger.AsSpan(insertAt, digits), CultureInfo.InvariantCulture) + 1;
            }
            else
            {
                digits = 0;
            }

            string prefix = trigger[..insertAt];
            string rest = trigger[(insertAt + digits)..];

            // Every copy contains the part after the number, so only these can contain a copy.
            List<string> containingRest = taken.Triggers.Where(other => other.Contains(rest, comparison)).ToList();

            // From the next number to 999, then from 2.
            for (int i = 0; i < 998; i++)
            {
                string number = (2 + ((first - 2 + i) % 998)).ToString(CultureInfo.InvariantCulture);
                string candidate = prefix + number + rest;
                if (taken.Contains(candidate))
                {
                    continue;
                }

                if (TextExpanderTriggerReach.FindBlocker(candidate, taken, wordMode, out int blockedAt) is not null)
                {
                    if (blockedAt >= prefix.Length + number.Length)
                    {
                        // Another trigger fires inside the part every copy shares.
                        return string.Empty;
                    }

                    continue;
                }

                if (!BlocksAnother(candidate, containingRest, taken, wordMode, comparison))
                {
                    return candidate;
                }
            }

            return string.Empty;
        }

        private static string DescribeProblem(SnippetProblem problem, Func<string, string> getResourceString) => getResourceString(problem switch
        {
            SnippetProblem.EmptyTrigger => "TextExpander_Problem_EmptyTrigger",
            SnippetProblem.TriggerHasLineBreak => "TextExpander_Problem_TriggerHasLineBreak",
            SnippetProblem.TriggerStartsWithHiddenCharacter => "TextExpander_Problem_TriggerStartsWithHiddenCharacter",
            SnippetProblem.TriggerHasOuterSpace => "TextExpander_Problem_TriggerHasOuterSpace",
            SnippetProblem.TriggerHasControlCharacter => "TextExpander_Problem_TriggerHasControlCharacter",
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        });

        /// <summary>
        /// Gets a value indicating whether adding <paramref name="candidate"/> to <paramref name="taken"/> would make it
        /// fire while one of <paramref name="longer"/> is being typed.
        /// </summary>
        private static bool BlocksAnother(string candidate, List<string> longer, TextExpanderTriggerSet taken, bool wordMode, StringComparison comparison)
        {
            // An index of the candidate alone, matched alongside the taken ones, so theirs isn't rebuilt for each candidate.
            TriggerIndex added = TriggerIndex.Build(new[] { candidate }, comparison == StringComparison.Ordinal);
            foreach (string other in longer)
            {
                if (other.Length > candidate.Length
                    && other.Contains(candidate, comparison)
                    && TextExpanderTriggerReach.FindBlocker(other, taken, wordMode, out _, added) is { } blocker
                    && string.Equals(blocker.Trigger, candidate, comparison))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
