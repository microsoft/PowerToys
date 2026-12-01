// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace KeyboardManagerEditorUI.Interop
{
    /// <summary>A physical keyboard discovered via Raw Input, for the per-keyboard profile UI.</summary>
    public sealed class DetectedKeyboard
    {
        /// <summary>Normalized RIDI_DEVICENAME (stable prefix); the key matched by the engine.</summary>
        public string DevicePath { get; init; } = string.Empty;

        /// <summary>
        /// The keyboard's HID product string, or empty when it has none (most Bluetooth and many
        /// built-in keyboards). The dialog then shows a label built from the device path, see
        /// KeyboardDisplayName.
        /// </summary>
        public string ProductName { get; init; } = string.Empty;
    }
}
