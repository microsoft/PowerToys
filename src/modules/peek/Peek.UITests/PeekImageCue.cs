// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Drawing;
using Microsoft.PowerToys.UITest;

namespace Peek.UITests;

internal static class PeekImageCue
{
    internal static bool WaitForMatch(Bitmap expected, Func<Bitmap> capture, Action<Size, double?> reportSample, int timeoutMS, int pollIntervalMS = 250)
    {
        // Keep the entire original preview body, excluding only the title/frame. Never scale the capture.
        var region = new Rectangle(1, 49, expected.Width - 2, expected.Height - 50);
        return WaitHelper.WaitForStable(
            () =>
            {
                using var actual = capture();
                double? score = new Rectangle(Point.Empty, actual.Size).Contains(region)
                    ? VisualAssert.CalculateRegionSimilarity(expected, region, actual, region)
                    : null;
                reportSample(actual.Size, score);
                return score;
            },
            score => score >= 95,
            timeoutMS,
            pollIntervalMS: pollIntervalMS).Succeeded;
    }
}
