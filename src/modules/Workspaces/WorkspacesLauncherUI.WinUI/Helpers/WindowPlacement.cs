// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Windows.Graphics;

namespace WorkspacesLauncherUI.Helpers
{
    internal static class WindowPlacement
    {
        // All rectangles and sizes use physical screen coordinates.
        internal static RectInt32 GetCenteredBounds(RectInt32 workArea, SizeInt32 desiredSize, RectInt32? ownerBounds = null)
        {
            var width = Math.Min(desiredSize.Width, workArea.Width);
            var height = Math.Min(desiredSize.Height, workArea.Height);
            var centerBounds = ownerBounds ?? workArea;
            var x = centerBounds.X + ((centerBounds.Width - width) / 2);
            var y = centerBounds.Y + ((centerBounds.Height - height) / 2);
            x = Math.Clamp(x, workArea.X, workArea.X + workArea.Width - width);
            y = Math.Clamp(y, workArea.Y, workArea.Y + workArea.Height - height);
            return new RectInt32(x, y, width, height);
        }

        internal static SizeInt32 GetAdaptiveWindowSize(
            double desiredWidthDip,
            double desiredClientHeightDip,
            double maxHeightDip,
            int nonClientHeightPx,
            double scale)
        {
            var effectiveScale = scale > 0 ? scale : 1.0;
            var clampedNonClientHeight = Math.Max(0, nonClientHeightPx);
            var widthPx = Math.Max(1, (int)Math.Ceiling(desiredWidthDip * effectiveScale));
            var desiredHeightPx = Math.Max(1, (int)Math.Ceiling(desiredClientHeightDip * effectiveScale) + clampedNonClientHeight);
            var maxHeightPx = Math.Max(1, (int)Math.Ceiling(maxHeightDip * effectiveScale));
            return new SizeInt32(widthPx, Math.Min(desiredHeightPx, maxHeightPx));
        }

        internal static RectInt32 GetAnchoredResizedBounds(RectInt32 workArea, PointInt32 currentPosition, SizeInt32 desiredSize)
        {
            var width = Math.Max(1, Math.Min(desiredSize.Width, workArea.Width));
            var height = Math.Max(1, Math.Min(desiredSize.Height, workArea.Height));
            var maxX = Math.Max(workArea.X, workArea.X + workArea.Width - width);
            var maxY = Math.Max(workArea.Y, workArea.Y + workArea.Height - height);
            var x = Math.Clamp(currentPosition.X, workArea.X, maxX);
            var y = Math.Clamp(currentPosition.Y, workArea.Y, maxY);
            return new RectInt32(x, y, width, height);
        }
    }
}
