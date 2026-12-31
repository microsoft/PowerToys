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
                var ex = Assert.ThrowsExactly<InvalidDataException>(() => TgaCodec.Decode(stream));
                Assert.AreEqual(Resources.Error_TgaDimensionsExceedMaxSize, ex.Message);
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
            var rawHeader = new byte[18];
            rawHeader[2] = 2; // uncompressed true-color
            rawHeader[12] = 1; // width = 1
            rawHeader[14] = 1; // height = 1
            rawHeader[16] = 32;
            rawHeader[17] = 0x20; // top-left, 0 alpha bits

            byte[] rawPixels = [10, 20, 30, 0];
            using var rawStream = new MemoryStream();
            rawStream.Write(rawHeader);
            rawStream.Write(rawPixels);
            rawStream.Position = 0;

            var decodedRaw = TgaCodec.Decode(rawStream);
            Assert.IsFalse(decodedRaw.HasAlpha);
            AssertPixel(decodedRaw.BgraPixels, 0, 10, 20, 30, 255);

            // RLE 32-bit true-color with descriptor 0x20 (no alpha bits) and zero fourth bytes
            var rleHeader = new byte[18];
            rleHeader[2] = 10; // RLE true-color
            rleHeader[12] = 3; // width = 3
            rleHeader[14] = 1; // height = 1
            rleHeader[16] = 32;
            rleHeader[17] = 0x20; // top-left, 0 alpha bits

            byte[] rleData =
            [
                0x81, 10, 20, 30, 0, // RLE packet: 2 pixels with zero fourth byte
                0x00, 40, 50, 60, 0, // Raw packet: 1 pixel with zero fourth byte
            ];

            using var rleStream = new MemoryStream();
            rleStream.Write(rleHeader);
            rleStream.Write(rleData);
            rleStream.Position = 0;

            var decodedRle = TgaCodec.Decode(rleStream);
            Assert.IsFalse(decodedRle.HasAlpha);
            AssertPixel(decodedRle.BgraPixels, 0, 10, 20, 30, 255);
            AssertPixel(decodedRle.BgraPixels, 1, 10, 20, 30, 255);
            AssertPixel(decodedRle.BgraPixels, 2, 40, 50, 60, 255);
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

        [TestMethod]
        public async Task ResizeOperationAllowsOverwritingTgaWithEmptyStandardFooter()
        {
            using var inputDir = new TestDirectory();
            var inputPath = Path.Combine(inputDir, "empty_footer.tga");
            var pixels = new byte[4 * 4 * 4];
            byte[] footer = new byte[26];
            System.Text.Encoding.ASCII.GetBytes("TRUEVISION-XFILE.\0").CopyTo(footer, 8);

            using (var fs = File.Create(inputPath))
            {
                fs.Write(BuildUncompressedTga(width: 4, height: 4, bitsPerPixel: 32, topOrigin: true, pixels: pixels));
                fs.Write(footer);
            }

            using (var inStream = File.OpenRead(inputPath))
            {
                var decoded = TgaCodec.Decode(inStream);
                Assert.IsFalse(decoded.HasTrailingMetadata);
            }

            var keepSettings = new Settings { SelectedSizeIndex = 0, RemoveMetadata = false, Replace = true };
            keepSettings.Sizes.Clear();
            keepSettings.Sizes.Add(new ResizeSize { Name = "Half", Width = 2, Height = 2, Fit = ResizeFit.Stretch });
            await new ResizeOperation(inputPath, inputDir, keepSettings).ExecuteAsync();

            using var outStream = File.OpenRead(inputPath);
            var resized = TgaCodec.Decode(outStream);
            Assert.AreEqual(2, resized.Width);
            Assert.AreEqual(2, resized.Height);
            Assert.IsFalse(resized.HasTrailingMetadata);
        }

        [TestMethod]
        public async Task ResizeOperationRefusesToOverwriteTgaWithTrailingMetadataWhenKeepingMetadata()
        {
            using var inputDir = new TestDirectory();
            var inputPath = Path.Combine(inputDir, "with_extension.tga");
            var pixels = new byte[4 * 4 * 4];
            byte[] extensionArea = new byte[4];
            byte[] footer = new byte[26];
            uint extensionOffset = 18 + (uint)pixels.Length;
            BitConverter.GetBytes(extensionOffset).CopyTo(footer, 0);
            System.Text.Encoding.ASCII.GetBytes("TRUEVISION-XFILE.\0").CopyTo(footer, 8);

            using (var fs = File.Create(inputPath))
            {
                fs.Write(BuildUncompressedTga(width: 4, height: 4, bitsPerPixel: 32, topOrigin: true, pixels: pixels));
                fs.Write(extensionArea);
                fs.Write(footer);
            }

            byte[] originalBytes = File.ReadAllBytes(inputPath);

            var keepSettings = new Settings { SelectedSizeIndex = 0, RemoveMetadata = false, Replace = true };
            keepSettings.Sizes.Clear();
            keepSettings.Sizes.Add(new ResizeSize { Name = "Half", Width = 2, Height = 2, Fit = ResizeFit.Stretch });

            var ex = await Assert.ThrowsExactlyAsync<NotSupportedException>(() =>
                new ResizeOperation(inputPath, inputDir, keepSettings).ExecuteAsync());
            Assert.AreEqual(Resources.Error_TgaTrailingMetadataReplaceNotSupported, ex.Message);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(inputPath));

            var stripSettings = new Settings { SelectedSizeIndex = 0, RemoveMetadata = true, Replace = true };
            stripSettings.Sizes.Clear();
            stripSettings.Sizes.Add(new ResizeSize { Name = "Half", Width = 2, Height = 2, Fit = ResizeFit.Stretch });
            await new ResizeOperation(inputPath, inputDir, stripSettings).ExecuteAsync();

            using var outStream = File.OpenRead(inputPath);
            var resized = TgaCodec.Decode(outStream);
            Assert.AreEqual(2, resized.Width);
            Assert.AreEqual(2, resized.Height);
            Assert.IsFalse(resized.HasTrailingMetadata);
        }

        [TestMethod]
        public void DecodeUncompressedWithShortRasterAndFooterThrowsInsteadOfReadingFooterAsPixels()
        {
            // 4x2 32-bit needs 32 raster bytes; provide only 8 raster bytes + 26-byte footer (34 >= 32 total bytes)
            byte[] footer = new byte[26];
            System.Text.Encoding.ASCII.GetBytes("TRUEVISION-XFILE.\0").CopyTo(footer, 8);

            byte[] truncated = BuildUncompressedTga(
                width: 4,
                height: 2,
                bitsPerPixel: 32,
                topOrigin: true,
                pixels: new byte[8]);

            using var stream = new MemoryStream();
            stream.Write(truncated);
            stream.Write(footer);
            stream.Position = 0;

            var ex = Assert.ThrowsExactly<InvalidDataException>(() => TgaCodec.Decode(stream));
            Assert.AreEqual(Resources.Error_TgaUnexpectedEndOfStream, ex.Message);
        }

        [TestMethod]
        public void DecodeRleBelowMinimumPacketBytesThrowsBeforeAllocating()
        {
            // 129x1 32-bit RLE requires at least 2 packets * (1 + 4) = 10 bytes
            var header = new byte[18];
            header[2] = 10; // RLE true-color
            header[12] = 129; // width = 129
            header[14] = 1; // height = 1
            header[16] = 32;
            header[17] = 0x28;

            byte[] singlePacket = [0xFF, 1, 2, 3, 4]; // only 5 bytes
            using var stream = new MemoryStream();
            stream.Write(header);
            stream.Write(singlePacket);
            stream.Position = 0;

            var ex = Assert.ThrowsExactly<InvalidDataException>(() => TgaCodec.Decode(stream));
            Assert.AreEqual(Resources.Error_TgaUnexpectedEndOfRleStream, ex.Message);
        }

        [TestMethod]
        public void DecodeRleWithShortRasterAndFooterThrowsInsteadOfReadingFooterAsPixels()
        {
            // 130x1 32-bit RLE requires at least 2 packets * 5 = 10 bytes (minRleBytes).
            // Provide 13 raster bytes (>= 10, so the precheck passes) ending with a truncated 3-byte packet,
            // followed immediately by a 26-byte TGA 2.0 footer.
            byte[] footer = new byte[26];
            System.Text.Encoding.ASCII.GetBytes("TRUEVISION-XFILE.\0").CopyTo(footer, 8);

            var header = new byte[18];
            header[2] = 10; // RLE true-color
            header[12] = 130; // width = 130
            header[14] = 1; // height = 1
            header[16] = 32;
            header[17] = 0x28;

            byte[] rleData =
            [
                0x80, 10, 20, 30, 255, // run of 1 pixel (5 bytes)
                0x80, 11, 21, 31, 255, // run of 1 pixel (5 bytes)
                0x80, 40, 50, // run of 1 pixel, truncated payload (3 bytes instead of 5)
            ];

            using var stream = new MemoryStream();
            stream.Write(header);
            stream.Write(rleData);
            stream.Write(footer);
            stream.Position = 0;

            var ex = Assert.ThrowsExactly<InvalidDataException>(() => TgaCodec.Decode(stream));
            Assert.AreEqual(Resources.Error_TgaUnexpectedEndOfRleStream, ex.Message);
        }

        [TestMethod]
        public void DecodeWithTruncatedImageIdAndFooterThrowsInsteadOfReadingFooterAsPixels()
        {
            // 1x1 32-bit TGA claiming a 20-byte Image ID, but only 4 bytes exist before the 26-byte footer.
            // Total bytes after header (30) >= 20 + 4, so an unbounded Image ID read would consume footer bytes.
            byte[] footer = new byte[26];
            System.Text.Encoding.ASCII.GetBytes("TRUEVISION-XFILE.\0").CopyTo(footer, 8);

            var header = new byte[18];
            header[0] = 20; // Image ID length
            header[2] = 2; // uncompressed true-color
            header[12] = 1; // width = 1
            header[14] = 1; // height = 1
            header[16] = 32;
            header[17] = 0x28;

            using var stream = new MemoryStream();
            stream.Write(header);
            stream.Write(new byte[] { 1, 2, 3, 4 });
            stream.Write(footer);
            stream.Position = 0;

            var ex = Assert.ThrowsExactly<InvalidDataException>(() => TgaCodec.Decode(stream));
            Assert.AreEqual(Resources.Error_TgaUnexpectedEndOfStream, ex.Message);
        }

        [TestMethod]
        public void EncodeAndDecodeRoundTripWithFooterSignatureInPixels()
        {
            // 8x1 32-bit image (32 pixel bytes) whose last 18 pixel bytes match the TGA 2.0 footer signature.
            // Because Encode appends an empty standard TGA 2.0 footer, Decode must reopen its own output cleanly.
            var bgra = new byte[8 * 1 * 4];
            for (int i = 0; i < bgra.Length; i++)
            {
                bgra[i] = (byte)(i + 1);
            }

            byte[] signature = System.Text.Encoding.ASCII.GetBytes("TRUEVISION-XFILE.\0");
            signature.CopyTo(bgra, bgra.Length - signature.Length);

            using var stream = new MemoryStream();
            TgaCodec.Encode(stream, width: 8, height: 1, bgra, includeAlpha: true);
            stream.Position = 0;

            TgaImage decoded = TgaCodec.Decode(stream);
            Assert.AreEqual(8, decoded.Width);
            Assert.AreEqual(1, decoded.Height);
            Assert.IsTrue(decoded.HasAlpha);
            Assert.IsFalse(decoded.HasTrailingMetadata);
            CollectionAssert.AreEqual(bgra, decoded.BgraPixels);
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
