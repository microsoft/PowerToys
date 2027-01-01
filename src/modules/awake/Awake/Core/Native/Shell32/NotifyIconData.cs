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
    internal unsafe struct NotifyIconData
    {
        internal const int TipCapacity = 128;

        public uint CbSize;
        public nint HWnd;
        public uint UId;
        public uint UFlags;
        public uint UCallbackMessage;
        public nint HIcon;
        public fixed char SzTip[TipCapacity];
    }
}
