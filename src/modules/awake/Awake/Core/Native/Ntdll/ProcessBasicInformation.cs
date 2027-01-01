// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.Ntdll
{
    /// <summary>
    /// PROCESS_BASIC_INFORMATION: tells the parent of a process, among other things.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessBasicInformation
    {
        public nint ExitStatus;
        public nint PebAddress;
        public nint AffinityMask;
        public nint BasePriority;
        public nint UniquePID;
        public nint InheritedFromUniqueProcessId;
    }
}
