// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;

namespace Awake.Core.Native.Shell32
{
    /// <summary>
    /// NOTIFYICONIDENTIFIER: says which notification icon is meant.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct NotifyIconIdentifier
    {
        public uint CbSize;
        public nint HWnd;
        public uint UId;
        public Guid GuidItem;
    }
}
