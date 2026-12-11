// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Drawing;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Settings.UI.Library.Enumerations;
using SvgPreviewHandler;

namespace SvgPreviewHandlerUnitTests
{
    [TestClass]
    public class SvgPreviewBackgroundTests
    {
        [DataTestMethod]
        [DataRow(96, 4)]
        [DataRow(108, 5)]
        [DataRow(120, 5)]
        [DataRow(144, 6)]
        [DataRow(168, 7)]
        [DataRow(192, 8)]
        [DataRow(72, 4)]
        public void CheckeredTileShouldBeTwoSquaresWideAndScaleWithDpi(int dpi, int expectedSquare)
        {
            using Bitmap tile = SvgPreviewBackground.CreateCheckeredTile(SvgPreviewCheckeredShade.Medium, dpi);

            Assert.AreEqual(new Size(expectedSquare * 2, expectedSquare * 2), tile.Size);
        }

        [DataTestMethod]
        [DataRow(SvgPreviewCheckeredShade.Light, 96)]
        [DataRow(SvgPreviewCheckeredShade.Medium, 108)]
        [DataRow(SvgPreviewCheckeredShade.Dark, 144)]
        public void CheckeredTileShouldHaveEqualSquaresOfTheShadeColors(SvgPreviewCheckeredShade shade, int dpi)
        {
            (Color light, Color dark) = SvgPreviewBackground.GetCheckeredColors(shade);
            using Bitmap tile = SvgPreviewBackground.CreateCheckeredTile(shade, dpi);
            int square = tile.Width / 2;

            for (int y = 0; y < tile.Height; y++)
            {
                for (int x = 0; x < tile.Width; x++)
                {
                    Color expected = (x < square) == (y < square) ? light : dark;
                    Assert.AreEqual(expected.ToArgb(), tile.GetPixel(x, y).ToArgb(), $"Pixel ({x}, {y})");
                }
            }
        }

        [DataTestMethod]
        [DataRow(SvgPreviewCheckeredShade.Light, 221, 188)]
        [DataRow(SvgPreviewCheckeredShade.Medium, 221, 132)]
        [DataRow(SvgPreviewCheckeredShade.Dark, 132, 76)]
        public void CheckeredColorsShouldMatchTheOriginalShades(SvgPreviewCheckeredShade shade, int light, int dark)
        {
            (Color lightColor, Color darkColor) = SvgPreviewBackground.GetCheckeredColors(shade);

            Assert.AreEqual(Color.FromArgb(light, light, light).ToArgb(), lightColor.ToArgb());
            Assert.AreEqual(Color.FromArgb(dark, dark, dark).ToArgb(), darkColor.ToArgb());
        }
    }
}
