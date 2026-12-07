// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    /// <summary>
    /// Suggests a non-conflicting trigger for a duplicated snippet using the engine's exact trigger-reach rules.
    /// </summary>
    internal static class TextExpanderTriggerSuggester
    {
        /// <summary>
        /// Gets a numbered copy of <paramref name="trigger"/> that isn't taken and, by the engine's rules in the
        /// current mode, can fire without blocking a longer trigger. The number goes after any leading symbols
        /// (<c>!mysig</c> gives <c>!2mysig</c>, not <c>!mysig2</c>, which typing <c>!mysig</c> would fire first).
        /// Empty when no number up to 999 works.
        /// </summary>
        public static string SuggestCopyTrigger(string trigger, IEnumerable<string> triggers, bool wordMode, bool caseSensitive = true)
        {
            StringComparison comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var takenSet = new HashSet<string>(triggers, caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            TriggerIndex takenIndex = TriggerIndex.Build(takenSet, caseSensitive);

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
            List<string> containingRest = takenSet.Where(other => other.Contains(rest, comparison)).ToList();

            // From the next number to 999, then from 2.
            for (int i = 0; i < 998; i++)
            {
                string number = (2 + ((first - 2 + i) % 998)).ToString(CultureInfo.InvariantCulture);
                string candidate = prefix + number + rest;
                if (takenSet.Contains(candidate))
                {
                    continue;
                }

                if (takenIndex.FindBlocker(candidate, wordMode, out int blockedAt) is not null)
                {
                    if (blockedAt >= prefix.Length + number.Length)
                    {
                        // Another trigger fires inside the part every copy shares.
                        return string.Empty;
                    }

                    continue;
                }

                if (!BlocksAnother(candidate, containingRest, takenIndex, wordMode, comparison))
                {
                    return candidate;
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Gets a value indicating whether adding <paramref name="candidate"/> to <paramref name="taken"/> would make it
        /// fire while one of <paramref name="longer"/> is being typed.
        /// </summary>
        private static bool BlocksAnother(string candidate, List<string> longer, TriggerIndex taken, bool wordMode, StringComparison comparison)
        {
            // An index of the candidate alone, matched alongside the taken ones, so theirs isn't rebuilt for each candidate.
            TriggerIndex added = TriggerIndex.Build(new[] { candidate }, comparison == StringComparison.Ordinal);
            foreach (string other in longer)
            {
                if (other.Length > candidate.Length
                    && other.Contains(candidate, comparison)
                    && taken.FindBlocker(other, wordMode, out _, added) is { } blocker
                    && string.Equals(blocker.Trigger, candidate, comparison))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
