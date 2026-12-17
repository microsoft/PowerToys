// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Graphics;
using WorkspacesEditor.Views;

namespace WorkspacesEditor.UnitTests
{
    [TestClass]
    public sealed class OverlayBorderTests
    {
        [DataTestMethod]
        [DataRow(96u, 4)]
        [DataRow(120u, 5)]
        [DataRow(144u, 6)]
        [DataRow(168u, 7)]
        [DataRow(192u, 8)]
        [DataRow(0u, 4)]
        public void GetScaledBorderThickness_ScalesWithMonitorDpi(uint dpi, int expectedPixels)
        {
            Assert.AreEqual(expectedPixels, OverlayBorder.GetScaledBorderThickness(dpi));
        }

        [TestMethod]
        public void GetStripBounds_MixedDpiMonitors_FitsWithinMonitorBoundsWithScaledThickness()
        {
            var primary = new RectInt32(0, 0, 1920, 1080);
            var primaryStrips = OverlayBorder.GetStripBounds(primary, 96);
            Assert.AreEqual(4, primaryStrips.Length);
            Assert.AreEqual(new RectInt32(0, 0, 1920, 4), primaryStrips[0]);
            Assert.AreEqual(new RectInt32(0, 1076, 1920, 4), primaryStrips[1]);
            Assert.AreEqual(new RectInt32(0, 0, 4, 1080), primaryStrips[2]);
            Assert.AreEqual(new RectInt32(1916, 0, 4, 1080), primaryStrips[3]);

            var secondary = new RectInt32(-2560, 0, 2560, 1440);
            var secondaryStrips = OverlayBorder.GetStripBounds(secondary, 192);
            Assert.AreEqual(4, secondaryStrips.Length);
            Assert.AreEqual(new RectInt32(-2560, 0, 2560, 8), secondaryStrips[0]);
            Assert.AreEqual(new RectInt32(-2560, 1432, 2560, 8), secondaryStrips[1]);
            Assert.AreEqual(new RectInt32(-2560, 0, 8, 1440), secondaryStrips[2]);
            Assert.AreEqual(new RectInt32(-8, 0, 8, 1440), secondaryStrips[3]);
        }

        [TestMethod]
        public void GetStripBounds_EmptyMonitorRect_ReturnsEmpty()
        {
            Assert.AreEqual(0, OverlayBorder.GetStripBounds(new RectInt32(0, 0, 0, 1080), 96).Length);
            Assert.AreEqual(0, OverlayBorder.GetStripBounds(new RectInt32(0, 0, 1920, 0), 96).Length);
        }
    }
}
