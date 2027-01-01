// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

namespace Microsoft.PowerToys.Settings.UI.Helpers
{
    /// <summary>
    /// Walks a menu of any depth. It has no dependency on the menu's item type, so it can be tested without creating WinUI controls.
    /// </summary>
    internal static class NavigationTree
    {
        /// <summary>
        /// Returns every item in the menu, each followed by its children, along with the item's ancestors ordered from the top level down.
        /// </summary>
        public static IEnumerable<(T Item, IReadOnlyList<T> Ancestors)> Walk<T>(IEnumerable<T> topLevelItems, Func<T, IEnumerable<T>> getChildren)
        {
            return Walk(topLevelItems, getChildren, []);
        }

        /// <summary>
        /// Returns the items that match, together with all of their ancestors. Each item is returned once.
        /// </summary>
        public static ISet<T> FindWithAncestors<T>(IEnumerable<T> topLevelItems, Func<T, IEnumerable<T>> getChildren, Func<T, bool> isMatch)
        {
            var found = new HashSet<T>();
            foreach (var (item, ancestors) in Walk(topLevelItems, getChildren))
            {
                if (isMatch(item))
                {
                    found.Add(item);
                    found.UnionWith(ancestors);
                }
            }

            return found;
        }

        private static IEnumerable<(T Item, IReadOnlyList<T> Ancestors)> Walk<T>(IEnumerable<T> items, Func<T, IEnumerable<T>> getChildren, T[] ancestors)
        {
            foreach (var item in items)
            {
                yield return (item, ancestors);

                foreach (var descendant in Walk(getChildren(item), getChildren, [.. ancestors, item]))
                {
                    yield return descendant;
                }
            }
        }
    }
}
