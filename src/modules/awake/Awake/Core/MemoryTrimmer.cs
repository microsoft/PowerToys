// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Awake.Core
{
    /// <summary>
    /// Releases idle pages back to the OS a short while after Awake goes idle (startup, or the flyout
    /// hiding), so the background tray process keeps a small working set. Only affects memory, never
    /// the keep-awake state. A pending trim is cancelled when the flyout is shown again.
    /// </summary>
    internal static partial class MemoryTrimmer
    {
        private static readonly Lock SyncRoot = new();
        private static CancellationTokenSource? _pending;

        public static void Schedule(TimeSpan delay)
        {
            CancellationToken token;
            lock (SyncRoot)
            {
                CancelCore();
                _pending = new CancellationTokenSource();
                token = _pending.Token;
            }

            Task.Delay(delay, token).ContinueWith(
                _ =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();

                    using Process process = Process.GetCurrentProcess();
                    SetProcessWorkingSetSize(process.Handle, -1, -1);
                },
                token,
                TaskContinuationOptions.OnlyOnRanToCompletion,
                TaskScheduler.Default);
        }

        public static void Cancel()
        {
            lock (SyncRoot)
            {
                CancelCore();
            }
        }

        private static void CancelCore()
        {
            _pending?.Cancel();
            _pending?.Dispose();
            _pending = null;
        }

        // SIZE_T parameters: passing -1 as a 32-bit int would arrive as 0xFFFFFFFF on x64 instead of
        // (SIZE_T)-1, which is the value that asks the OS to trim the working set.
        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetProcessWorkingSetSize(nint hProcess, nint dwMinimumWorkingSetSize, nint dwMaximumWorkingSetSize);
    }
}
