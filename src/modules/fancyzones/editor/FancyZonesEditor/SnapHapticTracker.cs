// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace FancyZonesEditor
{
    /// <summary>
    /// Decides when a drag enters a new snap point, so haptic feedback plays once per snap
    /// instead of on every mouse move while the zone stays snapped.
    /// </summary>
    public sealed class SnapHapticTracker
    {
        private int? _snappedX;
        private int? _snappedY;

        /// <summary>
        /// Updates the tracker with the snap points the drag is currently on.
        /// </summary>
        /// <param name="snappedX">The X snap point, or null when X is not snapped.</param>
        /// <param name="snappedY">The Y snap point, or null when Y is not snapped.</param>
        /// <returns>True when at least one axis entered a snap point it was not on before.</returns>
        public bool Update(int? snappedX, int? snappedY)
        {
            bool entered = (snappedX.HasValue && snappedX != _snappedX) || (snappedY.HasValue && snappedY != _snappedY);
            _snappedX = snappedX;
            _snappedY = snappedY;
            return entered;
        }

        public void Reset()
        {
            _snappedX = null;
            _snappedY = null;
        }
    }
}
