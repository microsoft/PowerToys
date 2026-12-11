// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI.Palettes;

namespace Microsoft.CmdPal.Ext.WindowsPalettes;

// Command Palette icons have no font-family field, so PaletteIconData.FontFamily can't be passed through;
// glyphs render with Command Palette's default icon font. IconOverlay has no Command Palette equivalent.
internal static class WupIconAdapter
{
    private const int MaxComparableIconBytes = 1024 * 1024;
    private const int ComparisonBufferSize = 4096;
    private static readonly TimeSpan BitmapEncodeTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StreamComparisonTimeout = TimeSpan.FromMilliseconds(150);

    internal static bool AreEquivalent(PaletteIconData? previous, PaletteIconData? current)
    {
        if (Equals(previous, current))
        {
            return true;
        }

        if (previous is null || current is null)
        {
            return false;
        }

        // Compare in the same order as Create.
        var previousGlyph = previous.IconGlyph;
        var currentGlyph = current.IconGlyph;
        if (!string.IsNullOrEmpty(previousGlyph) || !string.IsNullOrEmpty(currentGlyph))
        {
            return string.Equals(previousGlyph, currentGlyph, StringComparison.Ordinal);
        }

        var previousUri = previous.IconUri;
        var currentUri = current.IconUri;
        if (previousUri is not null || currentUri is not null)
        {
            return string.Equals(previousUri?.ToString(), currentUri?.ToString(), StringComparison.Ordinal);
        }

        var previousStream = previous.ImageStreamReference;
        var currentStream = current.ImageStreamReference;
        if (previousStream is not null || currentStream is not null)
        {
            return Equals(previousStream, currentStream) ||
                (previousStream is not null && currentStream is not null && HaveSameStreamContent(previousStream, currentStream));
        }

        return TryGetBitmap(previous) is { } bitmap && Equals(bitmap, TryGetBitmap(current));
    }

    private static bool HaveSameStreamContent(IRandomAccessStreamReference previous, IRandomAccessStreamReference current)
    {
        // A provider can wrap the same icon bytes in a new stream on every query. Bound the
        // comparison so slow or unusually large icons do not hold up the result list.
        using var cancellation = new CancellationTokenSource(StreamComparisonTimeout);
        var token = cancellation.Token;
        try
        {
            return Task.Run(() => CompareStreamsAsync(previous, current, token), token)
                .WaitAsync(token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            WupDiagnostics.Write($"Could not compare icon streams: 0x{ex.HResult:X8} {ex.Message}");
            return false;
        }
    }

    private static async Task<bool> CompareStreamsAsync(
        IRandomAccessStreamReference previous,
        IRandomAccessStreamReference current,
        CancellationToken cancellationToken)
    {
        using var left = await previous.OpenReadAsync().AsTask().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        using var right = await current.OpenReadAsync().AsTask().ConfigureAwait(false);
        var size = left.Size;
        if (size != right.Size || size > MaxComparableIconBytes)
        {
            return false;
        }

        using var leftStream = left.AsStreamForRead();
        using var rightStream = right.AsStreamForRead();
        using var leftBuffer = MemoryPool<byte>.Shared.Rent(ComparisonBufferSize);
        using var rightBuffer = MemoryPool<byte>.Shared.Rent(ComparisonBufferSize);
        for (var remaining = (int)size; remaining > 0;)
        {
            var count = Math.Min(remaining, ComparisonBufferSize);
            var leftChunk = leftBuffer.Memory[..count];
            var rightChunk = rightBuffer.Memory[..count];
            await leftStream.ReadExactlyAsync(leftChunk, cancellationToken).ConfigureAwait(false);
            await rightStream.ReadExactlyAsync(rightChunk, cancellationToken).ConfigureAwait(false);
            if (!leftChunk.Span.SequenceEqual(rightChunk.Span))
            {
                return false;
            }

            remaining -= count;
        }

        return true;
    }

    internal static IconInfo Create(PaletteIconData? icon, bool trimTransparentPadding = false)
    {
        if (icon is null)
        {
            return new IconInfo(string.Empty);
        }

        if (!string.IsNullOrEmpty(icon.IconGlyph))
        {
            return new IconInfo(icon.IconGlyph);
        }

        if (icon.IconUri is not null)
        {
            return new IconInfo(icon.IconUri.ToString());
        }

        if (icon.ImageStreamReference is not null)
        {
            return new IconInfo(new IconData(icon.ImageStreamReference));
        }

        if (TryGetBitmap(icon) is { } bitmap)
        {
            return FromBitmap(bitmap, trimTransparentPadding) ?? new IconInfo(string.Empty);
        }

        return new IconInfo(string.Empty);
    }

    private static SoftwareBitmap? TryGetBitmap(PaletteIconData icon)
    {
        try
        {
            return icon.Bitmap;
        }
        catch (Exception ex)
        {
            WupDiagnostics.Write($"Failed to read bitmap icon: 0x{ex.HResult:X8} {ex.Message}");
            return null;
        }
    }

    internal static IconInfo? FromBitmap(SoftwareBitmap bitmap, bool trimTransparentPadding)
    {
        try
        {
            var encode = Task.Run(async () =>
            {
                using var converted = bitmap.BitmapPixelFormat == BitmapPixelFormat.Bgra8 &&
                    bitmap.BitmapAlphaMode != BitmapAlphaMode.Straight
                        ? null
                        : SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                var source = converted ?? bitmap;
                var stream = new InMemoryRandomAccessStream();
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetSoftwareBitmap(source);
                if (trimTransparentPadding)
                {
                    encoder.BitmapTransform.Bounds = GetContentBounds(source);
                }

                await encoder.FlushAsync();
                stream.Seek(0);
                return new IconInfo(new IconData(RandomAccessStreamReference.CreateFromStream(stream)));
            });
            return encode.Wait(BitmapEncodeTimeout) ? encode.Result : null;
        }
        catch (Exception ex)
        {
            WupDiagnostics.Write($"Failed to convert bitmap icon: 0x{ex.HResult:X8} {ex.Message}");
            return null;
        }
    }

    private static BitmapBounds GetContentBounds(SoftwareBitmap bitmap)
    {
        var width = bitmap.PixelWidth;
        var height = bitmap.PixelHeight;
        if (bitmap.BitmapAlphaMode == BitmapAlphaMode.Ignore)
        {
            return new BitmapBounds { Width = (uint)width, Height = (uint)height };
        }

        var pixels = new byte[checked(width * height * 4)];
        bitmap.CopyToBuffer(pixels.AsBuffer());
        var minX = width;
        var minY = height;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (pixels[(((y * width) + x) * 4) + 3] == 0)
                {
                    continue;
                }

                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        }

        return maxX < 0
            ? new BitmapBounds { Width = (uint)width, Height = (uint)height }
            : new BitmapBounds
            {
                X = (uint)minX,
                Y = (uint)minY,
                Width = (uint)(maxX - minX + 1),
                Height = (uint)(maxY - minY + 1),
            };
    }
}
