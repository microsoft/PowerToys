// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.
using ManagedCommon;
using Microsoft.PowerToys.FilePreviewCommon;

namespace Microsoft.PowerToys.ThumbnailHandler.Svg
{
    /// <summary>
    /// SVG Thumbnail Provider.
    /// </summary>
    public class SvgThumbnailProvider : IDisposable
    {
        public SvgThumbnailProvider(string? filePath)
        {
            FilePath = filePath;

            if (FilePath != null && File.Exists(FilePath))
            {
                Stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read);
            }
        }

        /// <summary>
        /// Gets the file path to the file creating thumbnail for.
        /// </summary>
        public string? FilePath { get; private set; }

        /// <summary>
        /// Gets the stream object to access file.
        /// </summary>
        public Stream? Stream { get; private set; }

        /// <summary>
        ///  The maximum dimension (width or height) thumbnail we will generate.
        /// </summary>
        private const uint MaxThumbnailSize = 10000;

        /// <summary>
        /// Generate thumbnail bitmap for provided SVG file/stream.
        /// </summary>
        /// <param name="cx">Maximum thumbnail size, in pixels.</param>
        /// <returns>Generated bitmap, or null if the SVG could not be rendered.</returns>
        public Bitmap? GetThumbnail(uint cx)
        {
            if (cx == 0 || cx > MaxThumbnailSize)
            {
                return null;
            }

            if (global::PowerToys.GPOWrapper.GPOWrapper.GetConfiguredSvgThumbnailsEnabledValue() == global::PowerToys.GPOWrapper.GpoRuleConfigured.Disabled)
            {
                // GPO is disabling this utility.
                return null;
            }

            if (Stream == null)
            {
                return null;
            }

            try
            {
                return SvgImage.FromStream(Stream, (int)cx, (int)cx);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                Logger.LogError($"Failed to render SVG thumbnail for {FilePath}", ex);
                return null;
            }
        }

        public void Dispose()
        {
            Stream?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
