// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using KeyboardManagerEditorUI.Interop;

namespace KeyboardManagerEditorUI.Helpers
{
    /// <summary>
    /// Ranks Keyboard Manager key-picker search results so media keys such as
    /// Play/Pause Media can be found by the names people actually type.
    /// </summary>
    internal static class KeySearchHelper
    {
        internal const int PlayPauseMediaKeyCode = 0xB3;

        private static readonly HashSet<string> PlayPauseMediaAliases = new(StringComparer.Ordinal)
        {
            "play pause",
            "playpause",
            "play pause media",
            "media play pause",
            "pause play",
        };

        public static string Normalize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(text.Length);
            bool previousWasSpace = false;
            foreach (char raw in text.Trim())
            {
                char c = char.ToLowerInvariant(raw);
                if (c is '/' or '-' or '_' or '\\' || char.IsWhiteSpace(c))
                {
                    if (!previousWasSpace && builder.Length > 0)
                    {
                        builder.Append(' ');
                        previousWasSpace = true;
                    }

                    continue;
                }

                builder.Append(c);
                previousWasSpace = false;
            }

            return builder.ToString().Trim();
        }

        public static List<KeyNameEntry> FilterAndRank(IEnumerable<KeyNameEntry> keys, string? query)
        {
            ArgumentNullException.ThrowIfNull(keys);

            string normalizedQuery = Normalize(query);
            if (normalizedQuery.Length == 0)
            {
                return keys.ToList();
            }

            return keys
                .Select((key, index) => (key, index, score: Score(key, normalizedQuery)))
                .Where(item => item.score >= 0)
                .OrderBy(item => item.score)
                .ThenBy(item => item.index)
                .Select(item => item.key)
                .ToList();
        }

        internal static int Score(KeyNameEntry key, string normalizedQuery)
        {
            string normalizedName = Normalize(key.DisplayName);
            if (normalizedName.Length == 0 || normalizedQuery.Length == 0)
            {
                return -1;
            }

            if (normalizedName == normalizedQuery)
            {
                return 0;
            }

            if (key.KeyCode == PlayPauseMediaKeyCode && PlayPauseMediaAliases.Contains(normalizedQuery))
            {
                return 0;
            }

            if (normalizedName.StartsWith(normalizedQuery, StringComparison.Ordinal))
            {
                return 1;
            }

            string[] queryTokens = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] nameTokens = normalizedName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (queryTokens.Length > 0 &&
                queryTokens.All(queryToken => nameTokens.Any(nameToken =>
                    nameToken.StartsWith(queryToken, StringComparison.Ordinal) ||
                    nameToken.Contains(queryToken, StringComparison.Ordinal))))
            {
                return 2;
            }

            if (normalizedName.Contains(normalizedQuery, StringComparison.Ordinal))
            {
                return 3;
            }

            string compactName = normalizedName.Replace(" ", string.Empty, StringComparison.Ordinal);
            string compactQuery = normalizedQuery.Replace(" ", string.Empty, StringComparison.Ordinal);
            if (compactQuery.Length > 0 && compactName.Contains(compactQuery, StringComparison.Ordinal))
            {
                return 4;
            }

            return -1;
        }
    }
}
