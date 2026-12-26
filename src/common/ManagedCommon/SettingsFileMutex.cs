// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ManagedCommon
{
    /// <summary>
    /// Synchronizes read-modify-write access to a shared settings file across processes
    /// (including across elevated and unelevated processes belonging to the same user).
    /// </summary>
    public static class SettingsFileMutex
    {
        private const uint SddlRevision1 = 1;
        private const uint Synchronize = 0x00100000;
        private const uint MutexModifyState = 0x00000001;
        private const uint WaitObject0 = 0x00000000;
        private const uint WaitAbandoned = 0x00000080;
        private const uint WaitTimeout = 0x00000102;
        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

        /// <summary>
        /// Computes a deterministic local kernel mutex name for a settings file path so all
        /// processes targeting the same file coordinate on the same lock.
        /// </summary>
        /// <param name="filePath">Path to the shared settings file.</param>
        /// <returns>The local named mutex identifier.</returns>
        public static string GetMutexNameForPath(string filePath)
        {
            var normalized = string.IsNullOrWhiteSpace(filePath)
                ? string.Empty
                : Path.GetFullPath(filePath).ToUpperInvariant();
            var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
            var hashHex = Convert.ToHexString(hashBytes.AsSpan(0, 16));
            return $@"Local\PowerToys_SettingsFileMutex_{hashHex}";
        }

        /// <summary>
        /// Executes <paramref name="action"/> while holding the cross-process mutex associated with
        /// <paramref name="filePath"/>. Throws <see cref="TimeoutException"/> if the lock cannot be
        /// acquired within <paramref name="timeout"/> or <see cref="IOException"/> if the mutex
        /// cannot be created or waited on.
        /// </summary>
        public static void ExecuteLocked(string filePath, Action action, TimeSpan? timeout = null)
        {
            ArgumentNullException.ThrowIfNull(action);

            ExecuteLocked(
                filePath,
                () =>
                {
                    action();
                    return true;
                },
                timeout);
        }

        /// <summary>
        /// Executes <paramref name="func"/> while holding the cross-process mutex associated with
        /// <paramref name="filePath"/> and returns its result. Throws <see cref="TimeoutException"/>
        /// if the lock cannot be acquired within <paramref name="timeout"/> or <see cref="IOException"/>
        /// if the mutex cannot be created or waited on.
        /// </summary>
        public static T ExecuteLocked<T>(string filePath, Func<T> func, TimeSpan? timeout = null)
        {
            ArgumentNullException.ThrowIfNull(func);

            var effectiveTimeout = timeout ?? DefaultTimeout;
            var mutexName = GetMutexNameForPath(filePath);
            var waitTimeoutMs = (uint)Math.Clamp((long)effectiveTimeout.TotalMilliseconds, 0, int.MaxValue);

            using var handle = OpenOrCreateCrossElevationMutex(mutexName, out int openError);
            if (handle == null || handle.IsInvalid)
            {
                throw new IOException($"Failed to open or create settings mutex '{mutexName}' (Win32 error {openError}).");
            }

            bool acquired = false;
            try
            {
                uint waitResult = WaitForSingleObject(handle, waitTimeoutMs);
                if (waitResult == WaitObject0 || waitResult == WaitAbandoned)
                {
                    acquired = true;
                }
                else if (waitResult == WaitTimeout)
                {
                    throw new TimeoutException($"Timed out waiting for settings mutex '{mutexName}' after {effectiveTimeout}.");
                }
                else
                {
                    int waitError = Marshal.GetLastWin32Error();
                    throw new IOException($"Failed waiting for settings mutex '{mutexName}' (result=0x{waitResult:X8}, Win32 error {waitError}).");
                }

                return func();
            }
            finally
            {
                if (acquired)
                {
                    ReleaseMutex(handle);
                }
            }
        }

        /// <summary>
        /// Attempts to acquire the cross-process mutex for <paramref name="filePath"/> and execute
        /// <paramref name="action"/>. Returns <c>false</c> without executing <paramref name="action"/>
        /// if the lock times out or cannot be opened.
        /// </summary>
        public static bool TryExecuteLocked(string filePath, Action action, TimeSpan? timeout = null)
        {
            ArgumentNullException.ThrowIfNull(action);

            return TryExecuteLocked(
                filePath,
                () =>
                {
                    action();
                    return true;
                },
                out _,
                timeout);
        }

        /// <summary>
        /// Attempts to acquire the cross-process mutex for <paramref name="filePath"/> and execute
        /// <paramref name="func"/>. Returns <c>false</c> without executing <paramref name="func"/>
        /// if the lock times out or cannot be opened.
        /// </summary>
        public static bool TryExecuteLocked<T>(string filePath, Func<T> func, out T result, TimeSpan? timeout = null)
        {
            ArgumentNullException.ThrowIfNull(func);

            var effectiveTimeout = timeout ?? DefaultTimeout;
            var mutexName = GetMutexNameForPath(filePath);
            var waitTimeoutMs = (uint)Math.Clamp((long)effectiveTimeout.TotalMilliseconds, 0, int.MaxValue);

            using var handle = OpenOrCreateCrossElevationMutex(mutexName, out int openError);
            if (handle == null || handle.IsInvalid)
            {
                Logger.LogError($"Failed to open or create settings mutex '{mutexName}' (Win32 error {openError}).");
                result = default;
                return false;
            }

            bool acquired = false;
            try
            {
                uint waitResult = WaitForSingleObject(handle, waitTimeoutMs);
                if (waitResult == WaitObject0 || waitResult == WaitAbandoned)
                {
                    acquired = true;
                }
                else
                {
                    Logger.LogWarning($"Could not acquire settings mutex '{mutexName}' within {effectiveTimeout} (result=0x{waitResult:X8}).");
                    result = default;
                    return false;
                }

                result = func();
                return true;
            }
            finally
            {
                if (acquired)
                {
                    ReleaseMutex(handle);
                }
            }
        }

        private static SafeWaitHandle OpenOrCreateCrossElevationMutex(string mutexName, out int lastError)
        {
            lastError = 0;
            IntPtr securityDescriptor = IntPtr.Zero;
            try
            {
                var userSid = GetCurrentUserSid();
                if (!string.IsNullOrEmpty(userSid))
                {
                    // Allow both elevated (High IL) and unelevated (Medium IL) processes running
                    // under the same user account to share the mutex without exposing it to other users.
                    var sddl = $"D:(A;;GA;;;{userSid})(A;;GA;;;BA)(A;;GA;;;SY)S:(ML;;NW;;;ME)";
                    if (ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, SddlRevision1, out securityDescriptor, IntPtr.Zero))
                    {
                        var attributes = new SecurityAttributes
                        {
                            Length = (uint)Marshal.SizeOf<SecurityAttributes>(),
                            SecurityDescriptor = securityDescriptor,
                            InheritHandle = 0,
                        };

                        var handle = CreateMutexW(ref attributes, false, mutexName);
                        if (!handle.IsInvalid)
                        {
                            return handle;
                        }

                        lastError = Marshal.GetLastWin32Error();
                        handle.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to create cross-elevation settings mutex '{mutexName}': {ex.Message}");
            }
            finally
            {
                if (securityDescriptor != IntPtr.Zero)
                {
                    LocalFree(securityDescriptor);
                }
            }

            var opened = OpenMutexW(Synchronize | MutexModifyState, false, mutexName);
            if (!opened.IsInvalid)
            {
                return opened;
            }

            lastError = Marshal.GetLastWin32Error();
            opened.Dispose();

            var fallback = CreateMutexW(IntPtr.Zero, false, mutexName);
            if (!fallback.IsInvalid)
            {
                return fallback;
            }

            lastError = Marshal.GetLastWin32Error();
            fallback.Dispose();
            return null;
        }

        private static string GetCurrentUserSid()
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return identity.User?.Value;
            }
            catch
            {
                return null;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SecurityAttributes
        {
            public uint Length;
            public IntPtr SecurityDescriptor;
            public int InheritHandle;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
            string stringSecurityDescriptor,
            uint stringSDRevision,
            out IntPtr securityDescriptor,
            IntPtr securityDescriptorSize);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeWaitHandle CreateMutexW(
            ref SecurityAttributes lpMutexAttributes,
            [MarshalAs(UnmanagedType.Bool)] bool bInitialOwner,
            string lpName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeWaitHandle CreateMutexW(
            IntPtr lpMutexAttributes,
            [MarshalAs(UnmanagedType.Bool)] bool bInitialOwner,
            string lpName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeWaitHandle OpenMutexW(
            uint dwDesiredAccess,
            [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
            string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(SafeWaitHandle hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReleaseMutex(SafeWaitHandle hMutex);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr hMem);
    }
}
