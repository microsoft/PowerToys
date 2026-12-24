// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Graphics.Imaging;

namespace ImageResizer.Utilities
{
    /// <summary>
    /// Maps between legacy container format GUIDs (used in settings JSON) and WinRT encoder/decoder IDs,
    /// and provides file extension lookups.
    /// </summary>
    internal static class CodecHelper
    {
        // Built-in Windows WIC decoder extensions. Optional codecs such as WebP are discovered
        // dynamically via BitmapDecoder.GetDecoderInformationEnumerator().
        private static readonly string[] CoreSupportedInputExtensions =
        [
            ".bmp", ".dib", ".exif", ".gif", ".ico", ".jfif", ".jpe", ".jpeg", ".jpg",
            ".jxr", ".png", ".rle", ".tif", ".tiff", ".wdp",
        ];

        private static readonly Lazy<HashSet<string>> SupportedInputExtensions = new(BuildSupportedInputExtensions);

        // Legacy container format GUID (stored in settings JSON) -> WinRT Encoder ID
        private static readonly Dictionary<Guid, Guid> LegacyGuidToEncoderId = new()
        {
            [new Guid("19e4a5aa-5662-4fc5-a0c0-1758028e1057")] = BitmapEncoder.JpegEncoderId,
            [new Guid("1b7cfaf4-713f-473c-bbcd-6137425faeaf")] = BitmapEncoder.PngEncoderId,
            [new Guid("0af1d87e-fcfe-4188-bdeb-a7906471cbe3")] = BitmapEncoder.BmpEncoderId,
            [new Guid("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3")] = BitmapEncoder.TiffEncoderId,
            [new Guid("57a37caa-367a-4540-916b-f183c5093a4b")] = BitmapEncoder.JpegXREncoderId,
            [new Guid("1f8a5601-7d4d-4cbd-9c82-1bc8d4eeb9a5")] = BitmapEncoder.GifEncoderId,
        };

        // WinRT Decoder ID -> WinRT Encoder ID
        private static readonly Dictionary<Guid, Guid> DecoderIdToEncoderId = new()
        {
            [BitmapDecoder.JpegDecoderId] = BitmapEncoder.JpegEncoderId,
            [BitmapDecoder.PngDecoderId] = BitmapEncoder.PngEncoderId,
            [BitmapDecoder.BmpDecoderId] = BitmapEncoder.BmpEncoderId,
            [BitmapDecoder.TiffDecoderId] = BitmapEncoder.TiffEncoderId,
            [BitmapDecoder.GifDecoderId] = BitmapEncoder.GifEncoderId,
            [BitmapDecoder.JpegXRDecoderId] = BitmapEncoder.JpegXREncoderId,
        };

        // Encoder ID -> supported file extensions
        private static readonly Dictionary<Guid, string[]> EncoderExtensions = new()
        {
            [BitmapEncoder.JpegEncoderId] = [".jpg", ".jpeg", ".jpe", ".jfif"],
            [BitmapEncoder.PngEncoderId] = [".png"],
            [BitmapEncoder.BmpEncoderId] = [".bmp", ".dib", ".rle"],
            [BitmapEncoder.TiffEncoderId] = [".tiff", ".tif"],
            [BitmapEncoder.GifEncoderId] = [".gif"],
            [BitmapEncoder.JpegXREncoderId] = [".jxr", ".wdp"],
        };

        /// <summary>
        /// Gets the WinRT encoder ID that corresponds to the given legacy container format GUID.
        /// Falls back to PNG if the GUID is not recognized.
        /// </summary>
        public static Guid GetEncoderIdFromLegacyGuid(Guid containerFormatGuid)
            => LegacyGuidToEncoderId.TryGetValue(containerFormatGuid, out var id)
                ? id
                : BitmapEncoder.PngEncoderId;

        /// <summary>
        /// Gets the WinRT encoder ID that matches the given decoder's codec.
        /// Returns null if no matching encoder exists (e.g., ICO decoder has no encoder).
        /// </summary>
        public static Guid? GetEncoderIdForDecoder(BitmapDecoder decoder)
        {
            var codecId = decoder.DecoderInformation?.CodecId ?? Guid.Empty;
            return DecoderIdToEncoderId.TryGetValue(codecId, out var encoderId)
                ? encoderId
                : null;
        }

        /// <summary>
        /// Returns the supported file extensions for the given encoder ID.
        /// </summary>
        public static string[] GetSupportedExtensions(Guid encoderId)
            => EncoderExtensions.TryGetValue(encoderId, out var extensions)
                ? extensions
                : [];

        /// <summary>
        /// Returns the default (first) file extension for the given encoder ID.
        /// </summary>
        public static string GetDefaultExtension(Guid encoderId)
            => GetSupportedExtensions(encoderId).FirstOrDefault() ?? ".png";

        /// <summary>
        /// Checks whether the given encoder ID is a known, supported encoder.
        /// </summary>
        public static bool CanEncode(Guid encoderId)
            => EncoderExtensions.ContainsKey(encoderId);

        /// <summary>
        /// Checks whether the given encoder ID supports encoding multiple frames.
        /// </summary>
        public static bool SupportsMultipleFrames(Guid encoderId)
            => encoderId == BitmapEncoder.GifEncoderId || encoderId == BitmapEncoder.TiffEncoderId;

        /// <summary>
        /// Checks whether the given file extension corresponds to a supported input image format.
        /// </summary>
        public static bool IsSupportedInputExtension(string extension)
            => !string.IsNullOrWhiteSpace(extension) && SupportedInputExtensions.Value.Contains(extension);

        /// <summary>
        /// Returns all supported input image file extensions, sorted alphabetically.
        /// </summary>
        public static IReadOnlyList<string> GetSupportedInputExtensions()
            => SupportedInputExtensions.Value.OrderBy(ext => ext, StringComparer.OrdinalIgnoreCase).ToArray();

        private static HashSet<string> BuildSupportedInputExtensions()
        {
            try
            {
                return BuildSupportedInputExtensions(
                    BitmapDecoder.GetDecoderInformationEnumerator().Select(codec => (IEnumerable<string>)codec.FileExtensions));
            }
            catch
            {
                // Fall back to the built-in WIC extension set if decoder enumeration is unavailable.
                return BuildSupportedInputExtensions([]);
            }
        }

        internal static HashSet<string> BuildSupportedInputExtensions(IEnumerable<IEnumerable<string>> decoderFileExtensions)
        {
            var extensions = new HashSet<string>(CoreSupportedInputExtensions, StringComparer.OrdinalIgnoreCase);

            if (decoderFileExtensions != null)
            {
                foreach (var codecExtensions in decoderFileExtensions)
                {
                    if (codecExtensions == null)
                    {
                        continue;
                    }

                    foreach (var rawExtension in codecExtensions)
                    {
                        var extension = rawExtension?.Trim();
                        if (IsValidFileExtension(extension))
                        {
                            extensions.Add(extension.ToLowerInvariant());
                        }
                    }
                }
            }

            return extensions;
        }

        private static bool IsValidFileExtension(string extension)
        {
            if (string.IsNullOrEmpty(extension) || extension.Length < 2 || extension[0] != '.')
            {
                return false;
            }

            for (int i = 1; i < extension.Length; i++)
            {
                if (!char.IsAsciiLetterOrDigit(extension[i]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
