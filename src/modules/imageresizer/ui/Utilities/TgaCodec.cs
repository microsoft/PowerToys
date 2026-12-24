// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ImageResizer.Utilities
{
    internal static class TgaCodec
    {
        private const int HeaderSize = 18;
        private const byte ImageTypeUncompressedTrueColor = 2;
        private const byte ImageTypeUncompressedGrayscale = 3;
        private const byte ImageTypeRleTrueColor = 10;
        private const byte ImageTypeRleGrayscale = 11;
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
                throw new InvalidDataException("TGA image has invalid dimensions.");
            }

            if (colorMapType != 0)
            {
                throw new NotSupportedException($"Color-mapped TGA images (colorMapType={colorMapType}) are not supported.");
            }

            bool isRle = imageType is ImageTypeRleTrueColor or ImageTypeRleGrayscale;
            bool isGrayscale = imageType is ImageTypeUncompressedGrayscale or ImageTypeRleGrayscale;
            bool isTrueColor = imageType is ImageTypeUncompressedTrueColor or ImageTypeRleTrueColor;

            if (!isGrayscale && !isTrueColor)
            {
                throw new NotSupportedException($"Unsupported TGA image type: {imageType}.");
            }

            if (isGrayscale && bitsPerPixel != 8)
            {
                throw new NotSupportedException($"Unsupported grayscale TGA bit depth: {bitsPerPixel}.");
            }

            if (isTrueColor && bitsPerPixel is not (16 or 24 or 32))
            {
                throw new NotSupportedException($"Unsupported true-color TGA bit depth: {bitsPerPixel}.");
            }

            byte[] imageId = null;
            if (idLength > 0)
            {
                imageId = new byte[idLength];
                ReadExactlyOrThrow(stream, imageId, 0, idLength);
            }

            int bytesPerPixel = bitsPerPixel / 8;
            long pixelCountLong = (long)width * height;
            if (pixelCountLong > MaxDecodedBytes / 4)
            {
                throw new InvalidDataException("TGA image dimensions exceed supported maximum size.");
            }

            int pixelCount = (int)pixelCountLong;
            long rawByteCount = pixelCountLong * bytesPerPixel;
            if (stream.CanSeek)
            {
                long remainingBytes = stream.Length - stream.Position;
                if (!isRle && remainingBytes < rawByteCount)
                {
                    throw new InvalidDataException("Unexpected end of TGA stream.");
                }

                if (isRle && remainingBytes < 1 + bytesPerPixel)
                {
                    throw new InvalidDataException("Unexpected end of stream while decoding RLE TGA data.");
                }
            }

            int alphaBits = descriptor & 0x0F;
            bool topOrigin = (descriptor & 0x20) != 0;
            bool rightOrigin = (descriptor & 0x10) != 0;
            bool hasAlpha = (bitsPerPixel == 32 || bitsPerPixel == 16) && alphaBits > 0;

            var rawPixels = new byte[(int)rawByteCount];
            if (isRle)
            {
                DecodeRle(stream, rawPixels, pixelCount, bytesPerPixel);
            }
            else
            {
                ReadExactlyOrThrow(stream, rawPixels, 0, rawPixels.Length);
            }

            var bgra = new byte[pixelCount * 4];
            for (int y = 0; y < height; y++)
            {
                int dstY = topOrigin ? y : (height - 1 - y);
                for (int x = 0; x < width; x++)
                {
                    int dstX = rightOrigin ? (width - 1 - x) : x;
                    int srcOffset = ((y * width) + x) * bytesPerPixel;
                    int dstOffset = ((dstY * width) + dstX) * 4;

                    ConvertPixelToBgra(rawPixels, srcOffset, bgra, dstOffset, bitsPerPixel, isGrayscale, hasAlpha);
                }
            }

            return new TgaImage(width, height, bgra, hasAlpha, imageId);
        }

        public static void ValidateDimensions(int width, int height)
        {
            if (width <= 0 || height <= 0 || width > ushort.MaxValue || height > ushort.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "TGA dimensions must be between 1 and 65535.");
            }

            if ((long)width * height > MaxDecodedBytes / 4)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "TGA image dimensions exceed supported maximum size.");
            }
        }

        public static void Encode(Stream stream, int width, int height, byte[] bgraPixels, bool includeAlpha, byte[] imageId = null)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentNullException.ThrowIfNull(bgraPixels);

            ValidateDimensions(width, height);

            if (imageId is { Length: > byte.MaxValue })
            {
                throw new ArgumentOutOfRangeException(nameof(imageId), "TGA Image ID length must not exceed 255 bytes.");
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

        private static void DecodeRle(Stream stream, byte[] destination, int pixelCount, int bytesPerPixel)
        {
            var pixelBuffer = new byte[bytesPerPixel];
            int decodedPixels = 0;

            while (decodedPixels < pixelCount)
            {
                int packetHeader = stream.ReadByte();
                if (packetHeader < 0)
                {
                    throw new InvalidDataException("Unexpected end of stream while decoding RLE TGA data.");
                }

                int count = (packetHeader & 0x7F) + 1;
                if (decodedPixels + count > pixelCount)
                {
                    throw new InvalidDataException("RLE packet exceeds TGA image pixel count.");
                }

                if ((packetHeader & 0x80) != 0)
                {
                    ReadExactlyOrThrow(stream, pixelBuffer, 0, bytesPerPixel);
                    for (int i = 0; i < count; i++)
                    {
                        System.Buffer.BlockCopy(pixelBuffer, 0, destination, (decodedPixels + i) * bytesPerPixel, bytesPerPixel);
                    }
                }
                else
                {
                    ReadExactlyOrThrow(stream, destination, decodedPixels * bytesPerPixel, count * bytesPerPixel);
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
                    throw new InvalidDataException("Unexpected end of TGA stream.");
                }

                totalRead += bytesRead;
            }
        }
    }
}
