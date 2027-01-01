// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Drawing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.UITests;

namespace Microsoft.PowerToys.UITestAutomation.UnitTests;

[TestClass]
public sealed class PeekCliIconCueContractTests
{
    [TestMethod]
    [DataRow(0)]
    [DataRow(255)]
    public void UniformPeerIsNotAnIcon(int channel)
    {
        using var bitmap = new Bitmap(80, 80);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.FromArgb(channel, channel, channel));
        Assert.IsFalse(PeekCliIconCue.HasVisibleInk(bitmap, new Rectangle(2, 2, 76, 76)));
    }

    [TestMethod]
    public void LowContrastBackgroundIsNotAnIcon()
    {
        using var bitmap = new Bitmap(80, 80);
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var channel = 200 + (x % 16);
                bitmap.SetPixel(x, y, Color.FromArgb(channel, channel, channel));
            }
        }

        Assert.IsFalse(PeekCliIconCue.HasVisibleInk(bitmap, new Rectangle(2, 2, 76, 76)));
    }

    [TestMethod]
    public void VisibleInkIsAccepted()
    {
        using var bitmap = new Bitmap(80, 80);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.White);
        graphics.FillRectangle(Brushes.Black, new Rectangle(20, 20, 40, 40));
        Assert.IsTrue(PeekCliIconCue.HasVisibleInk(bitmap, new Rectangle(2, 2, 76, 76)));
    }

    [TestMethod]
    public void InvalidRegionsAreRejected()
    {
        using var bitmap = new Bitmap(80, 80);
        Assert.IsFalse(PeekCliIconCue.HasVisibleInk(bitmap, new Rectangle(-1, 0, 40, 40)));
        Assert.IsFalse(PeekCliIconCue.HasVisibleInk(bitmap, new Rectangle(0, 0, 0, 40)));
    }
}
