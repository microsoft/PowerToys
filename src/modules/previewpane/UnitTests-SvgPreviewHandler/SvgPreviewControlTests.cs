// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Forms;

using Microsoft.PowerToys.PreviewHandler.Svg;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace SvgPreviewHandlerUnitTests
{
    [STATestClass]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "new Exception() is fine in test projects.")]
    public class SvgPreviewControlTests
    {
        private static string WriteSvg(string svg)
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".svg");
            File.WriteAllText(path, svg);
            return path;
        }

        private static SvgPreviewControl PreviewSvg(string svg, Size clientSize)
        {
            string path = WriteSvg(svg);
            try
            {
                var svgPreviewControl = new SvgPreviewControl { ClientSize = clientSize };
                svgPreviewControl.DoPreview(path);
                return svgPreviewControl;
            }
            finally
            {
                File.Delete(path);
            }
        }

        [TestMethod]
        public void SvgPreviewControlShouldAddPictureBoxWhenDoPreviewCalled()
        {
            // Arrange
            using (var svgPreviewControl = new SvgPreviewControl())
            {
                // Act
                svgPreviewControl.DoPreview("HelperFiles/file1.svg");

                // Assert
                Assert.AreEqual(1, svgPreviewControl.Controls.Count);
                var pictureBox = svgPreviewControl.Controls[0] as PictureBox;
                Assert.IsNotNull(pictureBox);
                Assert.AreEqual(DockStyle.Fill, pictureBox.Dock);
                Assert.AreEqual(PictureBoxSizeMode.CenterImage, pictureBox.SizeMode);
                Assert.IsNotNull(pictureBox.Image);
            }
        }

        [TestMethod]
        public void SvgPreviewControlShouldAddValidInfoBarIfSvgPreviewThrows()
        {
            // Arrange
            using (var svgPreviewControl = new SvgPreviewControl())
            {
                var mockStream = new Mock<IStream>();
                mockStream
                    .Setup(x => x.Read(It.IsAny<byte[]>(), It.IsAny<int>(), It.IsAny<IntPtr>()))
                    .Throws(new Exception());

                // Act
                svgPreviewControl.DoPreview(mockStream.Object);

                var textBox = svgPreviewControl.Controls[0] as RichTextBox;
                Assert.IsNotNull(textBox);

                // Assert
                Assert.IsFalse(string.IsNullOrWhiteSpace(textBox.Text));
                Assert.AreEqual(1, svgPreviewControl.Controls.Count);
                Assert.AreEqual(DockStyle.Top, textBox.Dock);
                Assert.AreEqual(Color.LightYellow, textBox.BackColor);
                Assert.IsTrue(textBox.Multiline);
                Assert.IsTrue(textBox.ReadOnly);
                Assert.AreEqual(RichTextBoxScrollBars.None, textBox.ScrollBars);
                Assert.AreEqual(BorderStyle.None, textBox.BorderStyle);
            }
        }

        [TestMethod]
        public void SvgPreviewControlInfoBarWidthShouldAdjustWithParentControlWidthChangesIfSvgPreviewThrows()
        {
            // Arrange
            using (var svgPreviewControl = new SvgPreviewControl())
            {
                var mockStream = new Mock<IStream>();
                mockStream
                    .Setup(x => x.Read(It.IsAny<byte[]>(), It.IsAny<int>(), It.IsAny<IntPtr>()))
                    .Throws(new Exception());
                svgPreviewControl.DoPreview(mockStream.Object);

                var textBox = svgPreviewControl.Controls[0] as RichTextBox;
                Assert.IsNotNull(textBox);
                var incrementParentControlWidth = 5;
                var initialParentWidth = svgPreviewControl.Width;
                var initialTextBoxWidth = textBox.Width;
                var finalParentWidth = initialParentWidth + incrementParentControlWidth;

                // Act
                svgPreviewControl.Width += incrementParentControlWidth;

                // Assert
                Assert.AreEqual(initialTextBoxWidth, initialParentWidth);
                Assert.AreEqual(textBox.Width, finalParentWidth);
            }
        }

        [TestMethod]
        public void SvgPreviewControlShouldAddTextBoxIfBlockedElementsArePresent()
        {
            // Arrange
            using (var svgPreviewControl = new SvgPreviewControl())
            {
                // Act
                svgPreviewControl.DoPreview("HelperFiles/file2.svg");

                // Assert
                Assert.AreEqual(2, svgPreviewControl.Controls.Count);
                var pictureBox = svgPreviewControl.Controls[0] as PictureBox;
                var textBox = svgPreviewControl.Controls[1] as RichTextBox;
                Assert.IsNotNull(pictureBox);
                Assert.IsNotNull(textBox);
                Assert.IsNotNull(pictureBox.Image);

                // The preview fills the space below the info bar instead of being covered by it.
                Assert.IsTrue(pictureBox.Top >= textBox.Bottom);
            }
        }

        [TestMethod]
        public void SvgPreviewControlShouldNotAddTextBoxIfNoBlockedElementsArePresent()
        {
            // Arrange
            using (var svgPreviewControl = new SvgPreviewControl())
            {
                svgPreviewControl.DoPreview("HelperFiles/file1.svg");

                // Assert
                Assert.IsInstanceOfType(svgPreviewControl.Controls[0], typeof(PictureBox));
                Assert.AreEqual(1, svgPreviewControl.Controls.Count);
            }
        }

        [TestMethod]
        public void SvgPreviewControlInfoBarWidthShouldAdjustWithParentControlWidthChangesIfBlockedElementsArePresent()
        {
            // Arrange
            using (var svgPreviewControl = new SvgPreviewControl())
            {
                svgPreviewControl.DoPreview("HelperFiles/file2.svg");

                var textBox = svgPreviewControl.Controls[1] as RichTextBox;
                Assert.IsNotNull(textBox);
                var incrementParentControlWidth = 5;
                var initialParentWidth = svgPreviewControl.Width;
                var initialTextBoxWidth = textBox.Width;
                var finalParentWidth = initialParentWidth + incrementParentControlWidth;

                // Act
                svgPreviewControl.Width += incrementParentControlWidth;

                // Assert
                Assert.AreEqual(initialTextBoxWidth, initialParentWidth);
                Assert.AreEqual(textBox.Width, finalParentWidth);
            }
        }

        [TestMethod]
        public void SvgPreviewControlShouldScaleLargeSvgDownToFit()
        {
            const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"2000\" height=\"1000\"><rect width=\"2000\" height=\"1000\" fill=\"red\"/></svg>";

            using var svgPreviewControl = PreviewSvg(svg, new Size(400, 300));

            var pictureBox = (PictureBox)svgPreviewControl.Controls[0];
            Assert.IsNotNull(pictureBox.Image);
            Assert.AreEqual(pictureBox.ClientSize.Width, pictureBox.Image.Width);
            Assert.AreEqual(pictureBox.ClientSize.Width / 2, pictureBox.Image.Height, 1);
        }

        [TestMethod]
        public void SvgPreviewControlShouldNotScaleSmallSvgUp()
        {
            const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"20\"><rect width=\"40\" height=\"20\" fill=\"red\"/></svg>";

            using var svgPreviewControl = PreviewSvg(svg, new Size(400, 300));

            var pictureBox = (PictureBox)svgPreviewControl.Controls[0];
            float scale = svgPreviewControl.DeviceDpi / 96f;
            Assert.IsNotNull(pictureBox.Image);
            Assert.IsTrue(pictureBox.Image.Width <= (int)Math.Ceiling(40 * scale), $"Width {pictureBox.Image.Width} is larger than the SVG at {scale:P0}.");
            Assert.IsTrue(pictureBox.Image.Height <= (int)Math.Ceiling(20 * scale), $"Height {pictureBox.Image.Height} is larger than the SVG at {scale:P0}.");
            Assert.IsTrue(pictureBox.Image.Width >= (int)(40 * scale) - 1, $"Width {pictureBox.Image.Width} is smaller than the SVG at {scale:P0}.");
        }

        [TestMethod]
        public void SvgPreviewControlShouldRenderAgainWhenResized()
        {
            const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"2000\" height=\"1000\"><rect width=\"2000\" height=\"1000\" fill=\"red\"/></svg>";

            using var svgPreviewControl = PreviewSvg(svg, new Size(400, 300));
            var pictureBox = (PictureBox)svgPreviewControl.Controls[0];

            // Act
            svgPreviewControl.ClientSize = new Size(200, 300);

            // Assert
            Assert.IsNotNull(pictureBox.Image);
            Assert.AreEqual(200, pictureBox.Image.Width);
            Assert.AreEqual(100, pictureBox.Image.Height, 1);
        }

        [TestMethod]
        public void SvgPreviewControlShouldRenderSvgColors()
        {
            const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"2000\" height=\"1000\"><rect width=\"2000\" height=\"1000\" fill=\"#008000\"/></svg>";

            using var svgPreviewControl = PreviewSvg(svg, new Size(400, 300));

            var image = (Bitmap)((PictureBox)svgPreviewControl.Controls[0]).Image!;
            Assert.AreEqual(Color.FromArgb(255, 0, 128, 0), image.GetPixel(image.Width / 2, image.Height / 2));
        }

        [TestMethod]
        public void SvgPreviewControlShouldSupportInkscapeNamespaceOrder()
        {
            const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:svg=\"http://www.w3.org/2000/svg\" width=\"2000\" height=\"1000\"><svg:rect width=\"2000\" height=\"1000\" fill=\"blue\"/></svg>";

            using var svgPreviewControl = PreviewSvg(svg, new Size(400, 300));

            var image = (Bitmap)((PictureBox)svgPreviewControl.Controls[0]).Image!;
            Assert.AreEqual(Color.FromArgb(255, 0, 0, 255), image.GetPixel(image.Width / 2, image.Height / 2));
        }

        [TestMethod]
        public void SvgPreviewControlShouldAddInfoBarIfSvgIsInvalid()
        {
            using var svgPreviewControl = PreviewSvg("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect", new Size(400, 300));

            Assert.AreEqual(1, svgPreviewControl.Controls.Count);
            var textBox = svgPreviewControl.Controls[0] as RichTextBox;
            Assert.IsNotNull(textBox);
            Assert.IsFalse(string.IsNullOrWhiteSpace(textBox.Text));
        }

        [TestMethod]
        public void SvgPreviewControlShouldReleaseThePreviewWhenUnloaded()
        {
            const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20\" height=\"10\"><rect width=\"20\" height=\"10\" fill=\"red\"/></svg>";

            using var svgPreviewControl = PreviewSvg(svg, new Size(400, 300));

            // Act
            svgPreviewControl.Unload();

            // Assert
            Assert.AreEqual(0, svgPreviewControl.Controls.Count);
        }
    }
}
