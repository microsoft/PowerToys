// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

using Awake.Core.Native.User32;

namespace Awake.Core.Native.Comctl32
{
    /// <summary>
    /// TOOLINFOW: what a tooltip is for, and its text.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct ToolInfo
    {
        public uint CbSize;
        public uint UFlags;
        public nint Hwnd;
        public nint UId;
        public Rect Rect;
        public nint Hinst;
        public char* LpszText;
        public nint LParam;
        public nint LpReserved;
    }
}
