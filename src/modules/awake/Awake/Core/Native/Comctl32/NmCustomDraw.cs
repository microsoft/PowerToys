// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

using Awake.Core.Native.User32;

namespace Awake.Core.Native.Comctl32
{
    /// <summary>
    /// NMCUSTOMDRAW: what a button sends when it is about to draw itself.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct NmCustomDraw
    {
        public NmHdr Hdr;
        public uint DwDrawStage;
        public nint Hdc;
        public Rect Rc;
        public nuint DwItemSpec;
        public uint UItemState;
        public nint LItemParam;
    }
}
