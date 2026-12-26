// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace AdvancedPaste;

internal sealed record ClipboardSnapshot(string? Text, string? Html, IReadOnlyList<string> FilePaths, byte[]? BitmapBytes)
{
    internal static bool FitsDecodedBitmapBudget(uint width, uint height) =>
        width != 0 && height != 0 && (ulong)width * height <= 128UL * 1024 * 1024 / 4;

    internal static async Task<ClipboardSnapshot> FromViewAsync(DataPackageView content, bool encodeBitmapAsPng = false)
    {
        var text = content.Contains(StandardDataFormats.Text)
            ? await content.GetTextAsync().AsTask().ConfigureAwait(false)
            : null;
        var html = content.Contains(StandardDataFormats.Html)
            ? await content.GetHtmlFormatAsync().AsTask().ConfigureAwait(false)
            : null;
        string[] paths = content.Contains(StandardDataFormats.StorageItems)
            ? (await content.GetStorageItemsAsync().AsTask().ConfigureAwait(false)).Select(item => item.Path).ToArray()
            : [];

        byte[]? bitmapBytes = null;
        if (content.Contains(StandardDataFormats.Bitmap))
        {
            var reference = await content.GetBitmapAsync().AsTask().ConfigureAwait(false);
            using var randomAccessStream = await reference.OpenReadAsync().AsTask().ConfigureAwait(false);

            // The native writer accepts GDI+ images; WinRT bitmap streams can also contain WebP.
            using var png = encodeBitmapAsPng ? new InMemoryRandomAccessStream() : null;
            if (png is not null)
            {
                var decoder = await BitmapDecoder.CreateAsync(randomAccessStream);
                if (!FitsDecodedBitmapBudget(decoder.PixelWidth, decoder.PixelHeight))
                {
                    throw new InvalidDataException("The bitmap exceeds the decoded image size limit.");
                }

                using var pixels = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight);
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, png);
                encoder.SetSoftwareBitmap(pixels);
                await encoder.FlushAsync();
                png.Seek(0);
            }

            using var stream = (png ?? (IRandomAccessStream)randomAccessStream).AsStreamForRead();
            using var bitmap = new MemoryStream();
            await stream.CopyToAsync(bitmap).ConfigureAwait(false);
            bitmapBytes = bitmap.ToArray();
        }

        return new ClipboardSnapshot(text, html, paths, bitmapBytes);
    }
}
