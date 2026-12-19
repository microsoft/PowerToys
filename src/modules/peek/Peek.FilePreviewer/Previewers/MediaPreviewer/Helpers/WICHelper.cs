// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

using Peek.Common.WIC;

namespace Peek.FilePreviewer.Previewers
{
    public static class WICHelper
    {
        public static Task<Windows.Foundation.Size> GetImageSize(string filePath)
        {
            return Task.Run(() =>
            {
                // TODO: Find a way to get file metadata without hydrating files. Look into Shell API/Windows Property System, e.g., IPropertyStore
                IWICImagingFactory? factory = null;
                IWICBitmapDecoder? decoder = null;
                IWICBitmapFrameDecode? frame = null;

                try
                {
                    factory = (IWICImagingFactory)new WICImagingFactory();
                    decoder = factory.CreateDecoderFromFilename(filePath, IntPtr.Zero, StreamAccessMode.GENERIC_READ, WICDecodeOptions.WICDecodeMetadataCacheOnLoad);
                    frame = decoder?.GetFrame(0);
                    int width = 0;
                    int height = 0;

                    // TODO: Respect EXIF data and find correct orientation
                    frame?.GetSize(out width, out height);

                    return new Windows.Foundation.Size(width, height);
                }
                finally
                {
                    if (frame != null && Marshal.IsComObject(frame))
                    {
                        Marshal.ReleaseComObject(frame);
                    }

                    if (decoder != null && Marshal.IsComObject(decoder))
                    {
                        Marshal.ReleaseComObject(decoder);
                    }

                    if (factory != null && Marshal.IsComObject(factory))
                    {
                        Marshal.ReleaseComObject(factory);
                    }
                }
            });
        }
    }
}
