// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

using Microsoft.PowerToys.ThumbnailHandler.Svg;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace SvgThumbnailProviderUnitTests
{
    [STATestClass]
    public class SvgThumbnailProviderTests
    {
        [TestMethod]
        public void LoadSimpleSVGShouldReturnNonNullBitmap()
        {
            using Bitmap? thumbnail = GetThumbnail("<svg viewBox=\"0 0 100 100\" xmlns=\"http://www.w3.org/2000/svg\"><circle cx=\"50\" cy=\"50\" r=\"50\" /></svg>", 256);

            Assert.IsNotNull(thumbnail);
            Assert.AreEqual(256, thumbnail.Width);
            Assert.AreEqual(256, thumbnail.Height);
        }

        [TestMethod]
        public void ScriptElementsAreIgnored()
        {
            using Bitmap? thumbnail = GetThumbnail(
                "<svg viewBox=\"0 0 100 100\" xmlns=\"http://www.w3.org/2000/svg\"><circle cx=\"50\" cy=\"50\" r=\"50\"><script>alert(\"valid-message\")</script></circle></svg>",
                256);

            Assert.IsNotNull(thumbnail);
        }

        [TestMethod]
        [DataRow("viewBox=\"0 0 380.99999 304.79999\" width=\"1px\" height=\"20pt\"")]
        [DataRow("height=\"1152\" width=\"2000vh\"")]
        [DataRow("viewBox=\"0 0 380.99999 304.79999\" width=\"2000\"")]
        public void CheckThatWidthAndHeightAreParsedCorrectly(string sizeAttributes)
        {
            string svg = $@"<svg
   xmlns:dc=""http://purl.org/dc/elements/1.1/""
   xmlns:rdf=""http://www.w3.org/1999/02/22-rdf-syntax-ns#""
   xmlns:svg=""http://www.w3.org/2000/svg""
   xmlns=""http://www.w3.org/2000/svg""
   xmlns:xlink=""http://www.w3.org/1999/xlink""
   id=""svg8""
   version=""1.1""
   {sizeAttributes}><rect width=""100%"" height=""100%"" fill=""red"" /></svg>";

            using Bitmap? thumbnail = GetThumbnail(svg, 256);

            Assert.IsNotNull(thumbnail);
            Assert.IsTrue(thumbnail.Width == 256 || thumbnail.Height == 256, "The longest side must match the requested size.");
        }

        [TestMethod]
        public void InkscapeNamespaceOrderIsSupported()
        {
            // #17527: Inkscape v1.1 declares the default namespace before the svg prefix.
            string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:svg=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><svg:rect width=\"10\" height=\"10\" fill=\"blue\" /></svg>";

            using Bitmap? thumbnail = GetThumbnail(svg, 32);

            Assert.IsNotNull(thumbnail);
            Assert.AreEqual(Color.FromArgb(255, 0, 0, 255), thumbnail.GetPixel(16, 16));
        }

        [TestMethod]
        [DataRow("<p>foo</p>")]
        [DataRow("")]
        [DataRow("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\">")]
        public void InvalidSvgShouldReturnNullBitmap(string content)
        {
            using Bitmap? thumbnail = GetThumbnail(content, 256);

            Assert.IsNull(thumbnail);
        }

        [TestMethod]
        public void HtmlDocumentShouldReturnNullBitmap()
        {
            using var provider = new SvgThumbnailProvider("HelperFiles/file2.svg");

            using Bitmap? thumbnail = provider.GetThumbnail(256);

            Assert.IsNull(thumbnail);
        }

        [TestMethod]
        [DataRow(0u)]
        [DataRow(10001u)]
        public void InvalidSizeShouldReturnNullBitmap(uint cx)
        {
            using Bitmap? thumbnail = GetThumbnail("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\" />", cx);

            Assert.IsNull(thumbnail);
        }

        [TestMethod]
        public void MissingFileShouldReturnNullBitmap()
        {
            using var provider = new SvgThumbnailProvider("HelperFiles/does-not-exist.svg");

            Assert.IsNull(provider.GetThumbnail(256));
        }

        [TestMethod]
        public void GetThumbnailValidStreamSVG()
        {
            using var provider = new SvgThumbnailProvider("HelperFiles/file1.svg");

            using Bitmap? bitmap = provider.GetThumbnail(256);

            Assert.IsNotNull(bitmap);
        }

        [TestMethod]
        public void SvgCommentsAreHandledCorrectly()
        {
            using var provider = new SvgThumbnailProvider("HelperFiles/WithComments.svg");

            using Bitmap? bitmap = provider.GetThumbnail(8);

            Assert.IsNotNull(bitmap);
        }

        [TestMethod]
        [DataRow(200, 100, 256, 128)]
        [DataRow(100, 200, 128, 256)]
        [DataRow(10, 10, 256, 256)]
        public void ThumbnailKeepsAspectRatioAndFillsRequestedSize(int width, int height, int expectedWidth, int expectedHeight)
        {
            using Bitmap? thumbnail = GetThumbnail($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\"><rect width=\"100%\" height=\"100%\" fill=\"red\" /></svg>", 256);

            Assert.IsNotNull(thumbnail);
            Assert.AreEqual(expectedWidth, thumbnail.Width);
            Assert.AreEqual(expectedHeight, thumbnail.Height);
            Assert.AreEqual(Color.FromArgb(255, 255, 0, 0), thumbnail.GetPixel(thumbnail.Width / 2, thumbnail.Height / 2));
        }

        [TestMethod]
        public void GetThumbnailShouldPreserveTransparentBackground()
        {
            using Bitmap? thumbnail = GetThumbnail("<svg viewBox=\"0 0 100 100\" xmlns=\"http://www.w3.org/2000/svg\"><circle cx=\"50\" cy=\"50\" r=\"25\" fill=\"red\" /></svg>", 256);

            Assert.IsNotNull(thumbnail);
            Assert.AreEqual(PixelFormat.Format32bppArgb, thumbnail.PixelFormat);
            Assert.AreEqual(0, thumbnail.GetPixel(0, 0).A, "The thumbnail background must stay transparent.");
            Assert.AreEqual(Color.FromArgb(255, 255, 0, 0), thumbnail.GetPixel(128, 128));
        }

        [TestMethod]
        public void SemiTransparentPixelsUseStraightAlpha()
        {
            using Bitmap? thumbnail = GetThumbnail("<svg viewBox=\"0 0 10 10\" xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"10\" height=\"10\" fill=\"red\" fill-opacity=\"0.5\" /></svg>", 16);

            Assert.IsNotNull(thumbnail);
            Color pixel = thumbnail.GetPixel(8, 8);
            Assert.AreEqual(255, pixel.R, "Color channels must not be premultiplied.");
            Assert.IsTrue(Math.Abs(pixel.A - 128) <= 1, $"Unexpected alpha {pixel.A}.");
        }

        [TestMethod]
        public void ExternalImagesAreNotLoaded()
        {
            string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            Directory.CreateDirectory(directory);
            try
            {
                string imagePath = Path.Combine(directory, "red.png");
                using (var red = new Bitmap(4, 4, PixelFormat.Format32bppArgb))
                {
                    using (var graphics = Graphics.FromImage(red))
                    {
                        graphics.Clear(Color.Red);
                    }

                    red.Save(imagePath, ImageFormat.Png);
                }

                string svgPath = Path.Combine(directory, "external.svg");
                File.WriteAllText(svgPath, $"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" viewBox=\"0 0 10 10\"><image width=\"10\" height=\"10\" xlink:href=\"red.png\" /><image width=\"10\" height=\"10\" xlink:href=\"{new Uri(imagePath).AbsoluteUri}\" /></svg>");

                using var provider = new SvgThumbnailProvider(svgPath);
                using Bitmap? thumbnail = provider.GetThumbnail(16);

                Assert.IsNotNull(thumbnail);
                Assert.AreEqual(0, thumbnail.GetPixel(8, 8).A, "Images outside the SVG must not be loaded.");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static Bitmap? GetThumbnail(string svg, uint cx)
        {
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".svg");
            File.WriteAllText(path, svg);
            try
            {
                using var provider = new SvgThumbnailProvider(path);
                return provider.GetThumbnail(cx);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
