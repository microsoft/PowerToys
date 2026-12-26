// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace ImageResizer.Utilities
{
    internal sealed class TgaImage
    {
        public TgaImage(int width, int height, byte[] bgraPixels, bool hasAlpha, byte[] imageId = null, bool hasTrailingMetadata = false)
        {
            Width = width;
            Height = height;
            BgraPixels = bgraPixels;
            HasAlpha = hasAlpha;
            ImageId = imageId;
            HasTrailingMetadata = hasTrailingMetadata;
        }

        public int Width { get; }

        public int Height { get; }

        public byte[] BgraPixels { get; }

        public bool HasAlpha { get; }

        public byte[] ImageId { get; }

        public bool HasTrailingMetadata { get; }
    }
}
