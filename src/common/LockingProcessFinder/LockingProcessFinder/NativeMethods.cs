// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;

namespace PowerToys.LockingProcessFinder
{
    internal static unsafe partial class NativeMethods
    {
        private const string DllName = "PowerToys.LockingProcessFinder.Native";

        [LibraryImport(DllName)]
        internal static partial int LockingProcessFinder_FindProcessesRecursive(char** paths, uint pathCount, out IntPtr result);

        [LibraryImport(DllName)]
        internal static partial uint LockingProcessFinder_GetProcessCount(IntPtr result);

        [LibraryImport(DllName)]
        internal static partial int LockingProcessFinder_GetProcess(IntPtr result, uint processIndex, out uint pid, out char* name, out char* user, out uint fileCount);

        [LibraryImport(DllName)]
        internal static partial int LockingProcessFinder_GetFile(IntPtr result, uint processIndex, uint fileIndex, out char* file);

        [LibraryImport(DllName)]
        internal static partial void LockingProcessFinder_FreeResult(IntPtr result);

        [LibraryImport(DllName)]
        internal static partial int LockingProcessFinder_PidToFullPath(uint pid, out char* path);
    }
}
