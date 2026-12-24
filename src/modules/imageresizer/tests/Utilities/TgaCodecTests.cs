// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Threading.Tasks;
using ImageResizer.Models;
using ImageResizer.Properties;
using ImageResizer.Test;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ImageResizer.Utilities
{
    [TestClass]
    public class TgaCodecTests
    {
        [TestMethod]
        public void DecodeAndEncode24BitBottomLeftPreservesOrientation()
        {
            // 2x2 bottom-left 24-bit uncompressed TGA:
            // bottom row: Blue (255,0,0), Green (0,255,0)
            // top row:    Red  (0,0,255), White (255,255,255)
            byte[] tga = BuildUncompressedTga(
                width: 2,
                height: 2,
                bitsPerPixel: 24,
                topOrigin: false,
                pixels:
                [
                    255, 0, 0, 0, 255, 0,
                    0, 0, 255, 255, 255, 255,
                ]);

            using var input = new MemoryStream(tga);
            var decoded = TgaCodec.Decode(input);

            Assert.AreEqual(2, decoded.Width);
            Assert.AreEqual(2, decoded.Height);
            Assert.IsFalse(decoded.HasAlpha);

            // Top-left pixel should be Red (BGRA: 0, 0, 255, 255)
            AssertPixel(decoded.BgraPixels, 0, 0, 0, 255, 255);

            // Bottom-left pixel (index 2) should be Blue (BGRA: 255, 0, 0, 255)
            AssertPixel(decoded.BgraPixels, 2, 255, 0, 0, 255);

            using var output = new MemoryStream();
            TgaCodec.Encode(output, decoded.Width, decoded.Height, decoded.BgraPixels, includeAlpha: false);
            output.Position = 0;

            var roundTripped = TgaCodec.Decode(output);
            Assert.AreEqual(2, roundTripped.Width);
            Assert.AreEqual(2, roundTripped.Height);
            AssertPixel(roundTripped.BgraPixels, 0, 0, 0, 255, 255);
            AssertPixel(roundTripped.BgraPixels, 2, 255, 0, 0, 255);
        }

        [TestMethod]
        public void DecodeAndEncode32BitTopLeftPreservesAlpha()
        {
            byte[] tga = BuildUncompressedTga(
                width: 2,
                height: 1,
                bitsPerPixel: 32,
                topOrigin: true,
                pixels:
                [
                    10, 20, 30, 128,
                    40, 50, 60, 0,
                ]);

            using var input = new MemoryStream(tga);
            var decoded = TgaCodec.Decode(input);

            Assert.IsTrue(decoded.HasAlpha);
            AssertPixel(decoded.BgraPixels, 0, 10, 20, 30, 128);
            AssertPixel(decoded.BgraPixels, 1, 40, 50, 60, 0);

            using var output = new MemoryStream();
            TgaCodec.Encode(output, decoded.Width, decoded.Height, decoded.BgraPixels, includeAlpha: true);
            output.Position = 0;

            var roundTripped = TgaCodec.Decode(output);
            Assert.IsTrue(roundTripped.HasAlpha);
            AssertPixel(roundTripped.BgraPixels, 0, 10, 20, 30, 128);
            AssertPixel(roundTripped.BgraPixels, 1, 40, 50, 60, 0);
        }

        [TestMethod]
        public void DecodeRle32BitImageDecodesExpectedPixels()
        {
            // 4x1 RLE 32-bit top-left TGA: run of 3 identical pixels + 1 raw pixel
            var header = new byte[18];
            header[2] = 10; // RLE true-color
            header[12] = 4; // width = 4
            header[14] = 1; // height = 1
            header[16] = 32;
            header[17] = 0x28; // top-left, 8-bit alpha

            byte[] rleData =
            [
                0x82, 100, 150, 200, 220, // RLE packet: 3 pixels
                0x00, 10, 20, 30, 40, // Raw packet: 1 pixel
            ];

            using var stream = new MemoryStream();
            stream.Write(header);
            stream.Write(rleData);
            stream.Position = 0;

            var decoded = TgaCodec.Decode(stream);
            Assert.AreEqual(4, decoded.Width);
            Assert.AreEqual(1, decoded.Height);
            Assert.IsTrue(decoded.HasAlpha);
            AssertPixel(decoded.BgraPixels, 0, 100, 150, 200, 220);
            AssertPixel(decoded.BgraPixels, 2, 100, 150, 200, 220);
            AssertPixel(decoded.BgraPixels, 3, 10, 20, 30, 40);
        }

        [TestMethod]
        public void DecodeTruncatedStreamThrowsInvalidDataException()
        {
            using var stream = new MemoryStream([0, 0, 2, 0, 0]);
            Assert.ThrowsExactly<InvalidDataException>(() => TgaCodec.Decode(stream));
        }

        [TestMethod]
        public async Task ResizeOperationResizes32BitTgaAndPreservesTgaFormat()
        {
            using var inputDir = new TestDirectory();
            using var outputDir = new TestDirectory();

            var inputPath = Path.Combine(inputDir, "sample.tga");
            var pixels = new byte[16 * 16 * 4];
            for (int i = 0; i < 16 * 16; i++)
            {
                pixels[i * 4] = 20;
                pixels[(i * 4) + 1] = 120;
                pixels[(i * 4) + 2] = 220;
                pixels[(i * 4) + 3] = 180;
            }

            using (var fs = File.Create(inputPath))
            {
                TgaCodec.Encode(fs, 16, 16, pixels, includeAlpha: true);
            }

            var settings = new Settings
            {
                SelectedSizeIndex = 0,
            };
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize
            {
                Name = "Half",
                Width = 8,
                Height = 8,
                Fit = ResizeFit.Stretch,
            });

            await new ResizeOperation(inputPath, outputDir, settings).ExecuteAsync();

            var outputPath = outputDir.File();
            Assert.AreEqual(".tga", Path.GetExtension(outputPath));

            using var outStream = File.OpenRead(outputPath);
            var resized = TgaCodec.Decode(outStream);
            Assert.AreEqual(8, resized.Width);
            Assert.AreEqual(8, resized.Height);
            Assert.IsTrue(resized.HasAlpha);
            AssertPixelNear(resized.BgraPixels, 0, 20, 120, 220, 180, tolerance: 1);
        }

        [TestMethod]
        public void DecodeTruncatedUncompressedLargeDimensionsThrowsBeforeAllocating()
        {
            byte[] tga = BuildUncompressedTga(
                width: 4096,
                height: 4096,
                bitsPerPixel: 32,
                topOrigin: true,
                pixels: [1, 2, 3, 4]);

            using var stream = new MemoryStream(tga);
            Assert.ThrowsExactly<InvalidDataException>(() => TgaCodec.Decode(stream));
        }

        [TestMethod]
        public void DecodeExceedingBudgetThrowsInvalidDataExceptionForRawAndRle()
        {
            foreach (byte imageType in new byte[] { 2, 10 })
            {
                var header = new byte[18];
                header[2] = imageType;
                header[12] = 0x20;
                header[13] = 0x4E; // width = 20000
                header[14] = 0x20;
                header[15] = 0x4E; // height = 20000
                header[16] = 32;
                header[17] = 0x28;

                using var stream = new MemoryStream(header);
                Assert.ThrowsExactly<InvalidDataException>(() => TgaCodec.Decode(stream));
            }
        }

        [TestMethod]
        public async Task ResizeOperationPreservesOriginalTgaExtensionCasing()
        {
            using var inputDir = new TestDirectory();
            using var outputDir = new TestDirectory();

            var inputPath = Path.Combine(inputDir, "sample.TGA");
            var pixels = new byte[4 * 4 * 4];
            using (var fs = File.Create(inputPath))
            {
                TgaCodec.Encode(fs, 4, 4, pixels, includeAlpha: true);
            }

            var settings = new Settings { SelectedSizeIndex = 0 };
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize
            {
                Name = "Small",
                Width = 2,
                Height = 2,
                Fit = ResizeFit.Stretch,
            });

            await new ResizeOperation(inputPath, outputDir, settings).ExecuteAsync();

            var outputPath = outputDir.File();
            Assert.AreEqual(".TGA", Path.GetExtension(outputPath));
        }

        [TestMethod]
        public async Task ResizeOperationRejectsTgaDimensionsAboveLimitBeforeCreatingOutputFile()
        {
            using var inputDir = new TestDirectory();
            using var outputDir = new TestDirectory();

            var inputPath = Path.Combine(inputDir, "sample.tga");
            var pixels = new byte[4 * 4 * 4];
            using (var fs = File.Create(inputPath))
            {
                TgaCodec.Encode(fs, 4, 4, pixels, includeAlpha: true);
            }

            var settings = new Settings { SelectedSizeIndex = 0 };
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize
            {
                Name = "TooWide",
                Width = 70000,
                Height = 4,
                Fit = ResizeFit.Stretch,
            });

            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
                new ResizeOperation(inputPath, outputDir, settings).ExecuteAsync());
            Assert.AreEqual(0, Directory.GetFiles(outputDir).Length);
        }

        [TestMethod]
        public void Decode32BitWithoutAlphaBitsTreatsPixelsAsOpaque()
        {
            var header = new byte[18];
            header[2] = 2; // uncompressed true-color
            header[12] = 1; // width = 1
            header[14] = 1; // height = 1
            header[16] = 32;
            header[17] = 0x20; // top-left, 0 alpha bits

            byte[] pixels = [10, 20, 30, 0];
            using var stream = new MemoryStream();
            stream.Write(header);
            stream.Write(pixels);
            stream.Position = 0;

            var decoded = TgaCodec.Decode(stream);
            Assert.IsFalse(decoded.HasAlpha);
            AssertPixel(decoded.BgraPixels, 0, 10, 20, 30, 255);
        }

        [TestMethod]
        public async Task ResizeOperationRejectsTgaExceedingPixelBudgetBeforeCreatingOutputFile()
        {
            using var inputDir = new TestDirectory();
            using var outputDir = new TestDirectory();

            var inputPath = Path.Combine(inputDir, "sample.tga");
            var pixels = new byte[4 * 4 * 4];
            using (var fs = File.Create(inputPath))
            {
                TgaCodec.Encode(fs, 4, 4, pixels, includeAlpha: true);
            }

            var settings = new Settings { SelectedSizeIndex = 0 };
            settings.Sizes.Clear();
            settings.Sizes.Add(new ResizeSize
            {
                Name = "TooManyPixels",
                Width = 10000,
                Height = 10000,
                Fit = ResizeFit.Stretch,
            });

            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
                new ResizeOperation(inputPath, outputDir, settings).ExecuteAsync());
            Assert.AreEqual(0, Directory.GetFiles(outputDir).Length);
        }

        [TestMethod]
        public async Task ResizeOperationPreservesOrRemovesImageIdBasedOnRemoveMetadata()
        {
            using var inputDir = new TestDirectory();
            using var keptDir = new TestDirectory();
            using var strippedDir = new TestDirectory();

            byte[] imageId = [0x50, 0x54, 0x49, 0x44]; // "PTID"
            var inputPath = Path.Combine(inputDir, "with_id.tga");
            var pixels = new byte[4 * 4 * 4];
            using (var fs = File.Create(inputPath))
            {
                TgaCodec.Encode(fs, 4, 4, pixels, includeAlpha: true, imageId);
            }

            var keepSettings = new Settings { SelectedSizeIndex = 0, RemoveMetadata = false };
            keepSettings.Sizes.Clear();
            keepSettings.Sizes.Add(new ResizeSize { Name = "Half", Width = 2, Height = 2, Fit = ResizeFit.Stretch });
            await new ResizeOperation(inputPath, keptDir, keepSettings).ExecuteAsync();

            using (var outStream = File.OpenRead(keptDir.File()))
            {
                var decoded = TgaCodec.Decode(outStream);
                CollectionAssert.AreEqual(imageId, decoded.ImageId);
            }

            var stripSettings = new Settings { SelectedSizeIndex = 0, RemoveMetadata = true };
            stripSettings.Sizes.Clear();
            stripSettings.Sizes.Add(new ResizeSize { Name = "Half", Width = 2, Height = 2, Fit = ResizeFit.Stretch });
            await new ResizeOperation(inputPath, strippedDir, stripSettings).ExecuteAsync();

            using (var outStream = File.OpenRead(strippedDir.File()))
            {
                var decoded = TgaCodec.Decode(outStream);
                Assert.IsNull(decoded.ImageId);
            }
        }

        private static byte[] BuildUncompressedTga(int width, int height, byte bitsPerPixel, bool topOrigin, byte[] pixels)
        {
            var header = new byte[18];
            header[2] = 2; // uncompressed true-color
            header[12] = (byte)(width & 0xFF);
            header[13] = (byte)((width >> 8) & 0xFF);
            header[14] = (byte)(height & 0xFF);
            header[15] = (byte)((height >> 8) & 0xFF);
            header[16] = bitsPerPixel;
            header[17] = (byte)((topOrigin ? 0x20 : 0x00) | (bitsPerPixel == 32 ? 0x08 : 0x00));

            using var ms = new MemoryStream();
            ms.Write(header);
            ms.Write(pixels);
            return ms.ToArray();
        }

        private static void AssertPixel(byte[] bgra, int pixelIndex, byte b, byte g, byte r, byte a)
        {
            int offset = pixelIndex * 4;
            Assert.AreEqual(b, bgra[offset]);
            Assert.AreEqual(g, bgra[offset + 1]);
            Assert.AreEqual(r, bgra[offset + 2]);
            Assert.AreEqual(a, bgra[offset + 3]);
        }

        private static void AssertPixelNear(byte[] bgra, int pixelIndex, byte b, byte g, byte r, byte a, double tolerance)
        {
            int offset = pixelIndex * 4;
            Assert.AreEqual((double)b, bgra[offset], tolerance);
            Assert.AreEqual((double)g, bgra[offset + 1], tolerance);
            Assert.AreEqual((double)r, bgra[offset + 2], tolerance);
            Assert.AreEqual(a, bgra[offset + 3]);
        }
    }
}
