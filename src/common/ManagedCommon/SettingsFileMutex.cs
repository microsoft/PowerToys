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
        /// <paramref name="filePath"/>.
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
        /// <paramref name="filePath"/> and returns its result.
        /// </summary>
        public static T ExecuteLocked<T>(string filePath, Func<T> func, TimeSpan? timeout = null)
        {
            ArgumentNullException.ThrowIfNull(func);

            var mutexName = GetMutexNameForPath(filePath);
            var waitTimeoutMs = (uint)Math.Clamp((long)(timeout ?? DefaultTimeout).TotalMilliseconds, 0, int.MaxValue);

            using var handle = OpenOrCreateCrossElevationMutex(mutexName);
            if (handle == null || handle.IsInvalid)
            {
                return func();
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
                    Logger.LogWarning($"Timed out waiting for settings mutex '{mutexName}' (result={waitResult}).");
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

        private static SafeWaitHandle OpenOrCreateCrossElevationMutex(string mutexName)
        {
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

            opened.Dispose();

            var fallback = CreateMutexW(IntPtr.Zero, false, mutexName);
            if (!fallback.IsInvalid)
            {
                return fallback;
            }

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
