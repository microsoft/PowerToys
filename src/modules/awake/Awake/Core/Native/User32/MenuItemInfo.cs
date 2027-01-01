// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.User32
{
    /// <summary>
    /// MENUITEMINFOW: describes an item of a menu.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct MenuItemInfo
    {
        public uint CbSize;
        public uint FMask;
        public uint FType;
        public uint FState;
        public uint WID;
        public nint HSubMenu;
        public nint HbmpChecked;
        public nint HbmpUnchecked;
        public nuint DwItemData;
        public char* DwTypeData;
        public uint Cch;
        public nint HbmpItem;
    }
}
