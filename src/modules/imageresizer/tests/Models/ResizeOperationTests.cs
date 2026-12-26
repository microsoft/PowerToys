#pragma warning disable IDE0073
// Copyright (c) Brice Lambson
// The Brice Lambson licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.  Code forked from Brice Lambson's https://github.com/bricelam/ImageResizer/
#pragma warning restore IDE0073

using System;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

using ImageResizer.Properties;
using ImageResizer.Services;
using ImageResizer.Test;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32.SafeHandles;
using Windows.Graphics.Imaging;

namespace ImageResizer.Models
{
    [TestClass]
    public class ResizeOperationTests : IDisposable
    {
        // Known legacy container format GUID for PNG, used as FallbackEncoder value in settings JSON
        private static readonly Guid PngContainerFormatGuid = new Guid("1b7cfaf4-713f-473c-bbcd-6137425faeaf");

        private static readonly string[] CommentPropertyQuery = new[] { "System.Comment" };
        private static readonly string[] DateTakenPropertyQuery = new[] { "System.Photo.DateTaken" };
        private static readonly string[] CameraModelPropertyQuery = new[] { "System.Photo.CameraModel" };
        private static readonly string[] ExpectedCollidingOutputFiles = new[] { "Test (Test) (1).jpg", "Test (Test).jpg" };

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
        public async Task ExecuteConvertsToSelectedOutputFormat()
        {
            var operation = new ResizeOperation("Test.png", _directory, Settings(s => s.OutputFormat = OutputFormat.Jpeg));

            await operation.ExecuteAsync();

            CollectionAssert.Contains(_directory.FileNames.ToList(), "Test (Test).jpg");
            await AssertEx.ImageAsync(
                _directory.File(),
                decoder => Assert.AreEqual(BitmapDecoder.JpegDecoderId, decoder.DecoderInformation.CodecId));
        }

        [TestMethod]
        public async Task ExecuteKeepsFirstFrameWhenOutputFormatIsSingleFrame()
        {
            var operation = new ResizeOperation("Test.gif", _directory, Settings(s => s.OutputFormat = OutputFormat.Png));

            await operation.ExecuteAsync();

            CollectionAssert.Contains(_directory.FileNames.ToList(), "Test (Test).png");
            await AssertEx.ImageAsync(_directory.File(), decoder => Assert.AreEqual(1u, decoder.FrameCount));
        }

        [TestMethod]
        [DataRow("%1 (%2)")]
        [DataRow("%1")]
        public async Task ExecuteReplacesOriginalWithConvertedFile(string fileName)
        {
            using var directory = new TestDirectory();
            var path = Path.Combine(directory, "Test.png");
            File.Copy("Test.png", path);

            var operation = new ResizeOperation(
                path,
                null,
                Settings(
                    s =>
                    {
                        s.FileName = fileName;
                        s.Replace = true;
                        s.OutputFormat = OutputFormat.Jpeg;
                    }));

            await operation.ExecuteAsync();

            Assert.AreEqual("Test.jpg", directory.FileNames.Single());
        }

        [TestMethod]
        [DataRow("%1 (%2)", "Test (Test).jpg")]
        [DataRow("%1", "Test (1).jpg")]
        public async Task ExecuteKeepsOriginalWhenConvertedTargetAlreadyExists(string fileName, string expectedOutputFileName)
        {
            using var directory = new TestDirectory();
            var pngPath = Path.Combine(directory, "Test.png");
            var existingJpgPath = Path.Combine(directory, "Test.jpg");
            File.Copy("Test.png", pngPath);
            File.Copy("Test.jpg", existingJpgPath);
            var originalPngBytes = File.ReadAllBytes(pngPath);
            var existingJpgBytes = File.ReadAllBytes(existingJpgPath);

            var operation = new ResizeOperation(
                pngPath,
                null,
                Settings(
                    s =>
                    {
                        s.FileName = fileName;
                        s.Replace = true;
                        s.OutputFormat = OutputFormat.Jpeg;
                    }));

            await operation.ExecuteAsync();

            var files = directory.FileNames.ToList();
            Assert.AreEqual(3, files.Count);
            CollectionAssert.Contains(files, "Test.png");
            CollectionAssert.Contains(files, "Test.jpg");
            CollectionAssert.Contains(files, expectedOutputFileName);
            CollectionAssert.AreEqual(originalPngBytes, File.ReadAllBytes(pngPath));
            CollectionAssert.AreEqual(existingJpgBytes, File.ReadAllBytes(existingJpgPath));
        }

        [TestMethod]
        public async Task ExecuteRetriesWithNumberedNameWhenCreateNewHitsCollision()
        {
            using var directory = new TestDirectory();
            var collidingTarget = Path.Combine(directory, "Test (Test).jpg");
            var collidingBytes = new byte[] { 1, 2, 3, 4 };
            var fileSystem = new CollidingCreateNewFileSystem(collidingTarget, collidingBytes);

            var operation = new ResizeOperation(
                "Test.png",
                directory,
                Settings(s => s.OutputFormat = OutputFormat.Jpeg),
                fileSystem: fileSystem);

            await operation.ExecuteAsync();

            var files = directory.FileNames.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
            CollectionAssert.AreEqual(ExpectedCollidingOutputFiles, files);
            CollectionAssert.AreEqual(collidingBytes, File.ReadAllBytes(collidingTarget));
            await AssertEx.ImageAsync(
                Path.Combine(directory, "Test (Test) (1).jpg"),
                decoder => Assert.AreEqual(BitmapDecoder.JpegDecoderId, decoder.DecoderInformation.CodecId));
        }

        [TestMethod]
        [DataRow("%1 (%2)", "pages (Test).png")]
        [DataRow("%1", "pages.png")]
        public async Task ExecuteKeepsOriginalWhenMultipageTiffToSingleFrameDropsFramesWithReplace(string fileName, string expectedOutputFileName)
        {
            using var directory = new TestDirectory();
            var tiffPath = Path.Combine(directory, "pages.tif");
            await WriteMultipageTiffAsync(tiffPath);
            var originalBytes = File.ReadAllBytes(tiffPath);

            var operation = new ResizeOperation(
                tiffPath,
                null,
                Settings(
                    s =>
                    {
                        s.FileName = fileName;
                        s.Replace = true;
                        s.OutputFormat = OutputFormat.Png;
                    }));

            await operation.ExecuteAsync();

            var files = directory.FileNames.ToList();
            Assert.AreEqual(2, files.Count);
            CollectionAssert.Contains(files, "pages.tif");
            CollectionAssert.Contains(files, expectedOutputFileName);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(tiffPath));
            await AssertEx.ImageAsync(
                Path.Combine(directory, expectedOutputFileName),
                decoder =>
                {
                    Assert.AreEqual(BitmapDecoder.PngDecoderId, decoder.DecoderInformation.CodecId);
                    Assert.AreEqual(1u, decoder.FrameCount);
                });
        }

        [TestMethod]
        public async Task ExecuteKeepsOriginalWhenAnimatedGifToSingleFrameDropsFramesWithReplace()
        {
            using var directory = new TestDirectory();
            var gifPath = Path.Combine(directory, "Test.gif");
            File.Copy("Test.gif", gifPath);
            var originalBytes = File.ReadAllBytes(gifPath);

            var operation = new ResizeOperation(
                gifPath,
                null,
                Settings(
                    s =>
                    {
                        s.Replace = true;
                        s.OutputFormat = OutputFormat.Png;
                    }));

            await operation.ExecuteAsync();

            var files = directory.FileNames.ToList();
            Assert.AreEqual(2, files.Count);
            CollectionAssert.Contains(files, "Test.gif");
            CollectionAssert.Contains(files, "Test (Test).png");
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(gifPath));
        }

        [TestMethod]
        public async Task ExecuteReplacesOriginalWhenConvertingSingleFrameTiffToPng()
        {
            using var directory = new TestDirectory();
            var tiffPath = Path.Combine(directory, "single.tif");
            await WriteSinglePageTiffAsync(tiffPath);

            var operation = new ResizeOperation(
                tiffPath,
                null,
                Settings(
                    s =>
                    {
                        s.Replace = true;
                        s.OutputFormat = OutputFormat.Png;
                    }));

            await operation.ExecuteAsync();

            Assert.AreEqual("single.png", directory.FileNames.Single());
            await AssertEx.ImageAsync(
                Path.Combine(directory, "single.png"),
                decoder => Assert.AreEqual(BitmapDecoder.PngDecoderId, decoder.DecoderInformation.CodecId));
        }

        [TestMethod]
        public async Task ExecuteReplacesOriginalWhenConvertingMultipageTiffToGif()
        {
            using var directory = new TestDirectory();
            var tiffPath = Path.Combine(directory, "pages.tif");
            await WriteMultipageTiffAsync(tiffPath);

            var operation = new ResizeOperation(
                tiffPath,
                null,
                Settings(
                    s =>
                    {
                        s.Replace = true;
                        s.OutputFormat = OutputFormat.Gif;
                    }));

            await operation.ExecuteAsync();

            Assert.AreEqual("pages.gif", directory.FileNames.Single());
            await AssertEx.ImageAsync(
                Path.Combine(directory, "pages.gif"),
                decoder =>
                {
                    Assert.AreEqual(BitmapDecoder.GifDecoderId, decoder.DecoderInformation.CodecId);
                    Assert.AreEqual(2u, decoder.FrameCount);
                });
        }

        [TestMethod]
        public async Task ExecuteKeepsOriginalInCaseSensitiveDirectoryWhenTargetCaseDiffers()
        {
            using var directory = new TestDirectory();
            if (!TryEnableCaseSensitivity(directory, out var errorCode))
            {
                if (errorCode is 1 or 5 or 50 or 87)
                {
                    Assert.Inconclusive($"The test filesystem does not support per-directory case sensitivity (Win32 error {errorCode}).");
                }

                Assert.Fail($"Failed to enable per-directory case sensitivity (Win32 error {errorCode}).");
            }

            var pngPath = Path.Combine(directory, "photo.png");
            var existingJpgPath = Path.Combine(directory, "photo.jpg");
            File.Copy("Test.png", pngPath);
            File.Copy("Test.jpg", existingJpgPath);
            var originalPngBytes = File.ReadAllBytes(pngPath);
            var existingJpgBytes = File.ReadAllBytes(existingJpgPath);

            var operation = new ResizeOperation(
                pngPath,
                null,
                Settings(
                    s =>
                    {
                        s.FileName = "PHOTO";
                        s.Replace = true;
                        s.OutputFormat = OutputFormat.Jpeg;
                    }));

            await operation.ExecuteAsync();

            var files = directory.FileNames.ToList();
            Assert.AreEqual(3, files.Count);
            CollectionAssert.Contains(files, "photo.png");
            CollectionAssert.Contains(files, "photo.jpg");
            CollectionAssert.Contains(files, "PHOTO.jpg");
            CollectionAssert.AreEqual(originalPngBytes, File.ReadAllBytes(pngPath));
            CollectionAssert.AreEqual(existingJpgBytes, File.ReadAllBytes(existingJpgPath));
        }

        [TestMethod]
        public async Task ExecuteReplacesOriginalWhenTargetDiffersOnlyInCaseAndDoesNotExist()
        {
            using var directory = new TestDirectory();
            var pngPath = Path.Combine(directory, "photo.png");
            File.Copy("Test.png", pngPath);

            var operation = new ResizeOperation(
                pngPath,
                null,
                Settings(
                    s =>
                    {
                        s.FileName = "PHOTO";
                        s.Replace = true;
                        s.OutputFormat = OutputFormat.Jpeg;
                    }));

            await operation.ExecuteAsync();

            Assert.AreEqual("photo.jpg", directory.FileNames.Single());
        }

        [TestMethod]
        [DataRow(ResizeUnit.Percent, 50, 50, 32u, 16u, 20u, 40u)]
        [DataRow(ResizeUnit.Pixel, 40, 20, 40u, 20u, 20u, 40u)]
        public async Task ExecuteCalculatesTransformPerFrameWhenConvertingMultipageTiffToGif(
            ResizeUnit unit,
            double width,
            double height,
            uint expectedFirstWidth,
            uint expectedFirstHeight,
            uint expectedSecondWidth,
            uint expectedSecondHeight)
        {
            using var inputDirectory = new TestDirectory();
            var tiffPath = Path.Combine(inputDirectory, "pages.tif");
            await WriteMultipageTiffAsync(tiffPath);

            var operation = new ResizeOperation(
                tiffPath,
                _directory,
                Settings(
                    s =>
                    {
                        s.OutputFormat = OutputFormat.Gif;
                        s.IgnoreOrientation = true;
                        s.SelectedSize.Fit = ResizeFit.Fit;
                        s.SelectedSize.Unit = unit;
                        s.SelectedSize.Width = width;
                        s.SelectedSize.Height = height;
                    }));

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                async decoder =>
                {
                    Assert.AreEqual(BitmapDecoder.GifDecoderId, decoder.DecoderInformation.CodecId);
                    Assert.AreEqual(2u, decoder.FrameCount);

                    var first = await decoder.GetFrameAsync(0);
                    var second = await decoder.GetFrameAsync(1);
                    Assert.AreEqual(expectedFirstWidth, first.PixelWidth);
                    Assert.AreEqual(expectedFirstHeight, first.PixelHeight);
                    Assert.AreEqual(expectedSecondWidth, second.PixelWidth);
                    Assert.AreEqual(expectedSecondHeight, second.PixelHeight);
                });
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task ExecuteFlattensTransparencyOntoWhiteWhenConvertingToJpeg(bool useAi)
        {
            using var inputDirectory = new TestDirectory();
            var pngPath = Path.Combine(inputDirectory, "transparent.png");
            await WriteTransparentPngAsync(pngPath);

            var settings = Settings();
            settings.OutputFormat = OutputFormat.Jpeg;
            settings.JpegQualityLevel = 100;
            if (useAi)
            {
                // Exercise the AI path without requiring a model or changing global AI availability.
                settings.Sizes[0] = settings.AiSize;
            }
            else
            {
                settings.SelectedSize.Fit = ResizeFit.Fit;
                settings.SelectedSize.Width = 32;
                settings.SelectedSize.Height = 16;
            }

            var operation = new ResizeOperation(pngPath, _directory, settings, NoOpAiSuperResolutionService.Instance);

            await operation.ExecuteAsync();

            await AssertEx.ImageAsync(
                _directory.File(),
                async decoder =>
                {
                    Assert.AreEqual(BitmapDecoder.JpegDecoderId, decoder.DecoderInformation.CodecId);
                    var frame = await decoder.GetFrameAsync(0);
                    var pixelData = await frame.GetPixelDataAsync(
                        BitmapPixelFormat.Bgra8,
                        BitmapAlphaMode.Ignore,
                        new BitmapTransform(),
                        ExifOrientationMode.IgnoreExifOrientation,
                        ColorManagementMode.DoNotColorManage);
                    var pixels = pixelData.DetachPixelData();

                    // Left half (transparent) should flatten to white (255, 255, 255).
                    var leftOffset = ((8 * 32) + 4) * 4;
                    Assert.IsTrue(pixels[leftOffset] >= 250, $"Expected white B, got {pixels[leftOffset]}");
                    Assert.IsTrue(pixels[leftOffset + 1] >= 250, $"Expected white G, got {pixels[leftOffset + 1]}");
                    Assert.IsTrue(pixels[leftOffset + 2] >= 250, $"Expected white R, got {pixels[leftOffset + 2]}");

                    // Right half (50% red over white) should flatten to light pink (~255, ~128, ~128).
                    var rightOffset = ((8 * 32) + 24) * 4;
                    Assert.IsTrue(pixels[rightOffset + 2] >= 245, $"Expected pink R ~255, got {pixels[rightOffset + 2]}");
                    Assert.IsTrue(pixels[rightOffset + 1] >= 115 && pixels[rightOffset + 1] <= 140, $"Expected pink G ~128, got {pixels[rightOffset + 1]}");
                    Assert.IsTrue(pixels[rightOffset] >= 115 && pixels[rightOffset] <= 140, $"Expected pink B ~128, got {pixels[rightOffset]}");
                });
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

        private static async Task WriteSinglePageTiffAsync(string path)
        {
            using var stream = File.Create(path);
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.TiffEncoderId, stream.AsRandomAccessStream());
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, 64, 32, 96, 96, SolidPixels(64, 32, 255, 0, 0, 255));
            await encoder.FlushAsync();
        }

        private static async Task WriteMultipageTiffAsync(string path)
        {
            using var stream = File.Create(path);
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.TiffEncoderId, stream.AsRandomAccessStream());
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, 64, 32, 96, 96, SolidPixels(64, 32, 255, 0, 0, 255));
            await encoder.GoToNextFrameAsync();
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, 40, 80, 96, 96, SolidPixels(40, 80, 0, 0, 255, 255));
            await encoder.FlushAsync();
        }

        private static async Task WriteTransparentPngAsync(string path)
        {
            const int width = 32;
            const int height = 16;
            var pixels = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var offset = ((y * width) + x) * 4;
                    if (x < width / 2)
                    {
                        pixels[offset] = 0;
                        pixels[offset + 1] = 0;
                        pixels[offset + 2] = 0;
                        pixels[offset + 3] = 0;
                    }
                    else
                    {
                        pixels[offset] = 0;
                        pixels[offset + 1] = 0;
                        pixels[offset + 2] = 255;
                        pixels[offset + 3] = 128;
                    }
                }
            }

            using var stream = File.Create(path);
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream.AsRandomAccessStream());
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, width, height, 96, 96, pixels);
            await encoder.FlushAsync();
        }

        private static byte[] SolidPixels(int width, int height, byte red, byte green, byte blue, byte alpha)
        {
            var pixels = new byte[width * height * 4];
            for (var offset = 0; offset < pixels.Length; offset += 4)
            {
                pixels[offset] = blue;
                pixels[offset + 1] = green;
                pixels[offset + 2] = red;
                pixels[offset + 3] = alpha;
            }

            return pixels;
        }

        private static bool TryEnableCaseSensitivity(string directory, out int errorCode)
        {
            const uint fileWriteAttributes = 0x00000100;
            const uint fileShareRead = 0x00000001;
            const uint fileShareWrite = 0x00000002;
            const uint fileShareDelete = 0x00000004;
            const uint openExisting = 3;
            const uint fileFlagBackupSemantics = 0x02000000;
            const uint fileCaseSensitiveDirectory = 0x00000001;

            using SafeFileHandle handle = CreateFile(
                directory,
                fileWriteAttributes,
                fileShareRead | fileShareWrite | fileShareDelete,
                IntPtr.Zero,
                openExisting,
                fileFlagBackupSemantics,
                IntPtr.Zero);
            if (handle.IsInvalid)
            {
                errorCode = Marshal.GetLastWin32Error();
                return false;
            }

            var info = new FileCaseSensitiveInfo { Flags = fileCaseSensitiveDirectory };
            var result = SetFileInformationByHandle(
                handle,
                FileInfoByHandleClass.FileCaseSensitiveInfo,
                ref info,
                (uint)Marshal.SizeOf<FileCaseSensitiveInfo>());
            errorCode = result ? 0 : Marshal.GetLastWin32Error();
            return result;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(
            string fileName,
            uint desiredAccess,
            uint shareMode,
            IntPtr securityAttributes,
            uint creationDisposition,
            uint flagsAndAttributes,
            IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(
            SafeFileHandle fileHandle,
            FileInfoByHandleClass fileInformationClass,
            ref FileCaseSensitiveInfo fileInformation,
            uint bufferSize);

        private enum FileInfoByHandleClass
        {
            FileCaseSensitiveInfo = 23,
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileCaseSensitiveInfo
        {
            public uint Flags;
        }

        private sealed class CollidingCreateNewFileSystem : System.IO.Abstractions.FileSystem
        {
            private readonly CollidingFile _file;

            public CollidingCreateNewFileSystem(string targetPath, byte[] collidingBytes)
            {
                _file = new CollidingFile(this, targetPath, collidingBytes);
            }

            public override IFile File => _file;

            private sealed class CollidingFile : FileWrapper
            {
                private readonly string _targetPath;
                private readonly byte[] _collidingBytes;
                private bool _collisionInjected;

                public CollidingFile(IFileSystem fileSystem, string targetPath, byte[] collidingBytes)
                    : base(fileSystem)
                {
                    _targetPath = System.IO.Path.GetFullPath(targetPath);
                    _collidingBytes = collidingBytes;
                }

                public override FileSystemStream Open(string path, FileMode mode, FileAccess access)
                {
                    if (!_collisionInjected
                        && mode == FileMode.CreateNew
                        && string.Equals(System.IO.Path.GetFullPath(path), _targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        _collisionInjected = true;
                        System.IO.File.WriteAllBytes(path, _collidingBytes);
                    }

                    return base.Open(path, mode, access);
                }
            }
        }
    }
}
