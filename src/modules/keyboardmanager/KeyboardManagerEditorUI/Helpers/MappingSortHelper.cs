// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Settings;

namespace KeyboardManagerEditorUI.Helpers
{
    internal static class MappingSortHelper
    {
        internal static IEnumerable<T> Sort<T>(
            IEnumerable<T> items,
            MappingSortOrder sortOrder,
            StringComparer? stringComparer = null)
            where T : IToggleableShortcut
        {
            if (sortOrder == MappingSortOrder.Default)
            {
                return items;
            }

            IComparer<IToggleableShortcut> comparer = new ShortcutAlphabeticalComparer(stringComparer ?? StringComparer.CurrentCultureIgnoreCase);
            return sortOrder switch
            {
                MappingSortOrder.AlphabeticalAscending => items.OrderBy(item => item, comparer),
                MappingSortOrder.AlphabeticalDescending => items.OrderByDescending(item => item, comparer),
                _ => items,
            };
        }

        private sealed class ShortcutAlphabeticalComparer : IComparer<IToggleableShortcut>
        {
            private readonly StringComparer _stringComparer;

            public ShortcutAlphabeticalComparer(StringComparer stringComparer)
            {
                _stringComparer = stringComparer;
            }

            public int Compare(IToggleableShortcut? x, IToggleableShortcut? y)
            {
                if (ReferenceEquals(x, y))
                {
                    return 0;
                }

                if (x is null)
                {
                    return -1;
                }

                if (y is null)
                {
                    return 1;
                }

                List<string> firstKeys = x.Shortcut ?? new List<string>();
                List<string> secondKeys = y.Shortcut ?? new List<string>();
                int minCount = Math.Min(firstKeys.Count, secondKeys.Count);
                for (int i = 0; i < minCount; i++)
                {
                    int keyComparison = _stringComparer.Compare(firstKeys[i], secondKeys[i]);
                    if (keyComparison != 0)
                    {
                        return keyComparison;
                    }
                }

                int lengthComparison = firstKeys.Count.CompareTo(secondKeys.Count);
                if (lengthComparison != 0)
                {
                    return lengthComparison;
                }

                string firstApp = x.IsAllApps ? string.Empty : (x.AppName ?? string.Empty);
                string secondApp = y.IsAllApps ? string.Empty : (y.AppName ?? string.Empty);
                return _stringComparer.Compare(firstApp, secondApp);
            }
        }
    }
}
