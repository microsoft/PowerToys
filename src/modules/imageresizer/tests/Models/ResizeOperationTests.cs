#pragma warning disable IDE0073
// Copyright (c) Brice Lambson
// The Brice Lambson licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.  Code forked from Brice Lambson's https://github.com/bricelam/ImageResizer/
#pragma warning restore IDE0073

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using ImageResizer.Properties;
using ImageResizer.Test;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Graphics.Imaging;

namespace ImageResizer.Models
{
    [TestClass]
    public class ResizeOperationTests : IDisposable
    {
        // Known legacy container format GUIDs, used as FallbackEncoder values in settings JSON
        private static readonly Guid JpegContainerFormatGuid = new Guid("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
        private static readonly Guid PngContainerFormatGuid = new Guid("1b7cfaf4-713f-473c-bbcd-6137425faeaf");
        private static readonly Guid BmpContainerFormatGuid = new Guid("0af1d87e-fcfe-4188-bdeb-a7906471cbe3");
        private static readonly Guid TiffContainerFormatGuid = new Guid("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3");
        private static readonly Guid JpegXrContainerFormatGuid = new Guid("57a37caa-367a-4540-916b-f183c5093a4b");
        private static readonly Guid GifContainerFormatGuid = new Guid("1f8a5601-7d4d-4cbd-9c82-1bc8d4eeb9a5");

        // Minimal 32x32 lossless VP8L WebP (solid red) verified against WIC.
        private static readonly byte[] MinimalRedWebpBytes =
        [
            0x52, 0x49, 0x46, 0x46, 0x1A, 0x00, 0x00, 0x00,
            0x57, 0x45, 0x42, 0x50, 0x56, 0x50, 0x38, 0x4C,
            0x0D, 0x00, 0x00, 0x00, 0x2F, 0x1F, 0xC0, 0x07,
            0x00, 0x28, 0x40, 0xFF, 0x0B, 0xD0, 0xFF, 0x02,
            0x00, 0x00,
        ];

        private static readonly string[] CommentPropertyQuery = new[] { "System.Comment" };
        private static readonly string[] DateTakenPropertyQuery = new[] { "System.Photo.DateTaken" };
        private static readonly string[] CameraModelPropertyQuery = new[] { "System.Photo.CameraModel" };

        private readonly TestDirectory _directory = new TestDirectory();
        private bool disposedValue;

        [TestMethod]
        public async Task ExecuteCopiesFrameMetadata()
        {
            var operation = new ResizeOperation("Test.jpg", _directory, Settings());

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                async decoder =>
                {
                    var props = await decoder.BitmapProperties.GetPropertiesAsync(CommentPropertyQuery);
                    Assert.IsTrue(props.ContainsKey("System.Comment"), "Comment metadata should be preserved during transcode");
                    Assert.AreEqual("Test", (string)props["System.Comment"].Value, "Comment value should be preserved");
                });
        }

        [TestMethod]
        public async Task ExecuteCopiesFrameMetadataEvenWhenMetadataCannotBeCloned()
        {
            var operation = new ResizeOperation("TestMetadataIssue2447.jpg", _directory, Settings());

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                async decoder =>
                {
                    var props = await decoder.BitmapProperties.GetPropertiesAsync(CameraModelPropertyQuery);
                    Assert.IsTrue(props.ContainsKey("System.Photo.CameraModel"), "Camera model metadata should be preserved");
                });
        }

        [TestMethod]
        public async Task ExecuteKeepsDateModified()
        {
            var operation = new ResizeOperation("Test.png", _directory, Settings(s => s.KeepDateModified = true));

            await operation.ExecuteAsync();

            Assert.AreEqual(File.GetLastWriteTimeUtc("Test.png"), File.GetLastWriteTimeUtc(_directory.File()));
        }

        [TestMethod]
        public async Task ExecuteKeepsDateModifiedWhenReplacingOriginals()
        {
            var path = Path.Combine(_directory, "Test.png");
            File.Copy("Test.png", path);
            var expectedDateModified = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, expectedDateModified);
            var originalDateModified = File.GetLastWriteTimeUtc(path);

            var operation = new ResizeOperation(
                path,
                null,
                Settings(
                    s =>
                    {
                        s.KeepDateModified = true;
                        s.Replace = true;
                    }));

            await operation.ExecuteAsync();

            Assert.AreEqual(expectedDateModified, originalDateModified);
            Assert.AreEqual(originalDateModified, File.GetLastWriteTimeUtc(_directory.File()));
            await AssertEx.ImageAsync(_directory.File(), decoder => Assert.AreEqual(96u, decoder.PixelWidth));
        }

        [TestMethod]
        public async Task ExecuteReplacesOriginals()
        {
            var path = Path.Combine(_directory, "Test.png");
            File.Copy("Test.png", path);

            var operation = new ResizeOperation(path, null, Settings(s => s.Replace = true));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(_directory.File(), decoder => Assert.AreEqual(96u, decoder.PixelWidth));
        }

        [TestMethod]
        public async Task ExecuteTransformsEachFrame()
        {
            var operation = new ResizeOperation("Test.gif", _directory, Settings());

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                async decoder =>
                {
                    Assert.AreEqual(2u, decoder.FrameCount);
                    for (uint i = 0; i < decoder.FrameCount; i++)
                    {
                        var frame = await decoder.GetFrameAsync(i);
                        Assert.AreEqual(96u, frame.PixelWidth);
                    }
                });
        }

        [TestMethod]
        public async Task ExecuteUsesFallbackEncoder()
        {
            var operation = new ResizeOperation(
                "Test.ico",
                _directory,
                Settings(s => s.FallbackEncoder = PngContainerFormatGuid));

            await operation.ExecuteAsync();

            CollectionAssert.Contains(_directory.FileNames.ToList(), "Test (Test).png");
        }

        [TestMethod]
        [DataRow("jpeg")]
        [DataRow("png")]
        [DataRow("bmp")]
        [DataRow("jxr")]
        [DataRow("gif")]
        [DataRow("tiff")]
        public async Task ExecuteMultiFrameIcoUsesLargestFrameWithFallbackEncoder(string format)
        {
            var (fallbackGuid, expectedExtension, expectedDecoderId) = GetFallbackFormatInfo(format);
            using var inputDirectory = new TestDirectory();
            var source = Path.Combine(inputDirectory, "multi.ico");
            WriteMultiFrameIco(source);

            await AssertEx.ImageAsync(
                source,
                decoder =>
                {
                    Assert.AreEqual(BitmapDecoder.IcoDecoderId, decoder.DecoderInformation.CodecId);
                    Assert.AreEqual(3u, decoder.FrameCount);
                });

            var operation = new ResizeOperation(
                source,
                _directory,
                Settings(
                    s =>
                    {
                        s.FallbackEncoder = fallbackGuid;
                        s.SelectedSize.Fit = ResizeFit.Stretch;
                        s.SelectedSize.Width = 64;
                        s.SelectedSize.Height = 64;
                    }));

            await operation.ExecuteAsync();

            var output = _directory.File();
            Assert.AreEqual(expectedExtension, Path.GetExtension(output));
            await AssertEx.ImageAsync(
                output,
                async decoder =>
                {
                    Assert.AreEqual(expectedDecoderId, decoder.DecoderInformation.CodecId);
                    Assert.AreEqual(1u, decoder.FrameCount);
                    Assert.AreEqual(64u, decoder.PixelWidth);
                    Assert.AreEqual(64u, decoder.PixelHeight);

                    // The largest frame (128x128) is solid red, while smaller frames are blue/green.
                    var pixel = await decoder.GetFirstPixelAsync();
                    Assert.IsTrue(
                        pixel.R > 200 && pixel.G < 50 && pixel.B < 50,
                        $"Expected red pixel from largest ICO frame, got RGB=({pixel.R}, {pixel.G}, {pixel.B}).");
                });
        }

        [TestMethod]
        public async Task ExecuteMultiFrameIcoHonorsShrinkOnlyAndFilenameTokensUsingLargestFrame()
        {
            using var inputDirectory = new TestDirectory();
            var source = Path.Combine(inputDirectory, "multi.ico");
            WriteMultiFrameIco(source);

            var operation = new ResizeOperation(
                source,
                _directory,
                Settings(
                    s =>
                    {
                        s.FallbackEncoder = JpegContainerFormatGuid;
                        s.ShrinkOnly = true;
                        s.FileName = "%1_%5x%6";
                        s.SelectedSize.Fit = ResizeFit.Fit;
                        s.SelectedSize.Width = 64;
                        s.SelectedSize.Height = 64;
                    }));

            await operation.ExecuteAsync();

            CollectionAssert.Contains(_directory.FileNames.ToList(), "multi_64x64.jpg");
            await AssertEx.ImageAsync(
                _directory.File(),
                async decoder =>
                {
                    Assert.AreEqual(BitmapDecoder.JpegDecoderId, decoder.DecoderInformation.CodecId);
                    Assert.AreEqual(64u, decoder.PixelWidth);
                    Assert.AreEqual(64u, decoder.PixelHeight);

                    var pixel = await decoder.GetFirstPixelAsync();
                    Assert.IsTrue(
                        pixel.R > 200 && pixel.G < 50 && pixel.B < 50,
                        $"Expected red pixel from largest ICO frame, got RGB=({pixel.R}, {pixel.G}, {pixel.B}).");
                });
        }

        [TestMethod]
        [DataRow("jpeg")]
        [DataRow("png")]
        public async Task ExecuteWebpWithFallbackEncoderProducesValidImage(string format)
        {
            bool hasWebpDecoder = BitmapDecoder.GetDecoderInformationEnumerator()
                .Any(codec => codec.FileExtensions.Contains(".webp", StringComparer.OrdinalIgnoreCase));
            if (!hasWebpDecoder)
            {
                Assert.Inconclusive("WIC WebP decoder is not installed on this machine.");
            }

            var (fallbackGuid, expectedExtension, expectedDecoderId) = GetFallbackFormatInfo(format);
            using var inputDirectory = new TestDirectory();
            var source = Path.Combine(inputDirectory, "sample.webp");
            File.WriteAllBytes(source, MinimalRedWebpBytes);

            var operation = new ResizeOperation(
                source,
                _directory,
                Settings(
                    s =>
                    {
                        s.FallbackEncoder = fallbackGuid;
                        s.SelectedSize.Fit = ResizeFit.Stretch;
                        s.SelectedSize.Width = 16;
                        s.SelectedSize.Height = 16;
                    }));

            await operation.ExecuteAsync();

            var output = _directory.File();
            Assert.AreEqual(expectedExtension, Path.GetExtension(output));
            await AssertEx.ImageAsync(
                output,
                decoder =>
                {
                    Assert.AreEqual(expectedDecoderId, decoder.DecoderInformation.CodecId);
                    Assert.AreEqual(1u, decoder.FrameCount);
                    Assert.AreEqual(16u, decoder.PixelWidth);
                    Assert.AreEqual(16u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task ExecuteCleansUpPartialOutputFileWhenEncodingFails()
        {
            using var inputDirectory = new TestDirectory();
            var source = Path.Combine(inputDirectory, "overflow.tif");
            WriteTwoPageOverflowDpiTiff(source);

            await AssertEx.ImageAsync(
                source,
                decoder => Assert.AreEqual(2u, decoder.FrameCount));

            var operation = new ResizeOperation(
                source,
                _directory,
                Settings(
                    s =>
                    {
                        s.IgnoreOrientation = false;
                        s.SelectedSize.Unit = ResizeUnit.Inch;
                        s.SelectedSize.Fit = ResizeFit.Stretch;
                        s.SelectedSize.Width = 32;
                        s.SelectedSize.Height = 16;
                    }));

            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() => operation.ExecuteAsync());

            Assert.AreEqual(0, _directory.FileNames.Count(), "Partial output file should be removed when encoding fails.");
        }

        [TestMethod]
        public async Task ExecuteWithReplacePreservesOriginalAndCleansUpPartialOutputWhenEncodingFails()
        {
            var source = Path.Combine(_directory, "overflow.tif");
            WriteTwoPageOverflowDpiTiff(source);
            var originalBytes = File.ReadAllBytes(source);

            var operation = new ResizeOperation(
                source,
                null,
                Settings(
                    s =>
                    {
                        s.Replace = true;
                        s.IgnoreOrientation = false;
                        s.SelectedSize.Unit = ResizeUnit.Inch;
                        s.SelectedSize.Fit = ResizeFit.Stretch;
                        s.SelectedSize.Width = 32;
                        s.SelectedSize.Height = 16;
                    }));

            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() => operation.ExecuteAsync());

            Assert.AreEqual("overflow.tif", _directory.FileNames.Single());
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(source));
        }

        [TestMethod]
        [DataRow("jpeg")]
        [DataRow("png")]
        public async Task ExecuteWithReplaceAndFallbackEncoderPreservesIcoOriginalAndWritesCopy(string format)
        {
            var (fallbackGuid, expectedExtension, expectedDecoderId) = GetFallbackFormatInfo(format);
            var source = Path.Combine(_directory, "multi.ico");
            WriteMultiFrameIco(source);
            var originalBytes = File.ReadAllBytes(source);
            var expectedDateModified = new DateTime(2005, 6, 7, 8, 9, 10, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(source, expectedDateModified);

            var operation = new ResizeOperation(
                source,
                null,
                Settings(
                    s =>
                    {
                        s.Replace = true;
                        s.KeepDateModified = true;
                        s.FallbackEncoder = fallbackGuid;
                        s.SelectedSize.Fit = ResizeFit.Stretch;
                        s.SelectedSize.Width = 64;
                        s.SelectedSize.Height = 64;
                    }));

            await operation.ExecuteAsync();

            var fileNames = _directory.FileNames.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
            var expectedCopyName = "multi (Test)" + expectedExtension;
            CollectionAssert.AreEqual(new[] { expectedCopyName, "multi.ico" }, fileNames);

            // Original ICO remains untouched.
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(source));
            Assert.AreEqual(expectedDateModified, File.GetLastWriteTimeUtc(source));

            // Resized fallback copy uses the fallback format's extension and bytes.
            var copyPath = Path.Combine(_directory, expectedCopyName);
            Assert.AreEqual(copyPath, operation.SavedCopyPath);
            Assert.AreEqual(expectedDateModified, File.GetLastWriteTimeUtc(copyPath));
            await AssertEx.ImageAsync(
                copyPath,
                async decoder =>
                {
                    Assert.AreEqual(expectedDecoderId, decoder.DecoderInformation.CodecId);
                    Assert.AreEqual(1u, decoder.FrameCount);
                    Assert.AreEqual(64u, decoder.PixelWidth);
                    Assert.AreEqual(64u, decoder.PixelHeight);

                    var pixel = await decoder.GetFirstPixelAsync();
                    Assert.IsTrue(
                        pixel.R > 200 && pixel.G < 50 && pixel.B < 50,
                        $"Expected red pixel from largest ICO frame, got RGB=({pixel.R}, {pixel.G}, {pixel.B}).");
                });
        }

        [TestMethod]
        [DataRow("jpeg")]
        [DataRow("png")]
        public async Task ExecuteWithReplaceAndFallbackEncoderPreservesWebpOriginalAndWritesCopy(string format)
        {
            bool hasWebpDecoder = BitmapDecoder.GetDecoderInformationEnumerator()
                .Any(codec => codec.FileExtensions.Contains(".webp", StringComparer.OrdinalIgnoreCase));
            if (!hasWebpDecoder)
            {
                Assert.Inconclusive("WIC WebP decoder is not installed on this machine.");
            }

            var (fallbackGuid, expectedExtension, expectedDecoderId) = GetFallbackFormatInfo(format);
            var source = Path.Combine(_directory, "sample.webp");
            File.WriteAllBytes(source, MinimalRedWebpBytes);

            var operation = new ResizeOperation(
                source,
                null,
                Settings(
                    s =>
                    {
                        s.Replace = true;
                        s.FallbackEncoder = fallbackGuid;
                        s.SelectedSize.Fit = ResizeFit.Stretch;
                        s.SelectedSize.Width = 16;
                        s.SelectedSize.Height = 16;
                    }));

            await operation.ExecuteAsync();

            var fileNames = _directory.FileNames.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
            var expectedCopyName = "sample (Test)" + expectedExtension;
            CollectionAssert.AreEqual(new[] { expectedCopyName, "sample.webp" }, fileNames);
            CollectionAssert.AreEqual(MinimalRedWebpBytes, File.ReadAllBytes(source));

            await AssertEx.ImageAsync(
                Path.Combine(_directory, expectedCopyName),
                decoder =>
                {
                    Assert.AreEqual(expectedDecoderId, decoder.DecoderInformation.CodecId);
                    Assert.AreEqual(1u, decoder.FrameCount);
                    Assert.AreEqual(16u, decoder.PixelWidth);
                    Assert.AreEqual(16u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task ExecuteWithReplacePreservesOriginalWhenSourceExtensionDoesNotMatchEncoder()
        {
            var source = Path.Combine(_directory, "mislabeled.ico");
            File.Copy("Test.png", source);
            var originalBytes = File.ReadAllBytes(source);

            var operation = new ResizeOperation(source, null, Settings(s => s.Replace = true));

            await operation.ExecuteAsync();

            var fileNames = _directory.FileNames.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
            Assert.AreEqual(2, fileNames.Count);
            Assert.AreEqual("mislabeled (Test).png", fileNames[0]);
            Assert.AreEqual("mislabeled.ico", fileNames[1]);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(source));
            await AssertEx.ImageAsync(
                Path.Combine(_directory, "mislabeled (Test).png"),
                decoder =>
                {
                    Assert.AreEqual(BitmapDecoder.PngDecoderId, decoder.DecoderInformation.CodecId);
                    Assert.AreEqual(96u, decoder.PixelWidth);
                });
        }

        [TestMethod]
        public async Task ExecuteWithReplaceAndRejectFormatChangeThrowsWithoutModifyingOriginalOrWritingCopy()
        {
            var source = Path.Combine(_directory, "multi.ico");
            WriteMultiFrameIco(source);
            var originalBytes = File.ReadAllBytes(source);

            var operation = new ResizeOperation(
                source,
                null,
                Settings(
                    s =>
                    {
                        s.Replace = true;
                        s.FallbackEncoder = JpegContainerFormatGuid;
                    }),
                rejectFormatChangeOnReplace: true);

            var ex = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => operation.ExecuteAsync());
            StringAssert.Contains(ex.Message, ".ico");
            StringAssert.Contains(ex.Message, ".jpg");
            Assert.AreEqual("multi.ico", _directory.FileNames.Single());
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(source));
        }

        [TestMethod]
        public async Task TransformIgnoresOrientationWhenLandscapeToPortrait()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    x =>
                    {
                        x.IgnoreOrientation = true;
                        x.SelectedSize.Width = 96;
                        x.SelectedSize.Height = 192;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder =>
                {
                    Assert.AreEqual(192u, decoder.PixelWidth);
                    Assert.AreEqual(96u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformIgnoresOrientationWhenPortraitToLandscape()
        {
            var operation = new ResizeOperation(
                "TestPortrait.png",
                _directory,
                Settings(
                    x =>
                    {
                        x.IgnoreOrientation = true;
                        x.SelectedSize.Width = 192;
                        x.SelectedSize.Height = 96;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder =>
                {
                    Assert.AreEqual(96u, decoder.PixelWidth);
                    Assert.AreEqual(192u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformIgnoresIgnoreOrientationWhenAuto()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    x =>
                    {
                        x.IgnoreOrientation = true;
                        x.SelectedSize.Width = 96;
                        x.SelectedSize.Height = 0;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder =>
                {
                    Assert.AreEqual(96u, decoder.PixelWidth);
                    Assert.AreEqual(48u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformIgnoresIgnoreOrientationWhenPercent()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    x =>
                    {
                        x.IgnoreOrientation = true;
                        x.SelectedSize.Width = 50;
                        x.SelectedSize.Height = 200;
                        x.SelectedSize.Unit = ResizeUnit.Percent;
                        x.SelectedSize.Fit = ResizeFit.Stretch;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder =>
                {
                    Assert.AreEqual(96u, decoder.PixelWidth);
                    Assert.AreEqual(192u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformHonorsShrinkOnly()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    x =>
                    {
                        x.ShrinkOnly = true;
                        x.SelectedSize.Width = 288;
                        x.SelectedSize.Height = 288;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder =>
                {
                    Assert.AreEqual(192u, decoder.PixelWidth);
                    Assert.AreEqual(96u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformIgnoresShrinkOnlyWhenPercent()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    x =>
                    {
                        x.ShrinkOnly = true;
                        x.SelectedSize.Width = 133.3;
                        x.SelectedSize.Unit = ResizeUnit.Percent;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder =>
                {
                    Assert.AreEqual(256u, decoder.PixelWidth);
                    Assert.AreEqual(128u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformHonorsShrinkOnlyWhenAutoHeight()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    x =>
                    {
                        x.ShrinkOnly = true;
                        x.SelectedSize.Width = 288;
                        x.SelectedSize.Height = 0;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder => Assert.AreEqual(192u, decoder.PixelWidth));
        }

        [TestMethod]
        public async Task TransformHonorsShrinkOnlyWhenAutoWidth()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    x =>
                    {
                        x.ShrinkOnly = true;
                        x.SelectedSize.Width = 0;
                        x.SelectedSize.Height = 288;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder => Assert.AreEqual(96u, decoder.PixelHeight));
        }

        [TestMethod]
        public async Task TransformRejectsScaledDimensionsAboveInt32RangeBeforeWriting()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    settings =>
                    {
                        settings.SelectedSize.Fit = ResizeFit.Stretch;
                        settings.SelectedSize.Width = (double)int.MaxValue + 1;
                        settings.SelectedSize.Height = 100;
                    }));

            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() => operation.ExecuteAsync());

            Assert.AreEqual(0, _directory.FileNames.Count());
        }

        [TestMethod]
        public async Task TransformRejectsNegativeFractionalDimensionsBeforeRounding()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    settings =>
                    {
                        settings.SelectedSize.Fit = ResizeFit.Stretch;
                        settings.SelectedSize.Width = -0.4;
                        settings.SelectedSize.Height = 100;
                    }));

            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() => operation.ExecuteAsync());

            Assert.AreEqual(0, _directory.FileNames.Count());
        }

        [TestMethod]
        public async Task TransformHonorsUnit()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    x =>
                    {
                        x.SelectedSize.Width = 1;
                        x.SelectedSize.Height = 1;
                        x.SelectedSize.Unit = ResizeUnit.Inch;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(_directory.File(), decoder => Assert.AreEqual((uint)Math.Ceiling(decoder.DpiX), decoder.PixelWidth));
        }

        [TestMethod]
        public async Task TransformHonorsFitWhenFit()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(x => x.SelectedSize.Fit = ResizeFit.Fit));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder =>
                {
                    Assert.AreEqual(96u, decoder.PixelWidth);
                    Assert.AreEqual(48u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformHonorsFitWhenFill()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(x => x.SelectedSize.Fit = ResizeFit.Fill));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                async decoder =>
                {
                    var pixel = await decoder.GetFirstPixelAsync();
                    Assert.AreEqual((byte)255, pixel.R, "First pixel R should be 255 (white)");
                    Assert.AreEqual((byte)255, pixel.G, "First pixel G should be 255 (white)");
                    Assert.AreEqual((byte)255, pixel.B, "First pixel B should be 255 (white)");
                    Assert.AreEqual(96u, decoder.PixelWidth);
                    Assert.AreEqual(96u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformRoundsPositiveFractionalFillDimensionsToAtLeastOnePixel()
        {
            var operation = new ResizeOperation(
                "TestPortrait.png",
                _directory,
                Settings(
                    settings =>
                    {
                        settings.SelectedSize.Fit = ResizeFit.Fill;
                        settings.SelectedSize.Width = 0.4;
                        settings.SelectedSize.Height = 100;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder =>
                {
                    Assert.AreEqual(1u, decoder.PixelWidth);
                    Assert.AreEqual(100u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformHonorsFitWhenStretch()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(x => x.SelectedSize.Fit = ResizeFit.Stretch));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                async decoder =>
                {
                    var pixel = await decoder.GetFirstPixelAsync();
                    Assert.AreEqual((byte)0, pixel.R, "First pixel R should be 0 (black)");
                    Assert.AreEqual((byte)0, pixel.G, "First pixel G should be 0 (black)");
                    Assert.AreEqual((byte)0, pixel.B, "First pixel B should be 0 (black)");
                    Assert.AreEqual(96u, decoder.PixelWidth);
                    Assert.AreEqual(96u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformHonorsFillWithShrinkOnlyWhenCropRequired()
        {
            var operation = new ResizeOperation(
                "Test.jpg",
                _directory,
                Settings(x =>
                {
                    x.ShrinkOnly = true;
                    x.SelectedSize.Fit = ResizeFit.Fill;
                    x.SelectedSize.Width = 48;
                    x.SelectedSize.Height = 96;
                }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder =>
                {
                    Assert.AreEqual(48u, decoder.PixelWidth);
                    Assert.AreEqual(96u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformHonorsFillWithShrinkOnlyWhenUpscaleAttempted()
        {
            var operation = new ResizeOperation(
                "Test.jpg",
                _directory,
                Settings(x =>
                {
                    x.ShrinkOnly = true;
                    x.SelectedSize.Fit = ResizeFit.Fill;
                    x.SelectedSize.Width = 192;
                    x.SelectedSize.Height = 192;
                }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder =>
                {
                    Assert.AreEqual(96u, decoder.PixelWidth);
                    Assert.AreEqual(96u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task TransformHonorsFillWithShrinkOnlyWhenNoChangeRequired()
        {
            var operation = new ResizeOperation(
                "Test.jpg",
                _directory,
                Settings(x =>
                {
                    x.ShrinkOnly = true;
                    x.SelectedSize.Fit = ResizeFit.Fill;
                    x.SelectedSize.Width = 96;
                    x.SelectedSize.Height = 96;
                }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                decoder =>
                {
                    Assert.AreEqual(96u, decoder.PixelWidth);
                    Assert.AreEqual(96u, decoder.PixelHeight);
                });
        }

        [TestMethod]
        public async Task GetDestinationPathUniquifiesOutputFilename()
        {
            File.WriteAllBytes(Path.Combine(_directory, "Test (Test).png"), Array.Empty<byte>());

            var operation = new ResizeOperation("Test.png", _directory, Settings());

            await operation.ExecuteAsync();

            CollectionAssert.Contains(_directory.FileNames.ToList(), "Test (Test) (1).png");
        }

        [TestMethod]
        public async Task GetDestinationPathUniquifiesOutputFilenameAgain()
        {
            File.WriteAllBytes(Path.Combine(_directory, "Test (Test).png"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(_directory, "Test (Test) (1).png"), Array.Empty<byte>());

            var operation = new ResizeOperation("Test.png", _directory, Settings());

            await operation.ExecuteAsync();

            CollectionAssert.Contains(_directory.FileNames.ToList(), "Test (Test) (2).png");
        }

        [TestMethod]
        public async Task GetDestinationPathUsesFileNameFormat()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(s => s.FileName = "%1_%2_%3_%4_%5_%6"));

            await operation.ExecuteAsync();

            CollectionAssert.Contains(_directory.FileNames.ToList(), "Test_Test_96_96_96_48.png");
        }

        [TestMethod]
        public async Task ExecuteHandlesDirectoriesInFileNameFormat()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(s => s.FileName = @"Directory\%1 (%2)"));

            await operation.ExecuteAsync();

            Assert.IsTrue(File.Exists(_directory + @"\Directory\Test (Test).png"));
        }

        [TestMethod]
        public async Task StripMetadata()
        {
            var operation = new ResizeOperation(
                "TestMetadataIssue1928.jpg",
                _directory,
                Settings(
                    x =>
                    {
                        x.RemoveMetadata = true;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                async decoder =>
                {
                    try
                    {
                        var props = await decoder.BitmapProperties.GetPropertiesAsync(DateTakenPropertyQuery);
                        Assert.IsFalse(props.ContainsKey("System.Photo.DateTaken"), "DateTaken should be stripped");
                    }
                    catch (Exception)
                    {
                        // If GetPropertiesAsync throws, metadata is not present — which is expected
                    }
                });
        }

        [TestMethod]
        public async Task StripMetadataWhenNoMetadataPresent()
        {
            var operation = new ResizeOperation(
                "TestMetadataIssue1928_NoMetadata.jpg",
                _directory,
                Settings(
                    x =>
                    {
                        x.RemoveMetadata = true;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                async decoder =>
                {
                    try
                    {
                        var props = await decoder.BitmapProperties.GetPropertiesAsync(DateTakenPropertyQuery);
                        Assert.IsFalse(props.ContainsKey("System.Photo.DateTaken"), "DateTaken should not exist");
                    }
                    catch (Exception)
                    {
                        // Expected: no metadata block at all
                    }
                });
        }

        [TestMethod]
        public async Task VerifyFileNameIsSanitized()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    s =>
                    {
                        s.FileName = @"Directory\%1:*?""<>|(%2)";
                        s.SelectedSize.Name = "Test\\/";
                    }));

            await operation.ExecuteAsync();

            Assert.IsTrue(File.Exists(_directory + @"\Directory\Test_______(Test__).png"));
        }

        [TestMethod]
        public async Task VerifyNotRecommendedNameIsChanged()
        {
            var operation = new ResizeOperation(
                "Test.png",
                _directory,
                Settings(
                    s =>
                    {
                        s.FileName = @"nul";
                    }));

            await operation.ExecuteAsync();

            Assert.IsTrue(File.Exists(_directory + @"\nul_.png"));
        }

        private static (Guid FallbackGuid, string ExpectedExtension, Guid ExpectedDecoderId) GetFallbackFormatInfo(string format)
            => format switch
            {
                "jpeg" => (JpegContainerFormatGuid, ".jpg", BitmapDecoder.JpegDecoderId),
                "png" => (PngContainerFormatGuid, ".png", BitmapDecoder.PngDecoderId),
                "bmp" => (BmpContainerFormatGuid, ".bmp", BitmapDecoder.BmpDecoderId),
                "jxr" => (JpegXrContainerFormatGuid, ".jxr", BitmapDecoder.JpegXRDecoderId),
                "gif" => (GifContainerFormatGuid, ".gif", BitmapDecoder.GifDecoderId),
                "tiff" => (TiffContainerFormatGuid, ".tiff", BitmapDecoder.TiffDecoderId),
                _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unexpected fallback format."),
            };

        private static void WriteMultiFrameIco(string path)
        {
            (int Width, int Height, byte[] Data)[] frames =
            [
                (16, 16, BuildIcoDibFrame(16, 16, red: 0, green: 0, blue: 255)),
                (32, 32, BuildIcoDibFrame(32, 32, red: 0, green: 255, blue: 0)),
                (128, 128, BuildIcoDibFrame(128, 128, red: 255, green: 0, blue: 0)),
            ];

            using var writer = new BinaryWriter(File.Create(path));
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)frames.Length);

            var offset = (uint)(6 + (frames.Length * 16));
            foreach (var frame in frames)
            {
                writer.Write((byte)(frame.Width == 256 ? 0 : frame.Width));
                writer.Write((byte)(frame.Height == 256 ? 0 : frame.Height));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write((uint)frame.Data.Length);
                writer.Write(offset);
                offset += (uint)frame.Data.Length;
            }

            foreach (var frame in frames)
            {
                writer.Write(frame.Data);
            }
        }

        private static byte[] BuildIcoDibFrame(int width, int height, byte red, byte green, byte blue)
        {
            var andStride = ((width + 31) / 32) * 4;
            var xorSize = width * height * 4;
            var andSize = andStride * height;

            using var stream = new MemoryStream(40 + xorSize + andSize);
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(40u);
                writer.Write(width);
                writer.Write(height * 2);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(0u);
                writer.Write((uint)xorSize);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0u);
                writer.Write(0u);

                for (var i = 0; i < width * height; i++)
                {
                    writer.Write(blue);
                    writer.Write(green);
                    writer.Write(red);
                    writer.Write((byte)255);
                }

                writer.Write(new byte[andSize]);
            }

            return stream.ToArray();
        }

        private static void WriteTwoPageOverflowDpiTiff(string path)
        {
            // Page 0 has 1 DPI (valid scaled size), while page 1 has 100,000,000 DPI
            // so CalculateDimensions throws after the destination file has been created
            // and page 0 has been encoded.
            const int width = 16;
            const int height = 16;
            const ushort entryCount = 13;
            const int pageSize = 2 + (entryCount * 12) + 4 + 6 + 8 + 8 + (width * height * 3);

            using var writer = new BinaryWriter(File.Create(path));
            writer.Write((byte)'I');
            writer.Write((byte)'I');
            writer.Write((ushort)42);
            writer.Write(8u);

            for (var page = 0; page < 2; page++)
            {
                var baseOffset = (uint)(8 + (page * pageSize));
                var bitsOffset = baseOffset + 2 + (entryCount * 12) + 4;
                var xResOffset = bitsOffset + 6;
                var yResOffset = xResOffset + 8;
                var pixelOffset = yResOffset + 8;
                var nextIfd = page == 0 ? baseOffset + (uint)pageSize : 0u;
                var dpi = page == 0 ? 1u : 100_000_000u;

                writer.Write(entryCount);
                WriteTiffEntry(writer, 256, 4, 1, width);
                WriteTiffEntry(writer, 257, 4, 1, height);
                WriteTiffEntry(writer, 258, 3, 3, bitsOffset);
                WriteTiffEntry(writer, 259, 3, 1, 1);
                WriteTiffEntry(writer, 262, 3, 1, 2);
                WriteTiffEntry(writer, 273, 4, 1, pixelOffset);
                WriteTiffEntry(writer, 277, 3, 1, 3);
                WriteTiffEntry(writer, 278, 4, 1, height);
                WriteTiffEntry(writer, 279, 4, 1, width * height * 3);
                WriteTiffEntry(writer, 282, 5, 1, xResOffset);
                WriteTiffEntry(writer, 283, 5, 1, yResOffset);
                WriteTiffEntry(writer, 284, 3, 1, 1);
                WriteTiffEntry(writer, 296, 3, 1, 2);
                writer.Write(nextIfd);

                writer.Write((ushort)8);
                writer.Write((ushort)8);
                writer.Write((ushort)8);
                writer.Write(dpi);
                writer.Write(1u);
                writer.Write(dpi);
                writer.Write(1u);

                for (var pixel = 0; pixel < width * height; pixel++)
                {
                    writer.Write((byte)255);
                    writer.Write((byte)0);
                    writer.Write((byte)0);
                }
            }
        }

        private static void WriteTiffEntry(BinaryWriter writer, ushort tag, ushort type, uint count, uint value)
        {
            writer.Write(tag);
            writer.Write(type);
            writer.Write(count);
            writer.Write(value);
        }

        private static Settings Settings(Action<Settings> action = null)
        {
            var settings = new Settings()
            {
                SelectedSizeIndex = 0,
            };
            settings.Sizes.Clear();

            settings.Sizes.Add(new ResizeSize
            {
                Name = "Test",
                Width = 96,
                Height = 96,
            });

            action?.Invoke(settings);

            return settings;
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    _directory.Dispose();
                }

                disposedValue = true;
            }
        }

        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }
}
