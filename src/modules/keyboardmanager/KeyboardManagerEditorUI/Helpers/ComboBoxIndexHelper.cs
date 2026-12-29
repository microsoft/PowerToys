// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace KeyboardManagerEditorUI.Helpers
{
    /// <summary>
    /// Validates and normalizes ComboBox selection indices against an item count
    /// so out-of-range values fall back safely instead of throwing.
    /// </summary>
    internal static class ComboBoxIndexHelper
    {
        /// <summary>
        /// Returns <paramref name="index"/> when it falls within <c>[0, itemCount)</c>; otherwise returns <c>0</c>.
        /// </summary>
        /// <param name="index">The candidate zero-based selection index.</param>
        /// <param name="itemCount">The number of items available in the ComboBox.</param>
        /// <returns>
        /// <paramref name="index"/> when <paramref name="itemCount"/> is positive and <paramref name="index"/> is in range;
        /// otherwise <c>0</c>.
        /// </returns>
        internal static int NormalizeIndex(int index, int itemCount)
        {
            return itemCount > 0 && index >= 0 && index < itemCount
                ? index
                : 0;
        }

        /// <summary>
        /// Attempts to normalize <paramref name="index"/> for a ComboBox containing <paramref name="itemCount"/> items.
        /// </summary>
        /// <param name="index">The candidate zero-based selection index.</param>
        /// <param name="itemCount">The number of items available in the ComboBox.</param>
        /// <param name="normalizedIndex">
        /// When this method returns <see langword="true"/>, receives the normalized zero-based index;
        /// when this method returns <see langword="false"/>, receives <c>-1</c>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when <paramref name="itemCount"/> is positive and a valid selection index can be applied;
        /// otherwise <see langword="false"/>.
        /// </returns>
        internal static bool TryNormalizeIndex(int index, int itemCount, out int normalizedIndex)
        {
            if (itemCount <= 0)
            {
                normalizedIndex = -1;
                return false;
            }

            normalizedIndex = NormalizeIndex(index, itemCount);
            return true;
        }
    }
}
