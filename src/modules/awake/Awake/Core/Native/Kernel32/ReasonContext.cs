// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.Kernel32
{
    /// <summary>
    /// REASON_CONTEXT, filled in the form that carries the reason as plain text.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        public char* SimpleReasonString;

        // The rest of the union the reason text is part of: its other member, which names a
        // string resource of a module, is larger.
        public uint DetailedReasonId;
        public uint DetailedStringCount;
        public nint DetailedStrings;
    }
}
