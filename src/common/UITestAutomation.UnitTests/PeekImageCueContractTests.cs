// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using System.Linq;
using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.UITestAutomation.UnitTests;

[TestClass]
public sealed class PeekImageCueContractTests
{
    [TestMethod]
    [DataRow("2")]
    [DataRow("4")]
    [DataRow("8")]
    public void ImageBodyIgnoresOnlyTitleAndOutsideCanvas(string fixture)
    {
        using var expected = LoadGolden(fixture);
        using var actual = new Bitmap(expected);
        using (var graphics = Graphics.FromImage(actual))
        {
            graphics.FillRectangle(Brushes.Magenta, 0, 0, actual.Width, 49);
        }

        var body = new Rectangle(1, 49, expected.Width - 2, expected.Height - 50);
        Assert.AreEqual(100d, VisualAssert.CalculateRegionSimilarity(expected, body, actual, body), 0.000001);
    }

    [TestMethod]
    [DataRow("2")]
    [DataRow("4")]
    [DataRow("8")]
    public void MissingImageCannotPassTheWholeBody(string fixture)
    {
        using var expected = LoadGolden(fixture);
        using var actual = new Bitmap(expected);
        var body = new Rectangle(1, 49, expected.Width - 2, expected.Height - 50);
        using (var graphics = Graphics.FromImage(actual))
        {
            graphics.FillRectangle(Brushes.White, body);
        }

        Assert.IsTrue(VisualAssert.CalculateRegionSimilarity(expected, body, actual, body) < 95);
    }

    private static Bitmap LoadGolden(string fixture)
    {
        var assembly = typeof(PeekImageCueContractTests).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(name =>
            name.EndsWith($"PeekFilePreviewTests_TestSingleFilePreview_{fixture}_x64Win11.png", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource);
        using var image = new Bitmap(stream!);
        return new Bitmap(image);
    }
}
