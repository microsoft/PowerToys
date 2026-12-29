// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.User32
{
    /// <summary>
    /// CWPSTRUCT: a message on its way to a window, as a hook sees it.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CwpStruct
    {
        public nint LParam;
        public nuint WParam;
        public uint Message;
        public nint HWnd;
    }
}
