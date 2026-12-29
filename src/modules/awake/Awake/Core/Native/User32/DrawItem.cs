// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.User32
{
    /// <summary>
    /// DRAWITEMSTRUCT: what comes with WM_DRAWITEM.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct DrawItem
    {
        public uint CtlType;
        public uint CtlID;
        public uint ItemID;
        public uint ItemAction;
        public uint ItemState;
        public nint HwndItem;
        public nint HDC;
        public Rect RcItem;
        public nuint ItemData;
    }
}
