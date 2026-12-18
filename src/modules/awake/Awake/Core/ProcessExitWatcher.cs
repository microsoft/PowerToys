// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Awake.Core
{
    /// <summary>
    /// Notifies once when a process exits, without blocking a thread. The process is opened with only
    /// the rights a wait needs (so same-user elevated apps can be watched too), and its identity is
    /// checked on that same handle, so a reused PID can't be mistaken for the app the user picked.
    /// </summary>
    /// <remarks>
    /// Used instead of <see cref="System.Diagnostics.Process.Exited"/>: Process raises Exited while
    /// holding a lock that its Dispose also takes, which deadlocks against Awake's state lock. Here the
    /// callback holds no lock, and <see cref="Dispose"/> never waits, even from the callback itself.
    /// </remarks>
    internal sealed partial class ProcessExitWatcher : IDisposable
    {
        private const uint Synchronize = 0x00100000;
        private const uint ProcessQueryLimitedInformation = 0x1000;

        private readonly Lock _sync = new();
        private readonly ProcessWaitHandle _waitHandle;
        private RegisteredWaitHandle? _registration;
        private bool _disposed;

        private ProcessExitWatcher(ProcessWaitHandle waitHandle)
        {
            _waitHandle = waitHandle;
        }

        /// <summary>
        /// Returns true when Awake is allowed to wait for the process to exit.
        /// </summary>
        internal static bool CanWatch(int processId)
        {
            using SafeWaitHandle? handle = Open(processId);
            return handle is not null;
        }

        /// <summary>
        /// Opens a running process for watching, or returns null when it has exited, can't be opened,
        /// or is no longer the expected app (a different image name or start time).
        /// </summary>
        internal static ProcessExitWatcher? TryCreate(int processId, string processName, DateTime? startTime)
        {
            SafeWaitHandle? handle = Open(processId);
            if (handle is null)
            {
                return null;
            }

            var waitHandle = new ProcessWaitHandle(handle);
            if (waitHandle.WaitOne(0) || !IsExpectedProcess(handle, processName, startTime))
            {
                waitHandle.Dispose();
                return null;
            }

            return new ProcessExitWatcher(waitHandle);
        }

        /// <summary>
        /// Invokes <paramref name="onExit"/> once on a thread-pool thread when the process exits
        /// (right away if it already has).
        /// </summary>
        internal void Start(Action onExit)
        {
            lock (_sync)
            {
                if (_disposed || _registration is not null)
                {
                    return;
                }

                _registration = ThreadPool.RegisterWaitForSingleObject(_waitHandle, (_, _) => onExit(), null, Timeout.Infinite, executeOnlyOnce: true);
            }
        }

        public void Dispose()
        {
            RegisteredWaitHandle? registration;
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                registration = _registration;
                _registration = null;
            }

            // Unregister(null) doesn't wait for a callback in progress; the registration keeps its own
            // reference to the handle until the wait is released.
            registration?.Unregister(null);
            _waitHandle.Dispose();
        }

        private static SafeWaitHandle? Open(int processId)
        {
            if (processId <= 0)
            {
                return null;
            }

            nint handle = OpenProcess(Synchronize | ProcessQueryLimitedInformation, false, (uint)processId);
            return handle == 0 ? null : new SafeWaitHandle(handle, ownsHandle: true);
        }

        private static bool IsExpectedProcess(SafeWaitHandle handle, string processName, DateTime? startTime)
        {
            if (startTime is not null
                && (!GetProcessTimes(handle, out long creationTime, out _, out _, out _) || DateTime.FromFileTime(creationTime) != startTime))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(processName))
            {
                string? imagePath = GetImagePath(handle);
                if (imagePath is not null && !string.Equals(ToProcessName(imagePath), processName, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        // Matches Process.ProcessName: the image file name without a trailing ".exe".
        private static string ToProcessName(string imagePath)
        {
            string fileName = Path.GetFileName(imagePath);
            return fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? fileName[..^4] : fileName;
        }

        private static unsafe string? GetImagePath(SafeWaitHandle handle)
        {
            char[] buffer = new char[1024];
            uint size = (uint)buffer.Length;
            fixed (char* chars = buffer)
            {
                if (!QueryFullProcessImageName(handle, 0, chars, ref size))
                {
                    return null;
                }
            }

            return new string(buffer, 0, (int)size);
        }

        [LibraryImport("kernel32.dll", SetLastError = true)]
        private static partial nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetProcessTimes(SafeWaitHandle hProcess, out long lpCreationTime, out long lpExitTime, out long lpKernelTime, out long lpUserTime);

        [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool QueryFullProcessImageName(SafeWaitHandle hProcess, uint dwFlags, char* lpExeName, ref uint lpdwSize);

        private sealed class ProcessWaitHandle : WaitHandle
        {
            public ProcessWaitHandle(SafeWaitHandle handle)
            {
                SafeWaitHandle = handle;
            }
        }
    }
}
