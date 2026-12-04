// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.FilePreviewer.Controls;
using Windows.Foundation;

namespace Peek.FilePreviewer.UnitTests
{
    [TestClass]
    public class BrowserContextMenuHelperTests
    {
        [TestMethod]
        [DataRow("&Copy", "Copy")]
        [DataRow("Copy", "Copy")]
        [DataRow("コピー(&C)", "コピー(C)")]
        [DataRow("Cut && Paste", "Cut & Paste")]
        [DataRow("&Cut && &Paste", "Cut & Paste")]
        [DataRow("", "")]
        [DataRow(null, "")]
        [DataRow("Copy&", "Copy")]
        [DataRow("&&&", "&")]
        [DataRow("&&&&", "&&")]
        [DataRow("&&&Copy", "&Copy")]
        public void FormatMenuItemLabel_ShouldStripMnemonicsAndUnescapeAmpersands(string input, string expected)
        {
            Assert.AreEqual(expected, BrowserContextMenuHelper.FormatMenuItemLabel(input));
        }

        [TestMethod]
        [DataRow(100.0, 200.0, 1.0, 100.0, 200.0)]
        [DataRow(150.0, 300.0, 1.5, 100.0, 200.0)]
        [DataRow(200.0, 400.0, 2.0, 100.0, 200.0)]
        public void GetMenuPosition_ValidScale_ShouldConvertPhysicalPixelsToDips(
            double x,
            double y,
            double scale,
            double expectedX,
            double expectedY)
        {
            var result = BrowserContextMenuHelper.GetMenuPosition(new Point(x, y), scale);

            Assert.AreEqual(expectedX, result.X, 1e-6);
            Assert.AreEqual(expectedY, result.Y, 1e-6);
        }

        [TestMethod]
        [DataRow(0.0)]
        [DataRow(-1.0)]
        [DataRow(double.NaN)]
        [DataRow(double.PositiveInfinity)]
        [DataRow(double.NegativeInfinity)]
        public void GetMenuPosition_InvalidScale_ShouldFallbackToUnscaledPosition(double scale)
        {
            var location = new Point(120.0, 240.0);

            var result = BrowserContextMenuHelper.GetMenuPosition(location, scale);

            Assert.AreEqual(location.X, result.X, 1e-6);
            Assert.AreEqual(location.Y, result.Y, 1e-6);
        }
    }
}
