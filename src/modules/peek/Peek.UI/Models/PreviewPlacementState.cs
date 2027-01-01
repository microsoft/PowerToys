// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Peek.UI.Models
{
    /// <summary>
    /// Tracks the first placement of a visible preview session independently of HWND operations.
    /// Pin ownership remains in the resident title bar, not in this per-session state.
    /// </summary>
    internal sealed class PreviewPlacementState
    {
        private bool isPositioned;

        /// <summary>
        /// Applies unpinned placement, passing whether the current center may be retained.
        /// Pinned previews still complete first placement without moving or resizing.
        /// </summary>
        public void ApplyPreviewSize(bool pinned, Action<bool> positionWindow)
        {
            if (!pinned)
            {
                positionWindow(isPositioned);
            }

            isPositioned = true;
        }

        public void Reset() => isPositioned = false;
    }
}
