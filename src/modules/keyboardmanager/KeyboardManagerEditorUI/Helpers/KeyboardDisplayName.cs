// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Text;

namespace KeyboardManagerEditorUI.Helpers
{
    /// <summary>
    /// The name the auto-switch dialog shows for a keyboard. A keyboard's own name (its HID product
    /// string) is used when it has one. Many keyboards have none, most Bluetooth and built-in ones
    /// among them; they get a label built from the device path. The wording of that label is passed
    /// in by the caller, which takes it from the resources, so that it is shown in the user's
    /// language and is never stored.
    /// </summary>
    internal static class KeyboardDisplayName
    {
        /// <summary>
        /// Returns <paramref name="name"/> when it is not empty, otherwise a label for
        /// <paramref name="devicePath"/> (the normalized device path, see
        /// RawInputDeviceEnumerator.NormalizeDevicePath).
        /// </summary>
        /// <param name="name">The keyboard's own name, or null or empty when it has none.</param>
        /// <param name="devicePath">The normalized device path of the keyboard.</param>
        /// <param name="vendorProductFormat">Label for a path with a vendor id: {0} is the vendor id, {1} the product id.</param>
        /// <param name="deviceFormat">Label for any other path: {0} is the device part of the path.</param>
        public static string Format(string? name, string devicePath, string vendorProductFormat, string deviceFormat)
        {
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }

            string vendorId = ExtractToken(devicePath, "VID");
            if (!string.IsNullOrEmpty(vendorId))
            {
                return string.Format(
                    CultureInfo.CurrentCulture,
                    CompositeFormat.Parse(vendorProductFormat),
                    vendorId,
                    ExtractToken(devicePath, "PID"));
            }

            // No friendly identity (e.g. a virtualized provider): show the stable device token.
            return string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(deviceFormat), ShortenPath(devicePath));
        }

        private static string ExtractToken(string path, string key)
        {
            string upper = path.ToUpperInvariant();
            foreach (char sep in new[] { '_', '&' })
            {
                int pos = upper.IndexOf(key + sep, StringComparison.Ordinal);
                if (pos < 0)
                {
                    continue;
                }

                pos += key.Length + 1;
                int start = pos;
                while (pos < upper.Length && Uri.IsHexDigit(upper[pos]))
                {
                    pos++;
                }

                string hex = upper.Substring(start, pos - start);
                if (hex.Length == 0)
                {
                    continue;
                }

                // Bluetooth encodes VID as "0002<realVid>"; keep the last 4 hex digits.
                return hex.Length == 8 ? hex.Substring(4) : hex;
            }

            return string.Empty;
        }

        private static string ShortenPath(string path)
        {
            int hash = path.IndexOf('#', StringComparison.Ordinal);
            string tail = hash >= 0 && hash + 1 < path.Length ? path[(hash + 1)..] : path;
            return tail.Length > 40 ? string.Concat(tail.AsSpan(0, 40), "…") : tail;
        }
    }
}
