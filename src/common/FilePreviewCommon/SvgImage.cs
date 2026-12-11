// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

using Cimbalino.Resvg;

namespace Microsoft.PowerToys.FilePreviewCommon
{
    /// <summary>
    /// An SVG image that can be rendered at any size.
    /// </summary>
    /// <remarks>
    /// External files are never loaded: only images embedded as data URLs are drawn, and scripts never run.
    /// An image can be rendered any number of times; dispose it to release its native memory.
    /// </remarks>
    public sealed partial class SvgImage : IDisposable
    {
        private readonly ResvgDocument _document;

        private SvgImage(ResvgDocument document)
        {
            _document = document;
        }

        /// <summary>
        /// Gets the image's own size, in CSS pixels (1/96 inch).
        /// </summary>
        public SizeF Size => new(_document.Width, _document.Height);

        /// <summary>
        /// Loads an SVG or SVGZ image.
        /// </summary>
        /// <param name="stream">The image.</param>
        /// <returns>The loaded image. Dispose it when no longer needed.</returns>
        /// <exception cref="InvalidDataException">The stream is not a valid SVG image.</exception>
        public static SvgImage Load(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream);

            try
            {
                return new SvgImage(ResvgDocument.Load(stream));
            }
            catch (ResvgException ex)
            {
                throw new InvalidDataException(ex.Message, ex);
            }
        }

        /// <summary>
        /// Loads an SVG or SVGZ image and renders it scaled to fit within <paramref name="maxWidth"/> × <paramref name="maxHeight"/>.
        /// </summary>
        /// <param name="stream">The image.</param>
        /// <param name="maxWidth">The largest width in pixels.</param>
        /// <param name="maxHeight">The largest height in pixels.</param>
        /// <returns>A 32bpp ARGB bitmap with the image's aspect ratio.</returns>
        /// <exception cref="InvalidDataException">The stream is not a valid SVG image.</exception>
        /// <exception cref="ArgumentException">The size is invalid.</exception>
        public static Bitmap FromStream(Stream stream, int maxWidth, int maxHeight)
        {
            using SvgImage image = Load(stream);
            return image.Render(maxWidth, maxHeight);
        }

        /// <summary>
        /// Gets the size <see cref="Render"/> produces: the image scaled to fit within <paramref name="maxWidth"/> × <paramref name="maxHeight"/>, keeping its aspect ratio.
        /// </summary>
        /// <param name="maxWidth">The largest width in pixels.</param>
        /// <param name="maxHeight">The largest height in pixels.</param>
        /// <returns>The fitted size, at least 1 × 1 pixel.</returns>
        /// <exception cref="ArgumentException">The size is invalid.</exception>
        public Size GetFitSize(int maxWidth, int maxHeight) => _document.GetFitSize(maxWidth, maxHeight);

        /// <summary>
        /// Renders the image scaled to fit within <paramref name="maxWidth"/> × <paramref name="maxHeight"/>, keeping its aspect ratio.
        /// </summary>
        /// <param name="maxWidth">The largest width in pixels.</param>
        /// <param name="maxHeight">The largest height in pixels.</param>
        /// <returns>A 32bpp ARGB bitmap of the size <see cref="GetFitSize"/> returns.</returns>
        /// <exception cref="InvalidDataException">The image could not be rendered.</exception>
        /// <exception cref="ArgumentException">The size is invalid.</exception>
        public unsafe Bitmap Render(int maxWidth, int maxHeight)
        {
            Size size = GetFitSize(maxWidth, maxHeight);
            var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            try
            {
                BitmapData data = bitmap.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    // Render straight into the bitmap's memory. Format32bppArgb is BGRA in memory with straight alpha.
                    var pixels = new Span<byte>((void*)data.Scan0, data.Stride * size.Height);
                    _document.RenderToFit(pixels, maxWidth, maxHeight, data.Stride, ResvgPixelFormat.Bgra8888, ResvgAlphaMode.Straight);
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }

                return bitmap;
            }
            catch (ResvgException ex)
            {
                bitmap.Dispose();
                throw new InvalidDataException(ex.Message, ex);
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Releases the image's native memory.
        /// </summary>
        public void Dispose() => _document.Dispose();
    }
}
