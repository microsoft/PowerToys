// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.User32
{
    /// <summary>
    /// MEASUREITEMSTRUCT: what comes with WM_MEASUREITEM.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MeasureItem
    {
        public uint CtlType;
        public uint CtlID;
        public uint ItemID;
        public uint ItemWidth;
        public uint ItemHeight;
        public nuint ItemData;
    }
}
