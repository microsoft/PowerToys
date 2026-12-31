// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using ImageResizer.Properties;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ImageResizer.Utilities
{
    internal static class TgaCodec
    {
        private const int HeaderSize = 18;
        private const int FooterSize = 26;
        private const int MaxRlePacketPixels = 128;
        private const byte ImageTypeUncompressedTrueColor = 2;
        private const byte ImageTypeUncompressedGrayscale = 3;
        private const byte ImageTypeRleTrueColor = 10;
        private const byte ImageTypeRleGrayscale = 11;
        private static readonly byte[] FooterSignature = "TRUEVISION-XFILE.\0"u8.ToArray();
        internal const long MaxDecodedBytes = 256L * 1024 * 1024;

        public static bool IsTgaPath(string path)
            => string.Equals(Path.GetExtension(path), ".tga", StringComparison.OrdinalIgnoreCase);

        public static TgaImage Decode(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream);

            var header = new byte[HeaderSize];
            ReadExactlyOrThrow(stream, header, 0, HeaderSize);

            byte idLength = header[0];
            byte colorMapType = header[1];
            byte imageType = header[2];
            int width = header[12] | (header[13] << 8);
            int height = header[14] | (header[15] << 8);
            byte bitsPerPixel = header[16];
            byte descriptor = header[17];

            if (width <= 0 || height <= 0)
            {
                throw new InvalidDataException(Resources.Error_TgaInvalidDimensions);
            }

            if (colorMapType != 0)
            {
                throw new NotSupportedException(string.Format(CultureInfo.InvariantCulture, Resources.Error_TgaColorMappedNotSupported, colorMapType));
            }

            bool isRle = imageType is ImageTypeRleTrueColor or ImageTypeRleGrayscale;
            bool isGrayscale = imageType is ImageTypeUncompressedGrayscale or ImageTypeRleGrayscale;
            bool isTrueColor = imageType is ImageTypeUncompressedTrueColor or ImageTypeRleTrueColor;

            if (!isGrayscale && !isTrueColor)
            {
                throw new NotSupportedException(string.Format(CultureInfo.InvariantCulture, Resources.Error_TgaUnsupportedImageType, imageType));
            }

            if (isGrayscale && bitsPerPixel != 8)
            {
                throw new NotSupportedException(string.Format(CultureInfo.InvariantCulture, Resources.Error_TgaUnsupportedGrayscaleBitDepth, bitsPerPixel));
            }

            if (isTrueColor && bitsPerPixel is not (16 or 24 or 32))
            {
                throw new NotSupportedException(string.Format(CultureInfo.InvariantCulture, Resources.Error_TgaUnsupportedTrueColorBitDepth, bitsPerPixel));
            }

            long rasterEndOffset = stream.CanSeek ? stream.Length : long.MaxValue;
            bool hasFooter = false;
            bool footerHasMetadata = false;
            if (stream.CanSeek && stream.Length - stream.Position >= FooterSize)
            {
                long savedPosition = stream.Position;
                stream.Position = stream.Length - FooterSize;
                var footer = new byte[FooterSize];
                ReadExactlyOrThrow(stream, footer, 0, FooterSize);
                stream.Position = savedPosition;

                if (footer.AsSpan(8).SequenceEqual(FooterSignature))
                {
                    hasFooter = true;
                    uint extensionOffset = (uint)(footer[0] | (footer[1] << 8) | (footer[2] << 16) | (footer[3] << 24));
                    uint developerOffset = (uint)(footer[4] | (footer[5] << 8) | (footer[6] << 16) | (footer[7] << 24));
                    footerHasMetadata = extensionOffset != 0 || developerOffset != 0;

                    rasterEndOffset = stream.Length - FooterSize;
                    if (extensionOffset != 0 && extensionOffset < rasterEndOffset)
                    {
                        rasterEndOffset = extensionOffset;
                    }

                    if (developerOffset != 0 && developerOffset < rasterEndOffset)
                    {
                        rasterEndOffset = developerOffset;
                    }
                }
            }

            byte[] imageId = null;
            if (idLength > 0)
            {
                if (stream.CanSeek && rasterEndOffset - stream.Position < idLength)
                {
                    throw new InvalidDataException(Resources.Error_TgaUnexpectedEndOfStream);
                }

                imageId = new byte[idLength];
                ReadExactlyOrThrow(stream, imageId, 0, idLength);
            }

            int bytesPerPixel = bitsPerPixel / 8;
            long pixelCountLong = (long)width * height;
            if (pixelCountLong > MaxDecodedBytes / 4)
            {
                throw new InvalidDataException(Resources.Error_TgaDimensionsExceedMaxSize);
            }

            int pixelCount = (int)pixelCountLong;
            long rawByteCount = pixelCountLong * bytesPerPixel;
            if (stream.CanSeek)
            {
                long remainingRasterBytes = rasterEndOffset - stream.Position;
                if (!isRle && remainingRasterBytes < rawByteCount)
                {
                    throw new InvalidDataException(Resources.Error_TgaUnexpectedEndOfStream);
                }

                if (isRle)
                {
                    long minPacketCount = (pixelCountLong + MaxRlePacketPixels - 1) / MaxRlePacketPixels;
                    long minRleBytes = minPacketCount * (1L + bytesPerPixel);
                    if (remainingRasterBytes < minRleBytes)
                    {
                        throw new InvalidDataException(Resources.Error_TgaUnexpectedEndOfRleStream);
                    }
                }
            }

            int alphaBits = descriptor & 0x0F;
            bool topOrigin = (descriptor & 0x20) != 0;
            bool rightOrigin = (descriptor & 0x10) != 0;
            bool hasAlpha = (bitsPerPixel == 32 || bitsPerPixel == 16) && alphaBits > 0;

            var bgra = new byte[pixelCount * 4];
            if (isRle)
            {
                DecodeRleToBgra(stream, bgra, width, height, bytesPerPixel, bitsPerPixel, isGrayscale, hasAlpha, topOrigin, rightOrigin, rasterEndOffset);
            }
            else
            {
                DecodeUncompressedToBgra(stream, bgra, width, height, bytesPerPixel, bitsPerPixel, isGrayscale, hasAlpha, topOrigin, rightOrigin);
            }

            bool hasTrailingMetadata;
            if (stream.CanSeek)
            {
                hasTrailingMetadata = hasFooter
                    ? footerHasMetadata || stream.Position != stream.Length - FooterSize
                    : stream.Position < stream.Length;
            }
            else
            {
                hasTrailingMetadata = stream.ReadByte() != -1;
            }

            return new TgaImage(width, height, bgra, hasAlpha, imageId, hasTrailingMetadata);
        }

        public static void ValidateDimensions(int width, int height)
        {
            if (width <= 0 || height <= 0 || width > ushort.MaxValue || height > ushort.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(width), Resources.Error_TgaDimensionsOutOfRange);
            }

            if ((long)width * height > MaxDecodedBytes / 4)
            {
                throw new ArgumentOutOfRangeException(nameof(width), Resources.Error_TgaDimensionsExceedMaxSize);
            }
        }

        public static void Encode(Stream stream, int width, int height, byte[] bgraPixels, bool includeAlpha, byte[] imageId = null)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentNullException.ThrowIfNull(bgraPixels);

            ValidateDimensions(width, height);

            if (imageId is { Length: > byte.MaxValue })
            {
                throw new ArgumentOutOfRangeException(nameof(imageId), Resources.Error_TgaImageIdTooLong);
            }

            int expectedLength = checked(width * height * 4);
            if (bgraPixels.Length < expectedLength)
            {
                throw new ArgumentException("Pixel buffer is smaller than width * height * 4.", nameof(bgraPixels));
            }

            var header = new byte[HeaderSize];
            header[0] = (byte)(imageId?.Length ?? 0);
            header[2] = ImageTypeUncompressedTrueColor;
            header[12] = (byte)(width & 0xFF);
            header[13] = (byte)((width >> 8) & 0xFF);
            header[14] = (byte)(height & 0xFF);
            header[15] = (byte)((height >> 8) & 0xFF);
            header[16] = includeAlpha ? (byte)32 : (byte)24;
            header[17] = includeAlpha ? (byte)0x28 : (byte)0x20; // Top-left origin (+ 8 alpha bits for 32-bit)
            stream.Write(header, 0, HeaderSize);
            if (imageId is { Length: > 0 })
            {
                stream.Write(imageId, 0, imageId.Length);
            }

            if (includeAlpha)
            {
                stream.Write(bgraPixels, 0, expectedLength);
            }
            else
            {
                var rowBuffer = new byte[width * 3];
                for (int y = 0; y < height; y++)
                {
                    int srcRowOffset = y * width * 4;
                    for (int x = 0; x < width; x++)
                    {
                        int src = srcRowOffset + (x * 4);
                        int dst = x * 3;
                        rowBuffer[dst] = bgraPixels[src];
                        rowBuffer[dst + 1] = bgraPixels[src + 1];
                        rowBuffer[dst + 2] = bgraPixels[src + 2];
                    }

                    stream.Write(rowBuffer, 0, rowBuffer.Length);
                }
            }

            var footer = new byte[FooterSize];
            FooterSignature.CopyTo(footer, 8);
            stream.Write(footer, 0, FooterSize);
        }

        public static async Task EncodeAsPngStreamAsync(TgaImage image, IRandomAccessStream destination)
        {
            ArgumentNullException.ThrowIfNull(image);
            ArgumentNullException.ThrowIfNull(destination);

            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, destination);
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                image.HasAlpha ? BitmapAlphaMode.Straight : BitmapAlphaMode.Ignore,
                (uint)image.Width,
                (uint)image.Height,
                96.0,
                96.0,
                image.BgraPixels);
            await encoder.FlushAsync();
            destination.Seek(0);
        }

        private static void DecodeUncompressedToBgra(
            Stream stream,
            byte[] bgra,
            int width,
            int height,
            int bytesPerPixel,
            byte bitsPerPixel,
            bool isGrayscale,
            bool hasAlpha,
            bool topOrigin,
            bool rightOrigin)
        {
            var rowBuffer = new byte[width * bytesPerPixel];
            for (int y = 0; y < height; y++)
            {
                ReadExactlyOrThrow(stream, rowBuffer, 0, rowBuffer.Length);
                int dstY = topOrigin ? y : (height - 1 - y);
                for (int x = 0; x < width; x++)
                {
                    int dstX = rightOrigin ? (width - 1 - x) : x;
                    int srcOffset = x * bytesPerPixel;
                    int dstOffset = ((dstY * width) + dstX) * 4;
                    ConvertPixelToBgra(rowBuffer, srcOffset, bgra, dstOffset, bitsPerPixel, isGrayscale, hasAlpha);
                }
            }
        }

        private static void DecodeRleToBgra(
            Stream stream,
            byte[] bgra,
            int width,
            int height,
            int bytesPerPixel,
            byte bitsPerPixel,
            bool isGrayscale,
            bool hasAlpha,
            bool topOrigin,
            bool rightOrigin,
            long rasterEndOffset)
        {
            int pixelCount = width * height;
            long remainingRasterBytes = stream.CanSeek ? rasterEndOffset - stream.Position : long.MaxValue;
            var pixelBuffer = new byte[bytesPerPixel];
            var rawPacketBuffer = new byte[MaxRlePacketPixels * bytesPerPixel];
            var bgraPixel = new byte[4];
            int decodedPixels = 0;

            while (decodedPixels < pixelCount)
            {
                if (remainingRasterBytes < 1)
                {
                    throw new InvalidDataException(Resources.Error_TgaUnexpectedEndOfRleStream);
                }

                int packetHeader = stream.ReadByte();
                if (packetHeader < 0)
                {
                    throw new InvalidDataException(Resources.Error_TgaUnexpectedEndOfRleStream);
                }

                remainingRasterBytes -= 1;
                int count = (packetHeader & 0x7F) + 1;
                if (decodedPixels + count > pixelCount)
                {
                    throw new InvalidDataException(Resources.Error_TgaRlePacketExceedsPixelCount);
                }

                if ((packetHeader & 0x80) != 0)
                {
                    if (remainingRasterBytes < bytesPerPixel)
                    {
                        throw new InvalidDataException(Resources.Error_TgaUnexpectedEndOfRleStream);
                    }

                    ReadExactlyOrThrow(stream, pixelBuffer, 0, bytesPerPixel);
                    remainingRasterBytes -= bytesPerPixel;
                    ConvertPixelToBgra(pixelBuffer, 0, bgraPixel, 0, bitsPerPixel, isGrayscale, hasAlpha);
                    for (int i = 0; i < count; i++)
                    {
                        int pixelIndex = decodedPixels + i;
                        int y = pixelIndex / width;
                        int x = pixelIndex % width;
                        int dstY = topOrigin ? y : (height - 1 - y);
                        int dstX = rightOrigin ? (width - 1 - x) : x;
                        int dstOffset = ((dstY * width) + dstX) * 4;
                        bgra[dstOffset] = bgraPixel[0];
                        bgra[dstOffset + 1] = bgraPixel[1];
                        bgra[dstOffset + 2] = bgraPixel[2];
                        bgra[dstOffset + 3] = bgraPixel[3];
                    }
                }
                else
                {
                    int payloadBytes = count * bytesPerPixel;
                    if (remainingRasterBytes < payloadBytes)
                    {
                        throw new InvalidDataException(Resources.Error_TgaUnexpectedEndOfRleStream);
                    }

                    ReadExactlyOrThrow(stream, rawPacketBuffer, 0, payloadBytes);
                    remainingRasterBytes -= payloadBytes;
                    for (int i = 0; i < count; i++)
                    {
                        int pixelIndex = decodedPixels + i;
                        int y = pixelIndex / width;
                        int x = pixelIndex % width;
                        int dstY = topOrigin ? y : (height - 1 - y);
                        int dstX = rightOrigin ? (width - 1 - x) : x;
                        int dstOffset = ((dstY * width) + dstX) * 4;
                        ConvertPixelToBgra(rawPacketBuffer, i * bytesPerPixel, bgra, dstOffset, bitsPerPixel, isGrayscale, hasAlpha);
                    }
                }

                decodedPixels += count;
            }
        }

        private static void ConvertPixelToBgra(
            byte[] src,
            int srcOffset,
            byte[] dst,
            int dstOffset,
            byte bitsPerPixel,
            bool isGrayscale,
            bool hasAlpha)
        {
            if (isGrayscale)
            {
                byte gray = src[srcOffset];
                dst[dstOffset] = gray;
                dst[dstOffset + 1] = gray;
                dst[dstOffset + 2] = gray;
                dst[dstOffset + 3] = 255;
                return;
            }

            switch (bitsPerPixel)
            {
                case 16:
                    ushort packed = (ushort)(src[srcOffset] | (src[srcOffset + 1] << 8));
                    int b5 = packed & 0x1F;
                    int g5 = (packed >> 5) & 0x1F;
                    int r5 = (packed >> 10) & 0x1F;
                    dst[dstOffset] = (byte)((b5 << 3) | (b5 >> 2));
                    dst[dstOffset + 1] = (byte)((g5 << 3) | (g5 >> 2));
                    dst[dstOffset + 2] = (byte)((r5 << 3) | (r5 >> 2));
                    dst[dstOffset + 3] = hasAlpha ? ((packed & 0x8000) != 0 ? (byte)255 : (byte)0) : (byte)255;
                    break;
                case 24:
                    dst[dstOffset] = src[srcOffset];
                    dst[dstOffset + 1] = src[srcOffset + 1];
                    dst[dstOffset + 2] = src[srcOffset + 2];
                    dst[dstOffset + 3] = 255;
                    break;
                case 32:
                    dst[dstOffset] = src[srcOffset];
                    dst[dstOffset + 1] = src[srcOffset + 1];
                    dst[dstOffset + 2] = src[srcOffset + 2];
                    dst[dstOffset + 3] = hasAlpha ? src[srcOffset + 3] : (byte)255;
                    break;
            }
        }

        private static void ReadExactlyOrThrow(Stream stream, byte[] buffer, int offset, int count)
        {
            int totalRead = 0;
            while (totalRead < count)
            {
                int bytesRead = stream.Read(buffer, offset + totalRead, count - totalRead);
                if (bytesRead == 0)
                {
                    throw new InvalidDataException(Resources.Error_TgaUnexpectedEndOfStream);
                }

                totalRead += bytesRead;
            }
        }
    }
}
