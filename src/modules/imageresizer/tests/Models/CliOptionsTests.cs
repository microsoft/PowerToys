// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ImageResizer.Cli.Commands;
using ImageResizer.Models;
using ImageResizer.Properties;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ImageResizer.Tests.Models
{
    [TestClass]
    public class CliOptionsTests
    {
        private static readonly string[] _multiFileArgs = new[] { "test3.jpg", "test1.jpg", "test2.jpg" };
        private static readonly string[] _mixedOptionsArgs = new[] { "--width", "800", "test2.jpg", "--height", "600", "test1.jpg" };
        private static readonly string[] _bareBooleanFallbackFiles = ["maybe", "photo.jpg"];
        private static readonly Lazy<CompositeFormat> _invalidEnumValueFormat = new(() => CompositeFormat.Parse(Resources.CLI_ErrorInvalidEnumValue));

        [TestMethod]
        public void Parse_WithValidWidth_SetsWidth()
        {
            var args = new[] { "--width", "800", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(800.0, options.Width);
        }

        [TestMethod]
        public void Parse_WithValidHeight_SetsHeight()
        {
            var args = new[] { "--height", "600", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(600.0, options.Height);
        }

        [TestMethod]
        public void Parse_WithShortWidthAlias_WorksIdentically()
        {
            var longFormArgs = new[] { "--width", "800", "test.jpg" };
            var shortFormArgs = new[] { "-w", "800", "test.jpg" };
            var longForm = CliOptions.Parse(longFormArgs);
            var shortForm = CliOptions.Parse(shortFormArgs);

            Assert.AreEqual(longForm.Width, shortForm.Width);
        }

        [TestMethod]
        public void Parse_WithShortHeightAlias_WorksIdentically()
        {
            var longFormArgs = new[] { "--height", "600", "test.jpg" };
            var shortFormArgs = new[] { "-h", "600", "test.jpg" };
            var longForm = CliOptions.Parse(longFormArgs);
            var shortForm = CliOptions.Parse(shortFormArgs);

            Assert.AreEqual(longForm.Height, shortForm.Height);
        }

        [TestMethod]
        [DataRow("--unit", "Centimeter", ResizeUnit.Centimeter)]
        [DataRow("--unit", "Inch", ResizeUnit.Inch)]
        [DataRow("--unit", "Percent", ResizeUnit.Percent)]
        [DataRow("--unit", "Pixel", ResizeUnit.Pixel)]
        [DataRow("-u", "piXEl", ResizeUnit.Pixel)]
        [DataRow("--unit", "0", ResizeUnit.Centimeter)]
        [DataRow("--unit", "1", ResizeUnit.Inch)]
        [DataRow("--unit", "2", ResizeUnit.Percent)]
        [DataRow("--unit", "3", ResizeUnit.Pixel)]
        [DataRow("-u", "3", ResizeUnit.Pixel)]
        public void Parse_WithValidUnit_SetsUnit(string option, string value, ResizeUnit expected)
        {
            var options = CliOptions.ParseForCli([option, value, "test.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(expected, options.Unit);
        }

        [TestMethod]
        [DataRow("--fit", "Fill", ResizeFit.Fill)]
        [DataRow("--fit", "Fit", ResizeFit.Fit)]
        [DataRow("--fit", "Stretch", ResizeFit.Stretch)]
        [DataRow("-f", "fIt", ResizeFit.Fit)]
        [DataRow("--fit", "0", ResizeFit.Fill)]
        [DataRow("--fit", "1", ResizeFit.Fit)]
        [DataRow("--fit", "2", ResizeFit.Stretch)]
        [DataRow("-f", "2", ResizeFit.Stretch)]
        public void Parse_WithValidFit_SetsFit(string option, string value, ResizeFit expected)
        {
            var options = CliOptions.ParseForCli([option, value, "test.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(expected, options.Fit);
        }

        [TestMethod]
        public void Parse_WithSizeIndex_SetsSizeIndex()
        {
            var args = new[] { "--size", "2", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(2, options.SizeIndex);
        }

        [DataTestMethod]
        [DataRow(0)]
        [DataRow(int.MaxValue)]
        public void Parse_WithSizeIndexBoundary_AcceptsValue(int sizeIndex)
        {
            var expectedFiles = new[] { "z.png", "a.jpg" };
            var options = CliOptions.ParseForCli(["--size", sizeIndex.ToString(CultureInfo.InvariantCulture), "--width", "42", "z.png", "a.jpg"]);

            Assert.AreEqual(sizeIndex, options.SizeIndex);
            Assert.AreEqual(42.0, options.Width);
            Assert.IsNull(options.Height);
            Assert.AreEqual(0, options.ParseErrors.Count);
            CollectionAssert.AreEqual(expectedFiles, options.Files.ToArray());
        }

        [TestMethod]
        public void Parse_WithNegativeSizeIndex_ReturnsErrorAndPreservesOtherInputs()
        {
            var expectedFiles = new[] { "z.png", "a.jpg" };
            var options = CliOptions.ParseForCli(["--size", (-1).ToString(CultureInfo.InvariantCulture), "--width", "42", "z.png", "a.jpg"]);

            Assert.IsNull(options.SizeIndex);
            Assert.AreEqual(42.0, options.Width);
            Assert.IsNull(options.Height);
            Assert.AreEqual(1, options.ParseErrors.Count);
            CollectionAssert.AreEqual(expectedFiles, options.Files.ToArray());
        }

        [TestMethod]
        public void Parse_WithShrinkOnly_SetsShrinkOnly()
        {
            var args = new[] { "--shrink-only", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(true, options.ShrinkOnly);
        }

        [TestMethod]
        public void Parse_WithReplace_SetsReplace()
        {
            var args = new[] { "--replace", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(true, options.Replace);
        }

        [TestMethod]
        public void Parse_WithIgnoreOrientation_SetsIgnoreOrientation()
        {
            var args = new[] { "--ignore-orientation", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(true, options.IgnoreOrientation);
        }

        [TestMethod]
        public void Parse_WithRemoveMetadata_SetsRemoveMetadata()
        {
            var args = new[] { "--remove-metadata", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(true, options.RemoveMetadata);
        }

        [TestMethod]
        public void Parse_WithValidQuality_SetsQuality()
        {
            var args = new[] { "--quality", "85", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(85, options.JpegQualityLevel);
        }

        [DataTestMethod]
        [DataRow(1)]
        [DataRow(100)]
        public void Parse_WithBoundaryQuality_SetsQuality(int quality)
        {
            var options = CliOptions.ParseForCli(["--quality", quality.ToString(CultureInfo.InvariantCulture), "test.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(quality, options.JpegQualityLevel);
        }

        [DataTestMethod]
        [DataRow(0)]
        [DataRow(101)]
        public void Parse_WithOutOfRangeQuality_ReturnsError(int quality)
        {
            var options = CliOptions.ParseForCli(["--quality", quality.ToString(CultureInfo.InvariantCulture), "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.IsNull(options.JpegQualityLevel);
            Assert.AreEqual(1, options.Files.Count);
            CollectionAssert.Contains(options.Files.ToList(), "test.jpg");
        }

        [TestMethod]
        public void Parse_WithKeepDateModified_SetsKeepDateModified()
        {
            var args = new[] { "--keep-date-modified", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(true, options.KeepDateModified);
        }

        [TestMethod]
        public void Parse_WithFileName_SetsFileName()
        {
            var args = new[] { "--filename", "%1 (%2)", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual("%1 (%2)", options.FileName);
        }

        [TestMethod]
        public void Parse_WithDestination_SetsDestinationDirectory()
        {
            var args = new[] { "--destination", "C:\\Output", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual("C:\\Output", options.DestinationDirectory);
        }

        [TestMethod]
        public void Parse_WithShortDestinationAlias_WorksIdentically()
        {
            var longFormArgs = new[] { "--destination", "C:\\Output", "test.jpg" };
            var shortFormArgs = new[] { "-d", "C:\\Output", "test.jpg" };
            var longForm = CliOptions.Parse(longFormArgs);
            var shortForm = CliOptions.Parse(shortFormArgs);

            Assert.AreEqual(longForm.DestinationDirectory, shortForm.DestinationDirectory);
        }

        [TestMethod]
        public void Parse_WithProgressLines_SetsProgressLines()
        {
            var args = new[] { "--progress-lines", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(true, options.ProgressLines);
        }

        [TestMethod]
        public void Parse_WithAccessibleAlias_SetsProgressLines()
        {
            var args = new[] { "--accessible", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(true, options.ProgressLines);
        }

        [TestMethod]
        public void Parse_WithMultipleFiles_AddsAllFiles()
        {
            var args = _multiFileArgs;
            var expectedFiles = new[] { "test3.jpg", "test1.jpg", "test2.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(0, options.ParseErrors.Count);
            CollectionAssert.AreEqual(expectedFiles, options.Files.ToList());
        }

        [TestMethod]
        public void Parse_WithMixedOptionsAndFiles_ParsesCorrectly()
        {
            var args = _mixedOptionsArgs;
            var expectedFiles = new[] { "test2.jpg", "test1.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(800.0, options.Width);
            Assert.AreEqual(600.0, options.Height);
            Assert.AreEqual(0, options.ParseErrors.Count);
            CollectionAssert.AreEqual(expectedFiles, options.Files.ToList());
        }

        [TestMethod]
        public void Parse_WithHelp_SetsShowHelp()
        {
            var args = new[] { "--help" };
            var options = CliOptions.Parse(args);

            Assert.IsTrue(options.ShowHelp);
        }

        [TestMethod]
        public void Parse_WithShowConfig_SetsShowConfig()
        {
            var args = new[] { "--show-config" };
            var options = CliOptions.Parse(args);

            Assert.IsTrue(options.ShowConfig);
        }

        [TestMethod]
        public void Parse_WithNoArguments_ReturnsEmptyOptions()
        {
            var args = Array.Empty<string>();
            var options = CliOptions.Parse(args);

            Assert.IsNotNull(options);
            Assert.AreEqual(0, options.Files.Count);
            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.IsNull(options.Width);
            Assert.IsNull(options.Height);
            Assert.IsNull(options.SizeIndex);
            Assert.IsNull(options.JpegQualityLevel);
            Assert.IsNull(options.Unit);
            Assert.IsNull(options.Fit);
            Assert.IsNull(options.ShrinkOnly);
            Assert.IsNull(options.Replace);
            Assert.IsNull(options.IgnoreOrientation);
            Assert.IsNull(options.RemoveMetadata);
            Assert.IsNull(options.KeepDateModified);
            Assert.IsNull(options.ProgressLines);
        }

        [TestMethod]
        public void Parse_WithOnlyZeroHeight_ReturnsError()
        {
            var args = new[] { "--height", "0", "test.jpg" };
            var expectedFiles = new[] { "test.jpg" };
            var expectedErrors = new[] { "Width and height cannot both be zero for a custom size." };
            var options = CliOptions.Parse(args);

            Assert.IsNull(options.Width);
            Assert.AreEqual(0.0, options.Height);
            CollectionAssert.AreEqual(expectedFiles, options.Files.ToList());
            CollectionAssert.AreEqual(expectedErrors, options.ParseErrors.ToList());
        }

        [DataTestMethod]
        [DataRow("--width")]
        [DataRow("--height")]
        public void Parse_WithMaximumDimension_AcceptsValue(string option)
        {
            var expectedFiles = new[] { "test.jpg" };
            var options = CliOptions.Parse(new[] { option, "2147483647", "test.jpg" });

            Assert.AreEqual(0, options.ParseErrors.Count);
            if (option == "--width")
            {
                Assert.AreEqual(2147483647.0, options.Width);
                Assert.IsNull(options.Height);
            }
            else
            {
                Assert.IsNull(options.Width);
                Assert.AreEqual(2147483647.0, options.Height);
            }

            CollectionAssert.AreEqual(expectedFiles, options.Files.ToList());
        }

        [TestMethod]
        public void Parse_WithZeroWidth_AllowsZeroValue()
        {
            var args = new[] { "--width", "0", "--height", "600", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(0.0, options.Width);
            Assert.AreEqual(600.0, options.Height);
        }

        [TestMethod]
        public void Parse_WithZeroHeight_AllowsZeroValue()
        {
            var args = new[] { "--width", "800", "--height", "0", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(800.0, options.Width);
            Assert.AreEqual(0.0, options.Height);
        }

        [TestMethod]
        public void Parse_CaseInsensitiveEnums_ParsesCorrectly()
        {
            var args = new[] { "--unit", "pixel", "--fit", "fit", "test.jpg" };
            var options = CliOptions.Parse(args);

            Assert.AreEqual(ResizeUnit.Pixel, options.Unit);
            Assert.AreEqual(ResizeFit.Fit, options.Fit);
        }

        [TestMethod]
        [DataRow("--unit", "Bogus")]
        [DataRow("--fit", "Bogus")]
        [DataRow("--unit", "99")]
        [DataRow("--fit", "99")]
        [DataRow("--unit", "4")]
        [DataRow("--fit", "3")]
        [DataRow("--unit", "-1")]
        [DataRow("--fit", "-1")]
        [DataRow("--unit", "2147483647")]
        [DataRow("--fit", "2147483647")]
        [DataRow("--unit", "-2147483648")]
        [DataRow("--fit", "-2147483648")]
        [DataRow("--unit", "2147483648")]
        [DataRow("--fit", "2147483648")]
        [DataRow("--unit", "-2147483649")]
        [DataRow("--fit", "-2147483649")]
        public void Parse_WithInvalidEnumValue_ReturnsError(string option, string value)
        {
            var options = CliOptions.ParseForCli([option, value, "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], option);
            StringAssert.Contains(options.ParseErrors[0], value);
            Assert.IsNull(options.Unit);
            Assert.IsNull(options.Fit);
        }

        [TestMethod]
        [DataRow("-u", "--unit")]
        [DataRow("-f", "--fit")]
        public void Parse_WithUndefinedEnumAndShortAlias_ReturnsLocalizedError(string alias, string option)
        {
            var options = CliOptions.ParseForCli([alias, "99", "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.AreEqual(
                string.Format(CultureInfo.InvariantCulture, _invalidEnumValueFormat.Value, "99", option),
                options.ParseErrors[0]);
            Assert.IsNull(options.Unit);
            Assert.IsNull(options.Fit);
        }

        [TestMethod]
        public void Parse_WithAttachedDefinedEnumValues_PreservesCompatibility()
        {
            var options = CliOptions.ParseForCli(["-u3", "-f2", "test.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(ResizeUnit.Pixel, options.Unit);
            Assert.AreEqual(ResizeFit.Stretch, options.Fit);
        }

        [TestMethod]
        public void Parse_WithInvalidUnit_PreservesValidFitAndInput()
        {
            var options = CliOptions.ParseForCli(["--unit", "99", "--fit", "Stretch", "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.IsNull(options.Unit);
            Assert.AreEqual(ResizeFit.Stretch, options.Fit);
            CollectionAssert.Contains(options.Files.ToList(), "test.jpg");
        }

        [TestMethod]
        public void Parse_WithInvalidUnitAndFit_ReturnsBothErrors()
        {
            var options = CliOptions.ParseForCli(["--unit", "99", "--fit", "99", "test.jpg"]);

            Assert.AreEqual(2, options.ParseErrors.Count);
            Assert.IsNull(options.Unit);
            Assert.IsNull(options.Fit);
        }

        [TestMethod]
        [DataRow("--size", "abc")]
        [DataRow("--quality", "abc")]
        [DataRow("-q", "abc")]
        [DataRow("--quality", "99999999999")]
        public void Parse_WithUnparsableIntegerValue_ReturnsParseError(string option, string value)
        {
            var options = CliOptions.ParseForCli([option, value, "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], value);
            Assert.IsNull(options.SizeIndex);
            Assert.IsNull(options.JpegQualityLevel);
        }

        [TestMethod]
        [DataRow("--size", "-1")]
        [DataRow("--quality", "0")]
        [DataRow("--quality", "101")]
        public void Parse_WithOutOfRangeIntegerValue_ReturnsValidationError(string option, string value)
        {
            var options = CliOptions.ParseForCli([option, value, "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.IsNull(options.SizeIndex);
            Assert.IsNull(options.JpegQualityLevel);
        }

        [TestMethod]
        [DataRow("[suggest]", "abc")]
        [DataRow("[suggest:30]", "abc")]
        [DataRow("[suggest]", "-1")]
        [DataRow("[suggest:30]", "-1")]
        public void Parse_WithCompletionDirectiveAndInvalidWidth_ReturnsError(string directive, string width)
        {
            var options = CliOptions.ParseForCli([directive, "--width", width, "--replace", "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.IsNull(options.Width);
        }

        [TestMethod]
        [DataRow("[suggest]")]
        [DataRow("[suggest:30]")]
        public void Parse_WithCompletionDirectiveAndMissingResponseFile_ReturnsError(string directive)
        {
            using var directory = new TestDirectory();
            var responseFile = Path.Combine(directory, "missing.rsp");

            var options = CliOptions.ParseForCli([directive, "@" + responseFile, "--replace", "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "missing.rsp");
        }

        [TestMethod]
        public void Parse_WithUnknownLongOption_ReturnsError()
        {
            var options = CliOptions.ParseForCli(["--bogus", "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "--bogus");
        }

        [TestMethod]
        public void Parse_WithUnknownOptionAfterFile_ReturnsError()
        {
            var options = CliOptions.ParseForCli(["test.jpg", "--bogus"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "--bogus");
        }

        [TestMethod]
        public void Parse_WithRootRelativeSlashPath_AllowsFile()
        {
            var options = CliOptions.ParseForCli(["/bogus", "test.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            CollectionAssert.Contains(options.Files.ToList(), "/bogus");
        }

        [TestMethod]
        public void Parse_WithPrefixedDashFileName_AllowsFile()
        {
            var options = CliOptions.ParseForCli([@".\-photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            CollectionAssert.Contains(options.Files.ToList(), @".\-photo.jpg");
        }

        [TestMethod]
        public void Parse_WithEndOfOptions_AllowsOptionLikeFileName()
        {
            var options = CliOptions.ParseForCli(["--", "--photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            CollectionAssert.Contains(options.Files.ToList(), "--photo.jpg");
        }

        [TestMethod]
        public void Parse_WithDuplicateOptionLikeFilesBeforeEndOfOptions_ReportsBothErrors()
        {
            var options = CliOptions.ParseForCli(["--width", "42", "--echo", "z.png", "--echo", "--", "--echo", "a.jpg"]);
            var expectedFiles = new[] { "--echo", "z.png", "--echo", "--echo", "a.jpg" };

            CollectionAssert.AreEqual(expectedFiles, options.Files.ToArray());
            Assert.AreEqual(42, options.Width);
            Assert.IsNull(options.Height);
            Assert.AreEqual(2, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "--echo");
            StringAssert.Contains(options.ParseErrors[1], "--echo");
        }

        [TestMethod]
        public void Parse_WithDuplicateOptionLikeFilesAfterEndOfOptions_ReportsOnlyUnescapedError()
        {
            var options = CliOptions.ParseForCli(["--width", "42", "--echo", "z.png", "--", "--echo", "a.jpg", "--echo"]);
            var expectedFiles = new[] { "--echo", "z.png", "--echo", "a.jpg", "--echo" };

            CollectionAssert.AreEqual(expectedFiles, options.Files.ToArray());
            Assert.AreEqual(42, options.Width);
            Assert.IsNull(options.Height);
            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "--echo");
        }

        [TestMethod]
        public void Parse_LenientModePreservesOptionLikeFileForGui()
        {
            var options = CliOptions.Parse(["--photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            CollectionAssert.Contains(options.Files.ToList(), "--photo.jpg");
        }

        [TestMethod]
        public void Parse_WithUnknownBundledOption_ReturnsError()
        {
            var options = CliOptions.ParseForCli(["-replace", "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "-replace");
        }

        [TestMethod]
        public void Parse_WithBundledValueOption_PreservesCompatibility()
        {
            var options = CliOptions.ParseForCli(["-w100", "test.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(100.0, options.Width);
        }

        [TestMethod]
        public void Parse_WithBundledFlagAndValueOption_PreservesCompatibility()
        {
            var options = CliOptions.ParseForCli(["-rq85", "test.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(true, options.Replace);
            Assert.AreEqual(85, options.JpegQualityLevel);
        }

        [TestMethod]
        public void Parse_WithInvalidBundleInResponseFile_ReturnsError()
        {
            var responseFile = Path.Combine(Path.GetTempPath(), $"ImageResizer-{Guid.NewGuid():N}.rsp");
            try
            {
                File.WriteAllLines(responseFile, ["-rphoto.jpg", "photo.jpg"]);

                var options = CliOptions.ParseForCli(["@" + responseFile]);

                Assert.AreEqual(1, options.ParseErrors.Count);
                StringAssert.Contains(options.ParseErrors[0], "-rphoto.jpg");
            }
            finally
            {
                File.Delete(responseFile);
            }
        }

        [TestMethod]
        public void Parse_WithEndOfOptionsInResponseFile_AllowsOptionLikeFiles()
        {
            var responseFile = Path.Combine(Path.GetTempPath(), $"ImageResizer-{Guid.NewGuid():N}.rsp");
            try
            {
                File.WriteAllLines(responseFile, ["--"]);

                var options = CliOptions.ParseForCli(["@" + responseFile, "-rphoto.jpg", "photo.jpg"]);

                Assert.AreEqual(0, options.ParseErrors.Count);
                CollectionAssert.Contains(options.Files.ToList(), "-rphoto.jpg");
                CollectionAssert.Contains(options.Files.ToList(), "photo.jpg");
            }
            finally
            {
                File.Delete(responseFile);
            }
        }

        [TestMethod]
        public void Parse_WithConversionError_PreservesFilesAndPipeForLenientCallers()
        {
            var options = CliOptions.Parse(["--width", "abc", "good.jpg", @"\\.\pipe\ImageResizerTest"]);

            Assert.IsTrue(options.ParseErrors.Count > 0);
            CollectionAssert.Contains(options.Files.ToList(), "good.jpg");
            Assert.AreEqual("ImageResizerTest", options.PipeName);
        }

        [TestMethod]
        public void Parse_WithMultipleMixedCasePipes_UsesLastPipeAndPreservesFileOrder()
        {
            var args = new[]
            {
                "test3.jpg",
                @"\\.\PiPe\FirstChannel",
                "test1.jpg",
                @"\\.\pIpE\LastChannel",
                "test2.jpg",
            };
            var expectedFiles = new[] { "test3.jpg", "test1.jpg", "test2.jpg" };

            var options = CliOptions.Parse(args);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual("LastChannel", options.PipeName);
            CollectionAssert.AreEqual(expectedFiles, options.Files.ToList());
        }

        [TestMethod]
        public void Parse_WithOnlyMixedCasePipe_SetsPipeNameAndKeepsFilesEmpty()
        {
            var options = CliOptions.Parse([@"\\.\PiPe\ImageResizerChannel"]);

            Assert.AreEqual("ImageResizerChannel", options.PipeName);
            Assert.AreEqual(0, options.Files.Count);
            Assert.AreEqual(0, options.ParseErrors.Count);
        }

        [TestMethod]
        public void Parse_WithConversionError_PreservesValidDestinationForLenientCallers()
        {
            var options = CliOptions.Parse(["/d", @"C:\Output", "--width", "bad", "good.jpg"]);

            Assert.IsTrue(options.ParseErrors.Count > 0);
            Assert.AreEqual(@"C:\Output", options.DestinationDirectory);
            CollectionAssert.Contains(options.Files.ToList(), "good.jpg");
        }

        [TestMethod]
        public void Parse_WithOptionLikeFilenameValue_DoesNotReportBundleError()
        {
            var options = CliOptions.ParseForCli(["--filename", "-rphoto.jpg", "photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual("-rphoto.jpg", options.FileName);
        }

        [TestMethod]
        public void Parse_WithEmptyLongOptionSeparator_ConsumesFollowingOptionLikeValue()
        {
            var options = CliOptions.ParseForCli(["--filename=", "-rphoto.jpg", "photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual("-rphoto.jpg", options.FileName);
            CollectionAssert.Contains(options.Files.ToList(), "photo.jpg");
        }

        [TestMethod]
        public void Parse_WithEmptyShortOptionSeparator_ConsumesFollowingOptionLikeValue()
        {
            var options = CliOptions.ParseForCli(["-n=", "-rphoto.jpg", "photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual("-rphoto.jpg", options.FileName);
            CollectionAssert.Contains(options.Files.ToList(), "photo.jpg");
        }

        [TestMethod]
        public void Parse_WithExplicitBundledBooleanValue_PreservesCompatibility()
        {
            var options = CliOptions.ParseForCli(["-r=false", "photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(false, options.Replace);
            CollectionAssert.Contains(options.Files.ToList(), "photo.jpg");
        }

        [TestMethod]
        [DataRow("--shrink-only=false", nameof(CliOptions.ShrinkOnly))]
        [DataRow("--replace=false", nameof(CliOptions.Replace))]
        [DataRow("--ignore-orientation=false", nameof(CliOptions.IgnoreOrientation))]
        [DataRow("--remove-metadata=false", nameof(CliOptions.RemoveMetadata))]
        [DataRow("--keep-date-modified=false", nameof(CliOptions.KeepDateModified))]
        [DataRow("--progress-lines=false", nameof(CliOptions.ProgressLines))]
        public void Parse_WithExplicitFalseSwitch_PreservesWidthAndInputOrder(string argument, string propertyName)
        {
            var expectedFiles = new[] { "z.png", "a.jpg" };
            var options = CliOptions.ParseForCli([argument, "--width", "42", "z.png", "a.jpg"]);

            Assert.AreEqual(false, GetNullableBoolOption(options, propertyName));
            Assert.AreEqual(42.0, options.Width);
            Assert.IsNull(options.Height);
            Assert.AreEqual(0, options.ParseErrors.Count);
            CollectionAssert.AreEqual(expectedFiles, options.Files.ToArray());
        }

        [TestMethod]
        public void Parse_WithNoBooleanOptions_LeavesNullableBooleanOptionsNull()
        {
            var options = CliOptions.ParseForCli(["test.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.IsFalse(options.ShowHelp);
            Assert.IsFalse(options.ShowConfig);
            Assert.IsNull(options.ShrinkOnly);
            Assert.IsNull(options.Replace);
            Assert.IsNull(options.IgnoreOrientation);
            Assert.IsNull(options.RemoveMetadata);
            Assert.IsNull(options.KeepDateModified);
            Assert.IsNull(options.ProgressLines);
        }

        [TestMethod]
        [DataRow("--shrink-only", nameof(CliOptions.ShrinkOnly))]
        [DataRow("--replace", nameof(CliOptions.Replace))]
        [DataRow("-r", nameof(CliOptions.Replace))]
        [DataRow("--ignore-orientation", nameof(CliOptions.IgnoreOrientation))]
        [DataRow("--remove-metadata", nameof(CliOptions.RemoveMetadata))]
        [DataRow("--keep-date-modified", nameof(CliOptions.KeepDateModified))]
        [DataRow("--progress-lines", nameof(CliOptions.ProgressLines))]
        [DataRow("--accessible", nameof(CliOptions.ProgressLines))]
        public void Parse_WithBareBooleanOption_SetsTrue(string option, string propertyName)
        {
            var options = CliOptions.ParseForCli([option, "test.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(true, GetNullableBoolOption(options, propertyName));
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("test.jpg", options.Files.Single());
        }

        [TestMethod]
        [DataRow("--shrink-only=true", null, nameof(CliOptions.ShrinkOnly))]
        [DataRow("--shrink-only", "true", nameof(CliOptions.ShrinkOnly))]
        [DataRow("--replace=true", null, nameof(CliOptions.Replace))]
        [DataRow("--replace", "true", nameof(CliOptions.Replace))]
        [DataRow("--replace:True", null, nameof(CliOptions.Replace))]
        [DataRow("-r=true", null, nameof(CliOptions.Replace))]
        [DataRow("-r", "true", nameof(CliOptions.Replace))]
        [DataRow("--ignore-orientation=true", null, nameof(CliOptions.IgnoreOrientation))]
        [DataRow("--ignore-orientation", "true", nameof(CliOptions.IgnoreOrientation))]
        [DataRow("--remove-metadata=true", null, nameof(CliOptions.RemoveMetadata))]
        [DataRow("--remove-metadata", "true", nameof(CliOptions.RemoveMetadata))]
        [DataRow("--keep-date-modified=true", null, nameof(CliOptions.KeepDateModified))]
        [DataRow("--keep-date-modified", "true", nameof(CliOptions.KeepDateModified))]
        [DataRow("--progress-lines=true", null, nameof(CliOptions.ProgressLines))]
        [DataRow("--progress-lines", "true", nameof(CliOptions.ProgressLines))]
        [DataRow("--accessible=true", null, nameof(CliOptions.ProgressLines))]
        [DataRow("--accessible", "true", nameof(CliOptions.ProgressLines))]
        public void Parse_WithExplicitTrueBooleanOption_SetsTrue(string option, string value, string propertyName)
        {
            string[] args = value == null ? [option, "test.jpg"] : [option, value, "test.jpg"];
            var options = CliOptions.ParseForCli(args);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(true, GetNullableBoolOption(options, propertyName));
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("test.jpg", options.Files.Single());
        }

        [TestMethod]
        [DataRow("--shrink-only=false", null, nameof(CliOptions.ShrinkOnly))]
        [DataRow("--shrink-only", "false", nameof(CliOptions.ShrinkOnly))]
        [DataRow("--replace=false", null, nameof(CliOptions.Replace))]
        [DataRow("--replace", "false", nameof(CliOptions.Replace))]
        [DataRow("--replace:False", null, nameof(CliOptions.Replace))]
        [DataRow("-r=false", null, nameof(CliOptions.Replace))]
        [DataRow("-r", "false", nameof(CliOptions.Replace))]
        [DataRow("-rFALSE", null, nameof(CliOptions.Replace))]
        [DataRow("--ignore-orientation=false", null, nameof(CliOptions.IgnoreOrientation))]
        [DataRow("--ignore-orientation", "false", nameof(CliOptions.IgnoreOrientation))]
        [DataRow("--remove-metadata=false", null, nameof(CliOptions.RemoveMetadata))]
        [DataRow("--remove-metadata", "false", nameof(CliOptions.RemoveMetadata))]
        [DataRow("--keep-date-modified=false", null, nameof(CliOptions.KeepDateModified))]
        [DataRow("--keep-date-modified", "false", nameof(CliOptions.KeepDateModified))]
        [DataRow("--progress-lines=false", null, nameof(CliOptions.ProgressLines))]
        [DataRow("--progress-lines", "false", nameof(CliOptions.ProgressLines))]
        [DataRow("--accessible=false", null, nameof(CliOptions.ProgressLines))]
        [DataRow("--accessible", "false", nameof(CliOptions.ProgressLines))]
        public void Parse_WithExplicitFalseBooleanOption_SetsFalse(string option, string value, string propertyName)
        {
            string[] args = value == null ? [option, "test.jpg"] : [option, value, "test.jpg"];
            var options = CliOptions.ParseForCli(args);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(false, GetNullableBoolOption(options, propertyName));
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("test.jpg", options.Files.Single());
        }

        [TestMethod]
        [DataRow("--replace=false", null)]
        [DataRow("--replace", "false")]
        [DataRow("-r=false", null)]
        [DataRow("-r", "false")]
        public void Parse_WithReplaceFalseAndDestination_ParsesBothOptions(string option, string value)
        {
            string[] args = value == null
                ? [option, "-d", "outDir", "src.png"]
                : [option, value, "-d", "outDir", "src.png"];
            var options = CliOptions.ParseForCli(args);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(false, options.Replace);
            Assert.AreEqual("outDir", options.DestinationDirectory);
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("src.png", options.Files.Single());
        }

        [TestMethod]
        public void Parse_WithReplaceFalseInResponseFile_SetsFalse()
        {
            using var directory = new TestDirectory();
            var responseFile = Path.Combine(directory, "args.rsp");
            File.WriteAllLines(responseFile, ["--replace=false", "photo.jpg"]);

            var options = CliOptions.ParseForCli(["@" + responseFile]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(false, options.Replace);
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("photo.jpg", options.Files.Single());
        }

        [TestMethod]
        [DataRow("--shrink-only=maybe", "maybe", "--shrink-only", nameof(CliOptions.ShrinkOnly))]
        [DataRow("--replace=maybe", "maybe", "--replace", nameof(CliOptions.Replace))]
        [DataRow("--replace:maybe", "maybe", "--replace", nameof(CliOptions.Replace))]
        [DataRow("--replace=", "", "--replace", nameof(CliOptions.Replace))]
        [DataRow("-r=maybe", "maybe", "--replace", nameof(CliOptions.Replace))]
        [DataRow("-r=", "", "--replace", nameof(CliOptions.Replace))]
        [DataRow("--ignore-orientation=maybe", "maybe", "--ignore-orientation", nameof(CliOptions.IgnoreOrientation))]
        [DataRow("--remove-metadata=maybe", "maybe", "--remove-metadata", nameof(CliOptions.RemoveMetadata))]
        [DataRow("--keep-date-modified=maybe", "maybe", "--keep-date-modified", nameof(CliOptions.KeepDateModified))]
        [DataRow("--progress-lines=maybe", "maybe", "--progress-lines", nameof(CliOptions.ProgressLines))]
        [DataRow("--accessible=maybe", "maybe", "--progress-lines", nameof(CliOptions.ProgressLines))]
        public void Parse_WithInvalidAttachedBooleanValue_ReturnsError(
            string argument,
            string expectedValue,
            string expectedOptionName,
            string propertyName)
        {
            var options = CliOptions.ParseForCli([argument, "test.jpg"]);
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                expectedValue,
                expectedOptionName);

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.AreEqual(expectedError, options.ParseErrors[0]);
            Assert.IsNull(GetNullableBoolOption(options, propertyName));
        }

        [TestMethod]
        public void Parse_WithInvalidAttachedBooleanValueInResponseFile_ReturnsError()
        {
            using var directory = new TestDirectory();
            var responseFile = Path.Combine(directory, "invalid.rsp");
            File.WriteAllLines(responseFile, ["--replace=maybe", "photo.jpg"]);

            var options = CliOptions.ParseForCli(["@" + responseFile]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "--replace");
            StringAssert.Contains(options.ParseErrors[0], "maybe");
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        [DataRow("--replace=true", "--replace=false")]
        [DataRow("--replace=false", "--replace=false")]
        public void Parse_WithDuplicateExplicitBooleanValues_ReturnsError(string first, string second)
        {
            var options = CliOptions.ParseForCli([first, second, "test.jpg"]);

            Assert.IsTrue(options.ParseErrors.Count > 0);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithInvalidBooleanLikeTokenAfterEndOfOptions_AllowsFile()
        {
            var options = CliOptions.ParseForCli(["--", "--replace=maybe"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.IsNull(options.Replace);
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("--replace=maybe", options.Files.Single());
        }

        [TestMethod]
        public void Parse_WithInvalidBooleanLikeFileNameValue_DoesNotReportError()
        {
            var options = CliOptions.ParseForCli(["--filename=--replace=maybe", "test.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual("--replace=maybe", options.FileName);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        [DataRow("-rmaybe")]
        [DataRow("-?maybe")]
        [DataRow("-r?maybe")]
        public void Parse_WithInvalidShortBooleanBundle_ReturnsError(string argument)
        {
            var options = CliOptions.ParseForCli([argument, "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], argument);
            Assert.IsNull(options.Replace);
            Assert.IsFalse(options.ShowHelp);
        }

        [TestMethod]
        [DataRow("-d", "--replace=maybe", "-d", "outDir", "src.png")]
        [DataRow("--filename", "--replace=maybe", "--filename=ok", "src.png", null)]
        [DataRow("--filename=", "--replace=maybe", "--filename=ok", "src.png", null)]
        [DataRow("-rd", "-r=maybe", "-d", "outDir", "src.png")]
        public void Parse_WithInvalidBooleanAfterNonBooleanOption_ReturnsError(
            string first,
            string second,
            string third,
            string fourth,
            string fifth)
        {
            string[] args = fifth == null
                ? [first, second, third, fourth]
                : [first, second, third, fourth, fifth];
            var options = CliOptions.ParseForCli(args);
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                "maybe",
                "--replace");

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.AreEqual(expectedError, options.ParseErrors[0]);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        [DataRow("--width", "--replace=maybe")]
        [DataRow("--filename", "--replace=maybe")]
        public void Parse_WithMissingOptionArgumentFollowedByInvalidBoolean_ReturnsBothErrorsAndClearsBoolean(
            string option,
            string invalidBoolean)
        {
            var options = CliOptions.ParseForCli([option, invalidBoolean, "test.jpg"]);
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                "maybe",
                "--replace");

            Assert.AreEqual(2, options.ParseErrors.Count);
            CollectionAssert.Contains(options.ParseErrors.ToList(), expectedError);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        [DataRow("--filename", null)]
        [DataRow("-d", null)]
        [DataRow("--filename=", null)]
        [DataRow("-rn", true)]
        public void Parse_WithNonBooleanOptionFollowedByEndOfOptions_DoesNotReportInvalidBooleanAfterDoubleDash(
            string option,
            bool? expectedReplace)
        {
            var options = CliOptions.ParseForCli([option, "--", "--replace=maybe"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.IsFalse(options.ParseErrors.Any(error => error.Contains("--replace", StringComparison.Ordinal)));
            Assert.AreEqual(expectedReplace, options.Replace);
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("--replace=maybe", options.Files.Single());
        }

        [TestMethod]
        [DataRow("-r?=false", true, false)]
        [DataRow("-r?:false", true, false)]
        [DataRow("-?r=false", false, true)]
        [DataRow("-?r:false", false, true)]
        public void Parse_WithBundledSeparatedBooleanFalse_ParsesBothOptions(
            string argument,
            bool expectedReplace,
            bool expectedShowHelp)
        {
            var options = CliOptions.ParseForCli([argument, "test.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(expectedReplace, options.Replace);
            Assert.AreEqual(expectedShowHelp, options.ShowHelp);
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("test.jpg", options.Files.Single());
        }

        [TestMethod]
        [DataRow("-?r=maybe", "maybe", "--replace", null, true)]
        [DataRow("-?r:maybe", "maybe", "--replace", null, true)]
        [DataRow("-r?=maybe", "maybe", "--help", true, false)]
        [DataRow("-?r=", "", "--replace", null, true)]
        [DataRow("-r?=", "", "--help", true, false)]
        [DataRow("-rr=maybe", "maybe", "--replace", null, false)]
        public void Parse_WithInvalidBundledSeparatedBooleanValue_ReturnsError(
            string argument,
            string expectedValue,
            string expectedOptionName,
            bool? expectedReplace,
            bool expectedShowHelp)
        {
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                expectedValue,
                expectedOptionName);

            CliOptions[] results =
            [
                CliOptions.ParseForCli([argument, "test.jpg"]),
                CliOptions.Parse([argument, "test.jpg"]),
            ];

            foreach (var options in results)
            {
                Assert.AreEqual(1, options.ParseErrors.Count);
                Assert.AreEqual(expectedError, options.ParseErrors[0]);
                Assert.AreEqual(expectedReplace, options.Replace);
                Assert.AreEqual(expectedShowHelp, options.ShowHelp);
            }
        }

        [TestMethod]
        [DataRow(null, null, false)]
        [DataRow("--help", null, true)]
        [DataRow("-?", null, true)]
        [DataRow("/?", null, true)]
        [DataRow("--help=true", null, true)]
        [DataRow("--help", "true", true)]
        [DataRow("--help=false", null, false)]
        [DataRow("--help", "false", false)]
        [DataRow("-?=false", null, false)]
        [DataRow("/?=false", null, false)]
        public void Parse_WithShowHelpBooleanValues_ParsesCorrectly(string option, string value, bool expected)
        {
            string[] args = option == null
                ? ["test.jpg"]
                : value == null
                    ? [option, "test.jpg"]
                    : [option, value, "test.jpg"];
            var options = CliOptions.ParseForCli(args);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(expected, options.ShowHelp);
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("test.jpg", options.Files.Single());
        }

        [TestMethod]
        [DataRow(null, null, false)]
        [DataRow("--show-config", null, true)]
        [DataRow("--config", null, true)]
        [DataRow("--show-config=true", null, true)]
        [DataRow("--show-config", "true", true)]
        [DataRow("--show-config=false", null, false)]
        [DataRow("--show-config", "false", false)]
        [DataRow("--config=false", null, false)]
        public void Parse_WithShowConfigBooleanValues_ParsesCorrectly(string option, string value, bool expected)
        {
            string[] args = option == null
                ? ["test.jpg"]
                : value == null
                    ? [option, "test.jpg"]
                    : [option, value, "test.jpg"];
            var options = CliOptions.ParseForCli(args);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(expected, options.ShowConfig);
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("test.jpg", options.Files.Single());
        }

        [TestMethod]
        [DataRow("--help=maybe", "maybe", "--help")]
        [DataRow("-?=maybe", "maybe", "--help")]
        [DataRow("/?=maybe", "maybe", "--help")]
        [DataRow("--help=", "", "--help")]
        [DataRow("--show-config=maybe", "maybe", "--show-config")]
        [DataRow("--config=maybe", "maybe", "--show-config")]
        [DataRow("--show-config=", "", "--show-config")]
        public void Parse_WithInvalidAttachedShowHelpOrShowConfig_ReturnsError(
            string argument,
            string expectedValue,
            string expectedOptionName)
        {
            var options = CliOptions.ParseForCli([argument]);
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                expectedValue,
                expectedOptionName);

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.AreEqual(expectedError, options.ParseErrors[0]);
            Assert.IsFalse(options.ShowHelp);
            Assert.IsFalse(options.ShowConfig);
        }

        [TestMethod]
        [DataRow("-rtrue")]
        [DataRow("-rTRUE")]
        public void Parse_WithAttachedTrueBooleanValue_PreservesCompatibility(string argument)
        {
            var options = CliOptions.ParseForCli([argument, "-q85", "photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(true, options.Replace);
            Assert.AreEqual(85, options.JpegQualityLevel);
            CollectionAssert.Contains(options.Files.ToList(), "photo.jpg");
        }

        [TestMethod]
        public void Parse_WithBundledEmptyValue_DoesNotSkipFollowingInvalidBundle()
        {
            var options = CliOptions.ParseForCli(["-rn=", "-rphoto.jpg", "photo.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "-rphoto.jpg");
        }

        [TestMethod]
        [DataRow("-d", "-n", "-?r=maybe")]
        [DataRow("--filename", "-d", "-?r=maybe")]
        [DataRow("--filename", "/d", "-?r=maybe")]
        [DataRow("--filename", "--filename", "-?r=maybe")]
        [DataRow("--filename=", "-d", "-?r=maybe")]
        [DataRow("-d", "-d", "-?r=maybe")]
        [DataRow("-rd", "-n", "-?r=maybe")]
        public void Parse_WithGreedyOptionConsumingExactAliasFollowedByInvalidBundledBoolean_ReturnsError(
            string firstOption,
            string consumedAlias,
            string invalidBundle)
        {
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                "maybe",
                "--replace");

            CliOptions[] results =
            [
                CliOptions.ParseForCli([firstOption, consumedAlias, invalidBundle, "photo.jpg"]),
                CliOptions.Parse([firstOption, consumedAlias, invalidBundle, "photo.jpg"]),
            ];

            foreach (var options in results)
            {
                Assert.AreEqual(1, options.ParseErrors.Count);
                Assert.AreEqual(expectedError, options.ParseErrors[0]);
                Assert.IsTrue(options.ShowHelp);
                Assert.IsNull(options.Replace);
                CollectionAssert.Contains(options.Files.ToList(), "maybe");
                CollectionAssert.Contains(options.Files.ToList(), "photo.jpg");
            }
        }

        [TestMethod]
        public void Parse_WithDuplicateDestinationConsumingExactAliasFollowedByInvalidBundledBoolean_ReturnsBothErrors()
        {
            var options = CliOptions.ParseForCli(["-d", "-n", "-?r=maybe", "-d", "outDir", "photo.jpg"]);
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                "maybe",
                "--replace");

            Assert.AreEqual(2, options.ParseErrors.Count);
            CollectionAssert.Contains(options.ParseErrors.ToList(), expectedError);
            Assert.IsNull(options.DestinationDirectory);
            Assert.IsNull(options.FileName);
            Assert.IsTrue(options.ShowHelp);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        [DataRow("-d", "-n", "-rphoto.jpg")]
        [DataRow("--filename", "-d", "-rphoto.jpg")]
        [DataRow("--filename", "--filename", "-rphoto.jpg")]
        [DataRow("--filename=", "-n", "-rphoto.jpg")]
        [DataRow("-rn", "-d", "-rphoto.jpg")]
        public void Parse_WithGreedyOptionConsumingExactAliasFollowedByInvalidBundle_ReturnsError(
            string firstOption,
            string consumedAlias,
            string invalidBundle)
        {
            var options = CliOptions.ParseForCli([firstOption, consumedAlias, invalidBundle, "photo.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], invalidBundle);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithDuplicateDestinationConsumingExactAliasFollowedByInvalidBundle_ReturnsBothErrors()
        {
            var options = CliOptions.ParseForCli(["-d", "-n", "-rphoto.jpg", "-d", "outDir", "photo.jpg"]);

            Assert.AreEqual(2, options.ParseErrors.Count);
            Assert.IsTrue(options.ParseErrors.Any(error => error.Contains("-rphoto.jpg", StringComparison.Ordinal)));
            Assert.IsNull(options.DestinationDirectory);
            Assert.IsNull(options.FileName);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        [DataRow("-d", "-n", "-rn", "-?r=maybe", "-n", "-?r=maybe")]
        [DataRow("-d", "-n", "-rn", "-rphoto.jpg", "-n", "-rphoto.jpg")]
        [DataRow("--filename", "-d", "-rd", "-?r=maybe", "-?r=maybe", "-d")]
        [DataRow("--filename", "-d", "-rd", "-rphoto.jpg", "-rphoto.jpg", "-d")]
        public void Parse_WithGreedyOptionConsumingExactAliasFollowedByTrailingGreedyBundle_AcceptsOptionLikeValue(
            string firstOption,
            string consumedAlias,
            string trailingGreedyBundle,
            string optionLikeValue,
            string expectedDestination,
            string expectedFileName)
        {
            CliOptions[] results =
            [
                CliOptions.ParseForCli([firstOption, consumedAlias, trailingGreedyBundle, optionLikeValue, "photo.jpg"]),
                CliOptions.Parse([firstOption, consumedAlias, trailingGreedyBundle, optionLikeValue, "photo.jpg"]),
            ];

            foreach (var options in results)
            {
                Assert.AreEqual(0, options.ParseErrors.Count);
                Assert.AreEqual(expectedDestination, options.DestinationDirectory);
                Assert.AreEqual(expectedFileName, options.FileName);
                Assert.AreEqual(true, options.Replace);
                Assert.IsFalse(options.ShowHelp);
                Assert.AreEqual(1, options.Files.Count);
                Assert.AreEqual("photo.jpg", options.Files.Single());
            }
        }

        [TestMethod]
        [DataRow("-?r=maybe")]
        [DataRow("-rphoto.jpg")]
        public void Parse_WithNonBooleanOptionFollowedByEmptySeparatedOption_DoesNotConsumeEmptySeparatedOption(string fileNameValue)
        {
            var options = CliOptions.ParseForCli(["-d", "-n=", fileNameValue, "-d", "outDir", "photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual("outDir", options.DestinationDirectory);
            Assert.AreEqual(fileNameValue, options.FileName);
            Assert.IsNull(options.Replace);
            Assert.IsFalse(options.ShowHelp);
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("photo.jpg", options.Files.Single());
        }

        [TestMethod]
        public void Parse_WithGreedyOptionConsumingExactBooleanAlias_SetsOptionValueAndLeavesBooleanNull()
        {
            var options = CliOptions.ParseForCli(["-d", "-r", "photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual("-r", options.DestinationDirectory);
            Assert.IsNull(options.Replace);
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("photo.jpg", options.Files.Single());
        }

        [TestMethod]
        public void Parse_WithGreedyOptionConsumingBundledInvalidBooleanToken_DoesNotReportError()
        {
            var options = CliOptions.ParseForCli(["-d", "-?r=maybe", "photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual("-?r=maybe", options.DestinationDirectory);
            Assert.IsNull(options.Replace);
            Assert.IsFalse(options.ShowHelp);
            Assert.AreEqual(1, options.Files.Count);
            Assert.AreEqual("photo.jpg", options.Files.Single());
        }

        [TestMethod]
        public void Parse_WithDashSeparatorPrefixedTokenAfterGreedyOption_StillDetectsFollowingInvalidBoolean()
        {
            var options = CliOptions.ParseForCli(["--filename", "-=--", "--replace=maybe", "photo.jpg"]);
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                "maybe",
                "--replace");

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.AreEqual(expectedError, options.ParseErrors[0]);
            Assert.AreEqual("-=--", options.FileName);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithDashSeparatorPrefixedDoubleDash_StillDetectsFollowingInvalidBoolean()
        {
            var options = CliOptions.Parse(["-=--", "--replace=maybe", "photo.jpg"]);
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                "maybe",
                "--replace");

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.AreEqual(expectedError, options.ParseErrors[0]);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithDashSeparatorPrefixedOptionAlias_StillDetectsFollowingInvalidBundle()
        {
            var options = CliOptions.ParseForCli(["-=-d", "-rphoto.jpg", "photo.jpg"]);

            Assert.AreEqual(2, options.ParseErrors.Count);
            Assert.IsTrue(options.ParseErrors.Any(error => error.Contains("-=-d", StringComparison.Ordinal)));
            Assert.IsTrue(options.ParseErrors.Any(error => error.Contains("-rphoto.jpg", StringComparison.Ordinal)));
            Assert.IsNull(options.DestinationDirectory);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        [DataRow("-=photo.jpg")]
        [DataRow("-:photo.jpg")]
        [DataRow("-=-d")]
        [DataRow("-=--width")]
        [DataRow(@"-=\\.\pipe\MyPipe")]
        public void Parse_WithUnescapedDashSeparatorPrefixedToken_ReturnsUnknownOptionForOriginalToken(string argument)
        {
            var options = CliOptions.ParseForCli([argument, "photo.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], argument);
        }

        [TestMethod]
        public void Parse_WithBareBooleanFollowedByDashSeparatorFalseToken_ReturnsUnknownOptionError()
        {
            var options = CliOptions.ParseForCli(["--replace", "-=false", "photo.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "-=false");
        }

        [TestMethod]
        public void Parse_WithPriorParseErrorAndUnknownLongOption_ReportsBothErrors()
        {
            var options = CliOptions.ParseForCli(["--width", "abc", "--bogus", "photo.jpg"]);

            Assert.AreEqual(2, options.ParseErrors.Count);
            Assert.IsTrue(options.ParseErrors.Any(error => error.Contains("--bogus", StringComparison.Ordinal)));
            Assert.IsNull(options.Width);
        }

        [TestMethod]
        public void Parse_WithInvalidBooleanAndUnknownLongOption_ReportsBothErrors()
        {
            var options = CliOptions.ParseForCli(["--replace=maybe", "--bogus", "photo.jpg"]);

            Assert.AreEqual(2, options.ParseErrors.Count);
            Assert.IsTrue(options.ParseErrors.Any(error => error.Contains("--replace", StringComparison.Ordinal)));
            Assert.IsTrue(options.ParseErrors.Any(error => error.Contains("--bogus", StringComparison.Ordinal)));
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        [DataRow("--replace=--bogus", "--bogus", "--replace")]
        [DataRow("-r=-bogus", "-bogus", "--replace")]
        [DataRow("-?r=-bogus", "-bogus", "--replace")]
        public void Parse_WithOptionLikeInvalidAttachedBooleanValue_ReportsSingleErrorWithoutDuplicateUnknownOption(
            string argument,
            string expectedValue,
            string expectedOptionName)
        {
            var options = CliOptions.ParseForCli([argument, "photo.jpg"]);
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                expectedValue,
                expectedOptionName);

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.AreEqual(expectedError, options.ParseErrors[0]);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithInvalidBooleanAndZeroWidth_ReportsBothErrors()
        {
            var options = CliOptions.ParseForCli(["--replace=maybe", "--width", "0", "photo.jpg"]);

            Assert.AreEqual(2, options.ParseErrors.Count);
            Assert.IsTrue(options.ParseErrors.Any(error => error.Contains("--replace", StringComparison.Ordinal)));
            CollectionAssert.Contains(options.ParseErrors.ToList(), Resources.CLI_ErrorZeroDimensions);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithZeroWidthAndUnparsableHeight_DoesNotReportSpuriousZeroDimensionsError()
        {
            var options = CliOptions.ParseForCli(["--width", "0", "--height", "abc", "photo.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.IsFalse(options.ParseErrors.Contains(Resources.CLI_ErrorZeroDimensions));
            Assert.AreEqual(0.0, options.Width);
            Assert.IsNull(options.Height);
        }

        [TestMethod]
        public void Parse_WithFirstArgumentMatchingExecutableName_StillDetectsInvalidBundledBoolean()
        {
            var exeName = new ImageResizerRootCommand().Name;
            var invalidToken = $"-rr=maybe\\{exeName}";
            var options = CliOptions.ParseForCli([invalidToken, "photo.jpg"]);
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                $"maybe\\{exeName}",
                "--replace");

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.AreEqual(expectedError, options.ParseErrors[0]);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithResponseFileNamedAfterExecutable_PreservesInvalidBooleanGreedyBundleAndDoubleDash()
        {
            var exeName = new ImageResizerRootCommand().Name;
            using var directory = new TestDirectory();
            var responseFile = Path.Combine(directory, exeName);

            File.WriteAllLines(responseFile, ["-?r=maybe", "photo.jpg"]);
            var invalidBoolOptions = CliOptions.ParseForCli(["@" + responseFile]);
            Assert.AreEqual(1, invalidBoolOptions.ParseErrors.Count);
            StringAssert.Contains(invalidBoolOptions.ParseErrors[0], "--replace");
            Assert.IsNull(invalidBoolOptions.Replace);

            File.WriteAllLines(responseFile, ["-?d", "-rphoto.jpg", "photo.jpg"]);
            var greedyBundleOptions = CliOptions.ParseForCli(["@" + responseFile]);
            Assert.AreEqual(0, greedyBundleOptions.ParseErrors.Count);
            Assert.IsTrue(greedyBundleOptions.ShowHelp);
            Assert.AreEqual("-rphoto.jpg", greedyBundleOptions.DestinationDirectory);
            Assert.IsNull(greedyBundleOptions.Replace);
            Assert.AreEqual(1, greedyBundleOptions.Files.Count);
            Assert.AreEqual("photo.jpg", greedyBundleOptions.Files.Single());

            File.WriteAllLines(responseFile, ["--", "--photo.jpg"]);
            var escapedOptions = CliOptions.ParseForCli(["@" + responseFile]);
            Assert.AreEqual(0, escapedOptions.ParseErrors.Count);
            Assert.AreEqual(1, escapedOptions.Files.Count);
            Assert.AreEqual("--photo.jpg", escapedOptions.Files.Single());

            File.WriteAllText(responseFile, string.Empty);
            var emptyOptions = CliOptions.ParseForCli(["@" + responseFile]);
            Assert.AreEqual(0, emptyOptions.ParseErrors.Count);
            Assert.AreEqual(0, emptyOptions.Files.Count);
        }

        [TestMethod]
        [DataRow("-=--replace=maybe")]
        [DataRow("-:--replace=maybe")]
        public void Parse_WithDashSeparatorPrefixedOptionLikeValueAfterGreedyOption_DoesNotReportFalsePositive(string value)
        {
            CliOptions[] results =
            [
                CliOptions.ParseForCli(["--filename", value, "photo.jpg"]),
                CliOptions.Parse(["--filename", value, "photo.jpg"]),
            ];

            foreach (var options in results)
            {
                Assert.AreEqual(0, options.ParseErrors.Count);
                Assert.AreEqual(value, options.FileName);
                Assert.IsNull(options.Replace);
                Assert.AreEqual(1, options.Files.Count);
                Assert.AreEqual("photo.jpg", options.Files.Single());
            }
        }

        [TestMethod]
        public void Parse_LenientModeWithDashSeparatorPrefixedBooleanLikeToken_DoesNotReportFalsePositive()
        {
            var options = CliOptions.Parse(["-=--replace=maybe", "photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.IsNull(options.Replace);
            CollectionAssert.Contains(options.Files.ToList(), "--replace=maybe");
            CollectionAssert.Contains(options.Files.ToList(), "photo.jpg");
        }

        [TestMethod]
        [DataRow("-r-bogus")]
        [DataRow("-r-d")]
        [DataRow("-r--")]
        public void Parse_WithInvalidShortBundleContainingDashRemainder_ReportsSingleErrorForOriginalToken(string argument)
        {
            var options = CliOptions.ParseForCli([argument, "photo.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], argument);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithUnknownOptionAndInvalidShortBundleContainingDashRemainder_ReportsBothWithoutDuplicateRemainder()
        {
            var options = CliOptions.ParseForCli(["--bogus", "-r-d", "photo.jpg"]);

            Assert.AreEqual(2, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "--bogus");
            StringAssert.Contains(options.ParseErrors[1], "-r-d");
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithInvalidShortBundleAndEscapedMatchingFile_ReportsOnlyInvalidBundle()
        {
            var options = CliOptions.ParseForCli(["-r-bogus", "--", "-bogus"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "-r-bogus");
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithPriorParseErrorAndInvalidShortBundle_ReportsBothErrorsAndClearsBoolean()
        {
            var options = CliOptions.ParseForCli(["--width", "abc", "-rphoto.jpg", "photo.jpg"]);

            Assert.AreEqual(2, options.ParseErrors.Count);
            Assert.IsTrue(options.ParseErrors.Any(error => error.Contains("-rphoto.jpg", StringComparison.Ordinal)));
            Assert.IsNull(options.Width);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithInvalidBooleanAndInvalidHelpBundle_ReportsBothErrorsAndClearsBothFlags()
        {
            var options = CliOptions.ParseForCli(["--replace=maybe", "-?photo.jpg", "photo.jpg"]);

            Assert.AreEqual(2, options.ParseErrors.Count);
            Assert.IsTrue(options.ParseErrors.Any(error => error.Contains("--replace", StringComparison.Ordinal)));
            Assert.IsTrue(options.ParseErrors.Any(error => error.Contains("-?photo.jpg", StringComparison.Ordinal)));
            Assert.IsNull(options.Replace);
            Assert.IsFalse(options.ShowHelp);
        }

        [TestMethod]
        public void Parse_WithEmptyAttachedBooleanFollowedByFalse_ReturnsError()
        {
            var options = CliOptions.ParseForCli(["--replace=", "false", "photo.jpg"]);
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                string.Empty,
                "--replace");

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.AreEqual(expectedError, options.ParseErrors[0]);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithValidThenInvalidDuplicateBoolean_ReturnsErrorAndClearsBoolean()
        {
            var options = CliOptions.ParseForCli(["--replace=false", "--replace=maybe", "photo.jpg"]);
            var expectedError = string.Format(
                CultureInfo.InvariantCulture,
                _invalidEnumValueFormat.Value,
                "maybe",
                "--replace");

            Assert.AreEqual(1, options.ParseErrors.Count);
            Assert.AreEqual(expectedError, options.ParseErrors[0]);
            Assert.IsNull(options.Replace);
        }

        [TestMethod]
        public void Parse_WithBareBooleanFollowedByNonBooleanToken_TreatsTokenAsFile()
        {
            var options = CliOptions.ParseForCli(["--replace", "maybe", "photo.jpg"]);

            Assert.AreEqual(0, options.ParseErrors.Count);
            Assert.AreEqual(true, options.Replace);
            CollectionAssert.AreEqual(_bareBooleanFallbackFiles, options.Files.ToList());
        }

        [TestMethod]
        public void Parse_WithLowercaseAttachedFalseBundle_MatchesFitShortOptionPrecedence()
        {
            var options = CliOptions.ParseForCli(["-rfalse", "photo.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
            StringAssert.Contains(options.ParseErrors[0], "alse");
            Assert.IsNull(options.Fit);
        }

        [TestMethod]
        public void Parse_WithNegativeWidth_ReturnsError()
        {
            var options = CliOptions.Parse(["--width", "-100", "--height", "100", "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
        }

        [TestMethod]
        [DataRow("NaN")]
        [DataRow("Infinity")]
        [DataRow("-Infinity")]
        public void Parse_WithNonFiniteDimension_ReturnsError(string value)
        {
            var options = CliOptions.Parse(["--width", value, "--height", "100", "test.jpg"]);

            Assert.IsTrue(options.ParseErrors.Count > 0);
        }

        [TestMethod]
        public void Parse_WithBothCustomDimensionsZero_ReturnsError()
        {
            var options = CliOptions.Parse(["--width", "0", "--height", "0", "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
        }

        [TestMethod]
        public void Parse_WithOnlyZeroWidth_ReturnsError()
        {
            var options = CliOptions.Parse(["--width", "0", "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
        }

        [TestMethod]
        public void Parse_WithDimensionAboveInt32Range_ReturnsError()
        {
            var options = CliOptions.Parse(["--width", "2147483648", "--height", "100", "test.jpg"]);

            Assert.AreEqual(1, options.ParseErrors.Count);
        }

        [TestMethod]
        [DataRow("en-US")]
        [DataRow("en-HK")]
        public void Parse_WithGroupedDimensionAboveInt32Range_ReturnsError(string cultureName)
        {
            var originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

                var options = CliOptions.Parse(["--width", "2,147,483,648", "--height", "100", "test.jpg"]);

                Assert.AreEqual(1, options.ParseErrors.Count);
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        private static bool? GetNullableBoolOption(CliOptions options, string propertyName)
            => propertyName switch
            {
                nameof(CliOptions.ShrinkOnly) => options.ShrinkOnly,
                nameof(CliOptions.Replace) => options.Replace,
                nameof(CliOptions.IgnoreOrientation) => options.IgnoreOrientation,
                nameof(CliOptions.RemoveMetadata) => options.RemoveMetadata,
                nameof(CliOptions.KeepDateModified) => options.KeepDateModified,
                nameof(CliOptions.ProgressLines) => options.ProgressLines,
                _ => throw new ArgumentOutOfRangeException(nameof(propertyName), propertyName, "Unknown boolean CLI option."),
            };
    }
}
