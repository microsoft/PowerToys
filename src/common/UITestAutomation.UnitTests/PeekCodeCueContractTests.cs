// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.UITests;

namespace Microsoft.PowerToys.UITestAutomation.UnitTests;

[TestClass]
public sealed class PeekCodeCueContractTests
{
    private static readonly Rectangle Cue = new(1, 49, 420, 128);

    [TestMethod]
    [DataRow(1125, 962)]
    [DataRow(640, 480)]
    [DataRow(1920, 1080)]
    public void ExistingGoldenCueSurvivesOnlyFrameAndCanvasChanges(int width, int height)
    {
        using var expected = LoadGolden();
        using var actual = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(actual))
        {
            graphics.Clear(Color.Gray);
            graphics.DrawImage(expected, new Rectangle(11, 80, Cue.Width, Cue.Height), Cue, GraphicsUnit.Pixel);
        }

        Assert.IsTrue(PeekCodeCue.Score(expected, Cue, actual, new Rectangle(11, 80, Cue.Width, Cue.Height)).Matches);
    }

    [TestMethod]
    public void BlankContentCannotPassTheCue()
    {
        using var expected = LoadGolden();
        using var actual = new Bitmap(expected.Width, expected.Height);
        using (var graphics = Graphics.FromImage(actual))
        {
            graphics.Clear(Color.White);
        }

        Assert.IsFalse(PeekCodeCue.Score(expected, Cue, actual, Cue).Matches);
    }

    [TestMethod]
    public void MissingLineNumbersCannotHideInTheLargerCodeRegion()
    {
        using var expected = LoadGolden();
        using var actual = new Bitmap(expected);
        using (var graphics = Graphics.FromImage(actual))
        {
            graphics.FillRectangle(Brushes.White, Cue.X, Cue.Y, 47, Cue.Height);
        }

        Assert.IsFalse(PeekCodeCue.Score(expected, Cue, actual, Cue).Matches);
    }

    [TestMethod]
    public void PlainBlackTextCannotReplaceSyntaxColors()
    {
        using var expected = LoadGolden();
        using var actual = new Bitmap(expected);
        for (var y = Cue.Top; y < Cue.Bottom; y++)
        {
            for (var x = Cue.Left + 47; x < Cue.Right; x++)
            {
                var pixel = actual.GetPixel(x, y);
                if (Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B)) >= 64)
                {
                    actual.SetPixel(x, y, Color.Black);
                }
            }
        }

        Assert.IsFalse(PeekCodeCue.Score(expected, Cue, actual, Cue).Matches);
    }

    private static Bitmap LoadGolden()
    {
        var assembly = typeof(PeekCodeCueContractTests).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(name =>
            name.EndsWith("PeekFilePreviewTests_TestSingleFilePreview_5_x64Win11.png", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource);
        using var image = new Bitmap(stream!);
        return new Bitmap(image);
    }
}
