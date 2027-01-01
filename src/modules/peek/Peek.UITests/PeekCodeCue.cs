// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using Microsoft.PowerToys.UITest;

namespace Peek.UITests;

internal static class PeekCodeCue
{
    internal readonly record struct Scores(double Text, double Gutter, double Syntax)
    {
        internal bool Matches => Text >= 95 && Gutter >= 95 && Syntax >= 0.8;
    }

    internal static Scores Score(Bitmap expected, Rectangle expectedRegion, Bitmap actual, Rectangle actualRegion)
    {
        const int GutterWidth = 47;
        var textExpected = new Rectangle(expectedRegion.X + GutterWidth, expectedRegion.Y, expectedRegion.Width - GutterWidth, expectedRegion.Height);
        var textActual = new Rectangle(actualRegion.X + GutterWidth, actualRegion.Y, actualRegion.Width - GutterWidth, actualRegion.Height);
        var gutterExpected = new Rectangle(expectedRegion.X, expectedRegion.Y, GutterWidth, expectedRegion.Height);
        var gutterActual = new Rectangle(actualRegion.X, actualRegion.Y, GutterWidth, actualRegion.Height);
        var text = VisualAssert.CalculateRegionSimilarity(expected, textExpected, actual, textActual);
        var gutter = VisualAssert.CalculateRegionSimilarity(expected, gutterExpected, actual, gutterActual);
        var colored = 0;
        var matched = 0;
        for (var y = 0; y < textExpected.Height; y++)
        {
            for (var x = 0; x < textExpected.Width; x++)
            {
                var reference = expected.GetPixel(textExpected.X + x, textExpected.Y + y);
                var max = Math.Max(reference.R, Math.Max(reference.G, reference.B));
                var min = Math.Min(reference.R, Math.Min(reference.G, reference.B));
                if (max - min < 64 || min >= 200)
                {
                    continue;
                }

                colored++;
                var pixel = actual.GetPixel(textActual.X + x, textActual.Y + y);
                if (Math.Abs(reference.R - pixel.R) <= 45 && Math.Abs(reference.G - pixel.G) <= 45 && Math.Abs(reference.B - pixel.B) <= 45)
                {
                    matched++;
                }
            }
        }

        return new Scores(text, gutter, colored == 0 ? 0 : (double)matched / colored);
    }
}
