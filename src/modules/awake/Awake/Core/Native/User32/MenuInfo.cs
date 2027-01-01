// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.User32
{
    /// <summary>
    /// MENUINFO: describes a menu.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MenuInfo
    {
        public uint CbSize;             // Size of the structure, in bytes
        public uint FMask;              // Specifies which members of the structure are valid
        public uint DwStyle;            // Style of the menu
        public uint CyMax;              // Maximum height of the menu, in pixels
        public nint HbrBack;            // Handle to the brush used for the menu's background
        public uint DwContextHelpID;    // Context help ID
        public nint DwMenuData;         // Pointer to the menu's user data
    }
}
