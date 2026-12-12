// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Graphics.Imaging;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public class IconPathConverterTests
{
    [TestMethod]
    [Timeout(5_000)]
    public void IndexedShellIconIsPreparedAsSoftwareBitmap()
    {
        var shell32Path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "SHELL32.DLL");

        using var prepared = IconPathConverter.Prepare($"{shell32Path},0", null, 32);

        Assert.AreEqual(IconPathConverter.PreparedIconKind.Binary, prepared.Kind);
        Assert.IsNotNull(prepared.SoftwareBitmap);
        var bitmap = prepared.SoftwareBitmap;
        Assert.IsTrue(bitmap.PixelWidth > 0);
        Assert.IsTrue(bitmap.PixelHeight > 0);
        Assert.AreEqual(BitmapPixelFormat.Bgra8, bitmap.BitmapPixelFormat);
        Assert.AreEqual(BitmapAlphaMode.Premultiplied, bitmap.BitmapAlphaMode);
    }

    [TestMethod]
    public void PreparedBinaryIconTransfersSoftwareBitmapOwnership()
    {
        using var bitmap = new SoftwareBitmap(
            BitmapPixelFormat.Bgra8,
            1,
            1,
            BitmapAlphaMode.Premultiplied);
        using var prepared = IconPathConverter.PreparedIcon.FromBinary(bitmap);

        var transferred = prepared.TakeSoftwareBitmap();
        prepared.Dispose();

        Assert.IsNotNull(transferred);
        Assert.AreSame(bitmap, transferred);
        Assert.AreEqual(1, transferred.PixelWidth);
    }

    [TestMethod]
    public void UriAndInvalidTextPreparationPreserveConverterFallbacks()
    {
        using var svg = IconPathConverter.Prepare("ms-appx:///Assets/icon.svg", null, 20);
        Assert.AreEqual(IconPathConverter.PreparedIconKind.SvgUri, svg.Kind);
        Assert.AreEqual(20, svg.TargetSize);

        using var invalidText = IconPathConverter.Prepare("not a glyph", "Custom Font", 24);
        Assert.AreEqual(IconPathConverter.PreparedIconKind.Glyph, invalidText.Kind);
        Assert.AreEqual("\u25CC", invalidText.Glyph);
        Assert.AreEqual("Segoe UI", invalidText.FontFamily);

        using var relativeText = IconPathConverter.Prepare("not-a-glyph", null, 24);
        Assert.AreEqual(IconPathConverter.PreparedIconKind.Glyph, relativeText.Kind);
        Assert.AreEqual("\u25CC", relativeText.Glyph);
    }

    [TestMethod]
    [DataRow("https://example.com/photo.jpg")]
    [DataRow("http://example.com/image?id=42")]
    [DataRow("ms-appx:///Assets/image.png")]
    public void BitmapUriDecodeSizeDependsOnPlacement(string uri)
    {
        using var icon = IconPathConverter.Prepare(uri, null, 64);
        using var preview = IconPathConverter.Prepare(uri, null, 512, decodeMode: ImageDecodeMode.Preview);
        using var original = IconPathConverter.Prepare(uri, null, 256, decodeMode: ImageDecodeMode.Original);

        Assert.AreEqual(64, icon.TargetSize);
        Assert.AreEqual(IconPathConverter.PreparedIconKind.BitmapUri, preview.Kind);
        Assert.AreEqual(256, preview.TargetSize);
        Assert.AreEqual(0, original.TargetSize);
    }

    [TestMethod]
    public void OriginalDecodeAppliesOnlyToBitmapUris()
    {
        using var bitmap = IconPathConverter.Prepare(@"C:\Images\photo.jpg", null, 256, decodeMode: ImageDecodeMode.Original);
        Assert.AreEqual(IconPathConverter.PreparedIconKind.BitmapUri, bitmap.Kind);
        Assert.AreEqual(0, bitmap.TargetSize);

        using var svg = IconPathConverter.Prepare("ms-appx:///Assets/icon.svg", null, 256, decodeMode: ImageDecodeMode.Original);
        Assert.AreEqual(IconPathConverter.PreparedIconKind.SvgUri, svg.Kind);
        Assert.AreEqual(256, svg.TargetSize);

        using var glyph = IconPathConverter.Prepare("\uE700", null, 256, decodeMode: ImageDecodeMode.Original);
        Assert.AreEqual(IconPathConverter.PreparedIconKind.Glyph, glyph.Kind);
        Assert.AreEqual(256, glyph.TargetSize);

        using var previewSvg = IconPathConverter.Prepare("https://example.com/icon.svg", null, 64, decodeMode: ImageDecodeMode.Preview);
        Assert.AreEqual(64, previewSvg.TargetSize);
    }

    [TestMethod]
    public void FallbackPreparationPreservesCandidateOrderAndFontSettings()
    {
        using var prepared = IconPathConverter.PrepareFirstAvailable(
            ["\uE700", "\uE701"],
            "Custom Font",
            24);

        Assert.AreEqual(IconPathConverter.PreparedIconKind.Glyph, prepared.Kind);
        Assert.AreEqual("\uE700", prepared.Glyph);
        Assert.AreEqual("Custom Font", prepared.FontFamily);
        Assert.AreEqual(24, prepared.TargetSize);
    }

    [DataTestMethod]
    [DataRow(".ico")]
    [DataRow(".png")]
    [DataRow(".svg")]
    public void MissingImageFileDoesNotHideFallback(string extension)
    {
        var missingPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}{extension}");
        using var prepared = IconPathConverter.PrepareFirstAvailable([missingPath, "\uE700"], null, 20);

        Assert.AreEqual(IconPathConverter.PreparedIconKind.Glyph, prepared.Kind);
        Assert.AreEqual("\uE700", prepared.Glyph);
    }

    [TestMethod]
    public void EmptyAndPlaceholderPreparationsDoNotHideFallback()
    {
        using var prepared = IconPathConverter.PrepareFirstAvailable(
            [string.Empty, "|AppIcon|", "not a glyph", "\u25CC"],
            "Custom Font",
            20);

        Assert.AreEqual(IconPathConverter.PreparedIconKind.Glyph, prepared.Kind);
        Assert.AreEqual("\u25CC", prepared.Glyph);
        Assert.AreEqual("Custom Font", prepared.FontFamily);
    }

    [TestMethod]
    public void FallbackPreparationPreservesNonFileUris()
    {
        const string uri = "ms-appx:///Assets/icon.svg";
        using var prepared = IconPathConverter.PrepareFirstAvailable(["not a glyph", uri, "\uE700"], null, 24);

        Assert.AreEqual(IconPathConverter.PreparedIconKind.SvgUri, prepared.Kind);
        Assert.AreEqual(uri, prepared.Uri!.AbsoluteUri);
        Assert.AreEqual(24, prepared.TargetSize);
    }

    [TestMethod]
    public void FallbackPreparationReturnsEmptyWhenEveryCandidateFails()
    {
        var missingExecutable = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.exe");
        using var prepared = IconPathConverter.PrepareFirstAvailable(
            [missingExecutable, "|AppIcon|", "not a glyph"],
            null,
            20);

        Assert.AreEqual(IconPathConverter.PreparedIconKind.Empty, prepared.Kind);
    }

    [TestMethod]
    public void GeneratedInitialsDoNotShapeInSynchronousConverter()
    {
        using var prepared = IconPathConverter.Prepare(
            "|Initials|CP|#FF005FB8|#FF60CDFF|square|",
            null,
            20,
            ElementTheme.Dark);

        Assert.AreEqual(IconPathConverter.PreparedIconKind.Empty, prepared.Kind);
    }

    [TestMethod]
    public void ThemedInlineSvgProtocolIsPreparedAsThemeSpecificSvgData()
    {
        const string Icon = "|ThemedSvg|warning|<svg xmlns=\"http://www.w3.org/2000/svg\"><path fill=\"{{ThemeColor}}\"/><path fill=\"{{AccentColor}}\"/></svg>";

        using var prepared = IconPathConverter.Prepare(Icon, null, 20, ElementTheme.Dark);

        Assert.AreEqual(IconPathConverter.PreparedIconKind.SvgData, prepared.Kind);
        Assert.AreEqual(20, prepared.TargetSize);
        var svg = Encoding.UTF8.GetString(prepared.SvgData!);
        StringAssert.Contains(svg, "fill=\"#FFFFFF\"");
        StringAssert.Contains(svg, "fill=\"#FCE100\"");
    }

    [TestMethod]
    public void PlainInlineSvgProtocolDoesNotExpandPlaceholders()
    {
        const string Icon = "|Svg|<svg xmlns=\"http://www.w3.org/2000/svg\"><path fill=\"{{ThemeColor}}\"/><path fill=\"{{AccentColor}}\"/></svg>";

        using var prepared = IconPathConverter.Prepare(Icon, null, 20, ElementTheme.Dark);

        Assert.AreEqual(IconPathConverter.PreparedIconKind.SvgData, prepared.Kind);
        Assert.AreEqual(20, prepared.TargetSize);
        var svg = Encoding.UTF8.GetString(prepared.SvgData!);
        StringAssert.Contains(svg, "fill=\"{{ThemeColor}}\"");
        StringAssert.Contains(svg, "fill=\"{{AccentColor}}\"");
    }

    [TestMethod]
    public void InvalidSvgProtocolDoesNotFallThroughToGlyphParsing()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), $"CmdPal-{Guid.NewGuid():N}.svg");

        using var prepared = IconPathConverter.Prepare($"|Svg|{missingPath}", null, 20, ElementTheme.Light);

        Assert.AreEqual(IconPathConverter.PreparedIconKind.Empty, prepared.Kind);
    }
}
