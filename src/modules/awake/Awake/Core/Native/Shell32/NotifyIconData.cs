// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.Shell32
{
    /// <summary>
    /// NOTIFYICONDATA: describes a notification icon.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct NotifyIconData
    {
        public int CbSize;
        public nint HWnd;
        public int UId;
        public int UFlags;
        public int UCallbackMessage;
        public nint HIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string SzTip;
    }
}
