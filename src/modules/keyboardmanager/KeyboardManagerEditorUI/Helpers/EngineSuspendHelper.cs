// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using ManagedCommon;
using Microsoft.Win32.SafeHandles;

namespace KeyboardManagerEditorUI.Helpers
{
    internal static class EngineSuspendHelper
    {
        // Keep in sync with src\modules\keyboardmanager\common\KeyboardManagerConstants.h.
        // Suspension is tracked by handle lifetime on this dedicated named event rather than
        // SetEvent/ResetEvent on EditorWindowEventName, so overlapping WinUI editor instances
        // and the classic editor cannot prematurely resume the engine for another owner, and
        // abrupt process termination automatically releases this process's handles.
        internal const string EditorSuspendEventName = "PowerToys_KeyboardManager_Event_EditorSuspend";

        private const uint Synchronize = 0x00100000;
        private const int ErrorAccessDenied = 5;

        private static readonly object LockObject = new();
        private static readonly HashSet<SafeWaitHandle> ActiveHandles = new();

        internal static IDisposable Acquire() => Acquire(EditorSuspendEventName);

        internal static IDisposable Acquire(string eventName)
        {
            SafeWaitHandle handle = CreateEvent(IntPtr.Zero, true, false, eventName);
            if (handle.IsInvalid)
            {
                Logger.LogError($"Failed to create or open the keyboard manager suspend event. Error: {Marshal.GetLastWin32Error()}");
                handle.Dispose();
                return NoOpLease.Instance;
            }

            lock (LockObject)
            {
                ActiveHandles.Add(handle);
            }

            Logger.LogInfo("Acquired keyboard manager engine suspend handle");
            return new SuspendLease(handle);
        }

        internal static void ReleaseAll()
        {
            List<SafeWaitHandle> handlesToDispose;
            lock (LockObject)
            {
                if (ActiveHandles.Count == 0)
                {
                    return;
                }

                handlesToDispose = new List<SafeWaitHandle>(ActiveHandles);
                ActiveHandles.Clear();
            }

            foreach (SafeWaitHandle handle in handlesToDispose)
            {
                handle.Dispose();
            }
        }

        internal static bool IsSuspended(string eventName = EditorSuspendEventName)
        {
            using SafeWaitHandle handle = OpenEvent(Synchronize, false, eventName);
            if (!handle.IsInvalid)
            {
                return true;
            }

            return Marshal.GetLastWin32Error() == ErrorAccessDenied;
        }

        private static void ReleaseHandle(SafeWaitHandle handle)
        {
            bool removed;
            lock (LockObject)
            {
                removed = ActiveHandles.Remove(handle);
            }

            if (removed)
            {
                handle.Dispose();
            }
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateEventW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeWaitHandle CreateEvent(IntPtr eventAttributes, bool manualReset, bool initialState, string name);

        [DllImport("kernel32.dll", EntryPoint = "OpenEventW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeWaitHandle OpenEvent(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, string name);

        private sealed class SuspendLease : IDisposable
        {
            private SafeWaitHandle? _handle;

            public SuspendLease(SafeWaitHandle handle)
            {
                _handle = handle;
            }

            public void Dispose()
            {
                SafeWaitHandle? handle = Interlocked.Exchange(ref _handle, null);
                if (handle is not null)
                {
                    ReleaseHandle(handle);
                }
            }
        }

        private sealed class NoOpLease : IDisposable
        {
            internal static readonly NoOpLease Instance = new();

            public void Dispose()
            {
            }
        }
    }
}
