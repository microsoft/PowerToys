// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using ImageResizer.Models;
using ImageResizer.Properties;
using ImageResizer.Utilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Graphics.Imaging;

namespace ImageResizer.Cli
{
    [TestClass]
    public class ImageResizerCliExecutorTests
    {
        [TestMethod]
        public void GetShrinkOnlyPercentWarning_ReturnsWarningForEffectivePercentSize()
        {
            var settings = SettingsWithSize(ResizeUnit.Percent);
            settings.ShrinkOnly = true;

            var warning = ImageResizerCliExecutor.GetShrinkOnlyPercentWarning(settings);

            Assert.AreEqual(Resources.CLI_WarningShrinkOnlyPercent, warning);
        }

        [TestMethod]
        public void GetShrinkOnlyPercentWarning_ReturnsNullForPixelSize()
        {
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            settings.ShrinkOnly = true;

            var warning = ImageResizerCliExecutor.GetShrinkOnlyPercentWarning(settings);

            Assert.IsNull(warning);
        }

        [TestMethod]
        public void GetShrinkOnlyPercentWarning_ReturnsNullWhenShrinkOnlyIsDisabled()
        {
            var settings = SettingsWithSize(ResizeUnit.Percent);
            settings.ShrinkOnly = false;

            var warning = ImageResizerCliExecutor.GetShrinkOnlyPercentWarning(settings);

            Assert.IsNull(warning);
        }

        [TestMethod]
        public void GetEffectiveSizeValidationError_RejectsHeightOnlyPercentFit()
        {
            var options = new CliOptions { Height = 50, Unit = ResizeUnit.Percent, Fit = ResizeFit.Fit };
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            CliSettingsApplier.Apply(options, settings);

            var error = ImageResizerCliExecutor.GetEffectiveSizeValidationError(options, settings);

            Assert.AreEqual(Resources.CLI_ErrorPercentWidthRequired, error);
        }

        [TestMethod]
        public void GetEffectiveSizeValidationError_AllowsHeightOnlyPercentStretch()
        {
            var options = new CliOptions { Height = 50, Unit = ResizeUnit.Percent, Fit = ResizeFit.Stretch };
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            CliSettingsApplier.Apply(options, settings);

            var error = ImageResizerCliExecutor.GetEffectiveSizeValidationError(options, settings);

            Assert.IsNull(error);
        }

        [TestMethod]
        public void GetEffectiveSizeValidationError_AllowsPositiveWidthPercentFit()
        {
            var options = new CliOptions { Width = 50, Unit = ResizeUnit.Percent, Fit = ResizeFit.Fit };
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            CliSettingsApplier.Apply(options, settings);

            var error = ImageResizerCliExecutor.GetEffectiveSizeValidationError(options, settings);

            Assert.IsNull(error);
        }

        [TestMethod]
        public void GetSizeIndexValidationError_RejectsOutOfRangePreset()
        {
            var options = new CliOptions { SizeIndex = 999 };
            var settings = SettingsWithSize(ResizeUnit.Pixel);

            var error = ImageResizerCliExecutor.GetSizeIndexValidationError(options, settings);

            StringAssert.Contains(error, "999");
        }

        [TestMethod]
        public void GetSizeIndexValidationError_AllowsExistingPreset()
        {
            var options = new CliOptions { SizeIndex = 0 };
            var settings = SettingsWithSize(ResizeUnit.Pixel);

            var error = ImageResizerCliExecutor.GetSizeIndexValidationError(options, settings);

            Assert.IsNull(error);
        }

        [TestMethod]
        public void Run_WithOutOfRangePresetAndReplace_DoesNotModifySource()
        {
            using var directory = new TestDirectory();
            var testDirectory = Path.GetDirectoryName(typeof(ImageResizerCliExecutorTests).Assembly.Location);
            var source = Path.Combine(directory, "source.png");
            File.Copy(Path.Combine(testDirectory, "Test.png"), source);
            var hashBefore = File.ReadAllBytes(source);

            var exitCode = new ImageResizerCliExecutor().Run(["--size", "999", "--replace", source]);

            Assert.AreEqual(1, exitCode);
            CollectionAssert.AreEqual(hashBefore, File.ReadAllBytes(source));
            Assert.AreEqual(1, directory.FileNames.Count());
        }

        [TestMethod]
        [DataRow("--unit", "99", false)]
        [DataRow("--unit", "99", true)]
        [DataRow("--fit", "99", false)]
        [DataRow("--fit", "99", true)]
        [DataRow("-u", "-1", false)]
        [DataRow("-u", "-1", true)]
        [DataRow("-f", "-1", false)]
        [DataRow("-f", "-1", true)]
        [DataRow("--unit", "2147483648", false)]
        [DataRow("--unit", "2147483648", true)]
        [DataRow("--fit", "2147483648", false)]
        [DataRow("--fit", "2147483648", true)]
        public void Run_WithInvalidEnum_DoesNotCreateOutputOrModifySource(string option, string value, bool replace)
        {
            using var directory = new TestDirectory();
            var testDirectory = Path.GetDirectoryName(typeof(ImageResizerCliExecutorTests).Assembly.Location);
            var source = Path.Combine(directory, "source.png");
            File.Copy(Path.Combine(testDirectory, "Test.png"), source);
            var bytesBefore = File.ReadAllBytes(source);
            var executor = new ImageResizerCliExecutor();
            string[] arguments = replace
                ? [option, value, "--width", "1", "--height", "1", "--destination", directory, "--filename", "result", "--replace", source]
                : [option, value, "--width", "1", "--height", "1", "--destination", directory, "--filename", "result", source];

            var exitCode = executor.Run(arguments);

            Assert.AreEqual(1, exitCode);
            Assert.AreEqual("error", executor.CommandName);
            CollectionAssert.AreEqual(bytesBefore, File.ReadAllBytes(source));
            Assert.AreEqual(1, directory.FileNames.Count());
        }

        [TestMethod]
        [DataRow("--replace=false", null)]
        [DataRow("--replace", "false")]
        [DataRow("-r=false", null)]
        [DataRow("-r", "false")]
        public void Run_WithReplaceFalse_OverridesSettingsReplaceTrueAndWritesToDestination(string option, string value)
        {
            using var sourceDirectory = new TestDirectory();
            using var outputDirectory = new TestDirectory();
            var testDirectory = Path.GetDirectoryName(typeof(ImageResizerCliExecutorTests).Assembly.Location);
            var source = Path.Combine(sourceDirectory, "source.png");
            File.Copy(Path.Combine(testDirectory, "Test.png"), source);
            var bytesBefore = File.ReadAllBytes(source);
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            settings.Replace = true;
            var executor = new ImageResizerCliExecutor(settings);
            string[] arguments = value == null
                ? [option, "--width", "50", "--height", "50", "-d", outputDirectory, source]
                : [option, value, "--width", "50", "--height", "50", "-d", outputDirectory, source];

            var exitCode = executor.Run(arguments);

            Assert.AreEqual(0, exitCode);
            Assert.AreEqual("resize", executor.CommandName);
            Assert.IsFalse(settings.Replace);
            CollectionAssert.AreEqual(bytesBefore, File.ReadAllBytes(source));
            Assert.AreEqual(1, outputDirectory.FileNames.Count());
        }

        [TestMethod]
        [DataRow("--replace=maybe")]
        [DataRow("--replace:maybe")]
        [DataRow("--replace=")]
        [DataRow("-r=maybe")]
        [DataRow("-?r=maybe")]
        [DataRow("--shrink-only=maybe")]
        [DataRow("--ignore-orientation=maybe")]
        [DataRow("--remove-metadata=maybe")]
        [DataRow("--keep-date-modified=maybe")]
        [DataRow("--progress-lines=maybe")]
        public void Run_WithInvalidBooleanValue_DoesNotCreateOutputOrModifySource(string invalidArgument)
        {
            using var sourceDirectory = new TestDirectory();
            using var outputDirectory = new TestDirectory();
            var testDirectory = Path.GetDirectoryName(typeof(ImageResizerCliExecutorTests).Assembly.Location);
            var source = Path.Combine(sourceDirectory, "source.png");
            File.Copy(Path.Combine(testDirectory, "Test.png"), source);
            var bytesBefore = File.ReadAllBytes(source);
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            settings.Replace = true;
            var executor = new ImageResizerCliExecutor(settings);

            var exitCode = executor.Run([invalidArgument, "--width", "50", "--height", "50", "-d", outputDirectory, source]);

            Assert.AreEqual(1, exitCode);
            Assert.AreEqual("error", executor.CommandName);
            CollectionAssert.AreEqual(bytesBefore, File.ReadAllBytes(source));
            Assert.AreEqual(0, outputDirectory.FileNames.Count());
        }

        [TestMethod]
        [DataRow("-d", "--replace=maybe", "-d")]
        [DataRow("--filename", "--replace=maybe", "--filename=ok")]
        [DataRow("--filename=", "--replace=maybe", "--filename=ok")]
        [DataRow("-rd", "-r=maybe", "-d")]
        public void Run_WithInvalidBooleanAfterNonBooleanOption_DoesNotOverwriteSource(
            string firstOption,
            string invalidBoolean,
            string secondOption)
        {
            using var sourceDirectory = new TestDirectory();
            using var outputDirectory = new TestDirectory();
            var testDirectory = Path.GetDirectoryName(typeof(ImageResizerCliExecutorTests).Assembly.Location);
            var source = Path.Combine(sourceDirectory, "source.png");
            File.Copy(Path.Combine(testDirectory, "Test.png"), source);
            var bytesBefore = File.ReadAllBytes(source);
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            settings.Replace = false;
            var executor = new ImageResizerCliExecutor(settings);
            string[] arguments = secondOption == "-d"
                ? [firstOption, invalidBoolean, secondOption, outputDirectory, source]
                : [firstOption, invalidBoolean, secondOption, "-d", outputDirectory, source];

            var exitCode = executor.Run(arguments);

            Assert.AreEqual(1, exitCode);
            Assert.AreEqual("error", executor.CommandName);
            CollectionAssert.AreEqual(bytesBefore, File.ReadAllBytes(source));
            Assert.AreEqual(0, outputDirectory.FileNames.Count());
        }

        [TestMethod]
        [DataRow("--filename", "-d", "-rphoto.jpg")]
        [DataRow("--filename", "-d", "-?r=maybe")]
        [DataRow("--filename", "-=--", "--replace=maybe")]
        public void Run_WithGreedyOptionConsumingAliasOrDashSeparatorBeforeInvalidReplace_DoesNotOverwriteSource(
            string firstOption,
            string consumedValue,
            string invalidReplaceToken)
        {
            using var sourceDirectory = new TestDirectory();
            using var outputDirectory = new TestDirectory();
            var testDirectory = Path.GetDirectoryName(typeof(ImageResizerCliExecutorTests).Assembly.Location);
            var source = Path.Combine(sourceDirectory, "source.png");
            File.Copy(Path.Combine(testDirectory, "Test.png"), source);
            var bytesBefore = File.ReadAllBytes(source);
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            settings.Replace = false;
            var executor = new ImageResizerCliExecutor(settings);

            var exitCode = executor.Run([firstOption, consumedValue, invalidReplaceToken, "--width", "50", "--height", "50", "-d", outputDirectory, source]);

            Assert.AreEqual(1, exitCode);
            Assert.AreEqual("error", executor.CommandName);
            CollectionAssert.AreEqual(bytesBefore, File.ReadAllBytes(source));
            Assert.AreEqual(0, outputDirectory.FileNames.Count());
        }

        [TestMethod]
        public void Run_WithExplicitFalseHelpShowConfigAndProgressLines_ResizesNormally()
        {
            using var sourceDirectory = new TestDirectory();
            using var outputDirectory = new TestDirectory();
            var testDirectory = Path.GetDirectoryName(typeof(ImageResizerCliExecutorTests).Assembly.Location);
            var source = Path.Combine(sourceDirectory, "source.png");
            File.Copy(Path.Combine(testDirectory, "Test.png"), source);
            var bytesBefore = File.ReadAllBytes(source);
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            var executor = new ImageResizerCliExecutor(settings);

            string[] arguments =
            [
                "--help=false",
                "--show-config=false",
                "--progress-lines=false",
                "--width",
                "50",
                "--height",
                "50",
                "-d",
                outputDirectory,
                source,
            ];

            var exitCode = executor.Run(arguments);

            Assert.AreEqual(0, exitCode);
            Assert.AreEqual("resize", executor.CommandName);
            CollectionAssert.AreEqual(bytesBefore, File.ReadAllBytes(source));
            Assert.AreEqual(1, outputDirectory.FileNames.Count());
        }

        [TestMethod]
        [Timeout(10000)]
        public async Task Run_WithEmptyNamedPipe_ReturnsError()
        {
            var pipeName = $"ImageResizer-{Guid.NewGuid():N}";
            using var pipe = new NamedPipeServerStream(
                pipeName,
                PipeDirection.Out,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);
            var writeTask = CompleteEmptyPipeAsync(pipe);
            var executor = new ImageResizerCliExecutor();

            var exitCode = executor.Run([$@"\\.\pipe\{pipeName}"]);
            await writeTask;

            Assert.AreEqual(1, exitCode);
            Assert.AreEqual("error", executor.CommandName);
        }

        [TestMethod]
        public void Run_WithReplaceOnIco_ReportsErrorWithoutModifyingSourceOrWritingCopy()
        {
            using var directory = new TestDirectory();
            var testDirectory = Path.GetDirectoryName(typeof(ImageResizerCliExecutorTests).Assembly.Location);
            var source = Path.Combine(directory, "icon.ico");
            File.Copy(Path.Combine(testDirectory, "Test.ico"), source);
            var bytesBefore = File.ReadAllBytes(source);
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            var executor = new ImageResizerCliExecutor(settings);

            var exitCode = executor.Run(["--replace", "--width", "32", "--height", "32", source]);

            Assert.AreEqual(1, exitCode);
            Assert.AreEqual("icon.ico", directory.FileNames.Single());
            CollectionAssert.AreEqual(bytesBefore, File.ReadAllBytes(source));
        }

        [TestMethod]
        public async Task Run_WithReplaceOnMixedPngAndIco_ReplacesPngAndFailsIco()
        {
            using var directory = new TestDirectory();
            var testDirectory = Path.GetDirectoryName(typeof(ImageResizerCliExecutorTests).Assembly.Location);
            var pngSource = Path.Combine(directory, "photo.png");
            var icoSource = Path.Combine(directory, "icon.ico");
            File.Copy(Path.Combine(testDirectory, "Test.png"), pngSource);
            File.Copy(Path.Combine(testDirectory, "Test.ico"), icoSource);
            var icoBytesBefore = File.ReadAllBytes(icoSource);
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            var executor = new ImageResizerCliExecutor(settings);

            var exitCode = executor.Run(["--replace", "--width", "48", "--height", "48", "--fit", "Stretch", pngSource, icoSource]);

            Assert.AreEqual(1, exitCode);
            var fileNames = directory.FileNames.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
            Assert.AreEqual(2, fileNames.Count);
            Assert.AreEqual("icon.ico", fileNames[0]);
            Assert.AreEqual("photo.png", fileNames[1]);
            CollectionAssert.AreEqual(icoBytesBefore, File.ReadAllBytes(icoSource));

            using var stream = File.OpenRead(pngSource);
            using var winrtStream = stream.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(winrtStream);
            Assert.AreEqual(BitmapDecoder.PngDecoderId, decoder.DecoderInformation.CodecId);
            Assert.AreEqual(48u, decoder.PixelWidth);
            Assert.AreEqual(48u, decoder.PixelHeight);
        }

        [TestMethod]
        public void Run_WithReplaceOnWebp_ReportsErrorWithoutModifyingSourceOrWritingCopy()
        {
            if (!CodecHelper.IsSupportedInputExtension(".webp"))
            {
                Assert.Inconclusive("WIC WebP decoder is not installed on this machine.");
            }

            using var directory = new TestDirectory();
            var source = Path.Combine(directory, "sample.webp");
            byte[] webpBytes =
            [
                0x52, 0x49, 0x46, 0x46, 0x1A, 0x00, 0x00, 0x00,
                0x57, 0x45, 0x42, 0x50, 0x56, 0x50, 0x38, 0x4C,
                0x0D, 0x00, 0x00, 0x00, 0x2F, 0x1F, 0xC0, 0x07,
                0x00, 0x28, 0x40, 0xFF, 0x0B, 0xD0, 0xFF, 0x02,
                0x00, 0x00,
            ];
            File.WriteAllBytes(source, webpBytes);
            var settings = SettingsWithSize(ResizeUnit.Pixel);
            var executor = new ImageResizerCliExecutor(settings);

            var exitCode = executor.Run(["--replace", "--width", "16", "--height", "16", source]);

            Assert.AreEqual(1, exitCode);
            Assert.AreEqual("sample.webp", directory.FileNames.Single());
            CollectionAssert.AreEqual(webpBytes, File.ReadAllBytes(source));
        }

        private static Settings SettingsWithSize(ResizeUnit unit)
        {
            var settings = new Settings();
            settings.CustomSize.Unit = unit;
            settings.SelectedSizeIndex = settings.Sizes.Count;
            return settings;
        }

        private static async Task CompleteEmptyPipeAsync(NamedPipeServerStream pipe)
        {
            await pipe.WaitForConnectionAsync().ConfigureAwait(false);
            using var writer = new StreamWriter(pipe, Encoding.Unicode);
        }
    }
}
