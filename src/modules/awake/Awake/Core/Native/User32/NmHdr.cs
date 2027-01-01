// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.User32
{
    /// <summary>
    /// NMHDR: what every WM_NOTIFY begins with.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct NmHdr
    {
        public nint HwndFrom;
        public nuint IdFrom;
        public int Code;
    }
}
