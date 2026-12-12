// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PowerToys.LockingProcessFinder
{
    /// <summary>
    /// Finds the processes that are using files and directories. This is the finder behind File Locksmith.
    /// </summary>
    public static class ProcessFinder
    {
        /// <summary>
        /// Finds the processes that hold a handle to, or have loaded a module from, any of the given paths.
        /// Directories are searched recursively.
        /// </summary>
        /// <param name="paths">Files and directories to search for.</param>
        /// <returns>The processes found, in no particular order.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="paths"/> is null.</exception>
        /// <exception cref="COMException">The system handle table couldn't be read.</exception>
        public static unsafe IReadOnlyList<LockingProcess> FindProcessesRecursive(IReadOnlyList<string> paths)
        {
            ArgumentNullException.ThrowIfNull(paths);

            var pathPointers = new IntPtr[paths.Count];
            IntPtr result = IntPtr.Zero;
            try
            {
                for (int i = 0; i < paths.Count; i++)
                {
                    pathPointers[i] = Marshal.StringToHGlobalUni(paths[i] ?? string.Empty);
                }

                fixed (IntPtr* pathsPtr = pathPointers)
                {
                    Marshal.ThrowExceptionForHR(NativeMethods.LockingProcessFinder_FindProcessesRecursive((char**)pathsPtr, (uint)pathPointers.Length, out result));
                }

                return ReadResult(result);
            }
            finally
            {
                if (result != IntPtr.Zero)
                {
                    NativeMethods.LockingProcessFinder_FreeResult(result);
                }

                foreach (var pointer in pathPointers)
                {
                    if (pointer != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(pointer);
                    }
                }
            }
        }

        /// <summary>
        /// Gets the full path of the executable that runs the given process.
        /// </summary>
        /// <param name="pid">The process id.</param>
        /// <returns>The executable path, or an empty string if it couldn't be read.</returns>
        public static unsafe string PidToFullPath(uint pid)
        {
            Marshal.ThrowExceptionForHR(NativeMethods.LockingProcessFinder_PidToFullPath(pid, out char* path));
            try
            {
                return new string(path);
            }
            finally
            {
                Marshal.FreeCoTaskMem((IntPtr)path);
            }
        }

        private static unsafe LockingProcess[] ReadResult(IntPtr result)
        {
            uint count = NativeMethods.LockingProcessFinder_GetProcessCount(result);
            var processes = new LockingProcess[count];

            for (uint i = 0; i < count; i++)
            {
                Marshal.ThrowExceptionForHR(NativeMethods.LockingProcessFinder_GetProcess(result, i, out uint pid, out char* name, out char* user, out uint fileCount));

                var files = new string[fileCount];
                for (uint j = 0; j < fileCount; j++)
                {
                    Marshal.ThrowExceptionForHR(NativeMethods.LockingProcessFinder_GetFile(result, i, j, out char* file));
                    files[j] = new string(file);
                }

                processes[i] = new LockingProcess(new string(name), pid, new string(user), files);
            }

            return processes;
        }
    }
}
