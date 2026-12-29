// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;

namespace Awake.Core.Native.Shell32
{
    /// <summary>
    /// NOTIFYICONDATAW as defined since Windows Vista. The full structure is required for the
    /// version 4 notification icon behavior (hover notifications and keyboard activation).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct NotifyIconData
    {
        internal const int TipCapacity = 128;
        internal const int InfoCapacity = 256;
        internal const int InfoTitleCapacity = 64;

        public uint CbSize;
        public nint HWnd;
        public uint UId;
        public uint UFlags;
        public uint UCallbackMessage;
        public nint HIcon;
        public fixed char SzTip[TipCapacity];
        public uint DwState;
        public uint DwStateMask;
        public fixed char SzInfo[InfoCapacity];
        public uint UVersion;
        public fixed char SzInfoTitle[InfoTitleCapacity];
        public uint DwInfoFlags;
        public Guid GuidItem;
        public nint HBalloonIcon;
    }
}
