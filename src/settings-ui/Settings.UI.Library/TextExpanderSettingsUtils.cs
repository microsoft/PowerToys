// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.IO.Abstractions;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;

using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.Win32.SafeHandles;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class TextExpanderSettingsUtils : SettingsUtils
    {
        private const int MaxPublishAttempts = 5;
        private const int MaxReadAttempts = 5;
        private static readonly TimeSpan AtomicSettingsClaimTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan PublishRetryDelay = TimeSpan.FromMilliseconds(25);
        private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(25);
        private static readonly ConditionalWeakTable<IFileSystem, ConcurrentDictionary<string, Lock>> InMemoryLocks = new();
        private readonly IFileSystem _fileSystem;
        private readonly IFile _file;
        private readonly SettingPath _settingsPath;
        private readonly bool _useNamedMutex;

        public TextExpanderSettingsUtils()
            : this(new FileSystem())
        {
        }

        public TextExpanderSettingsUtils(IFileSystem fileSystem, JsonSerializerOptions? serializerOptions = null)
            : base(fileSystem, serializerOptions)
        {
            _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
            _file = fileSystem.File;
            _settingsPath = new SettingPath(fileSystem.Directory, fileSystem.Path);
            _useNamedMutex = fileSystem is FileSystem;
        }

        /// <summary>Saves all of <paramref name="jsonSettings"/>, atomically and under the settings lock.</summary>
        public override void SaveSettingsOrThrow(string jsonSettings, string powertoy = "", string fileName = DefaultFileName)
        {
            try
            {
                SaveSettingsLocked(jsonSettings ?? throw new ArgumentNullException(nameof(jsonSettings)), powertoy, fileName);
            }
            catch (Exception e)
            {
                Logger.LogError($"Exception encountered while saving {powertoy} settings.", e);
                throw;
            }
        }

        /// <summary>Saves like <see cref="SaveSettingsOrThrow"/>, but logs a failure instead of throwing it, as the base class does.</summary>
        public override void SaveSettings(string jsonSettings, string powertoy = "", string fileName = DefaultFileName)
        {
            try
            {
                SaveSettingsLocked(jsonSettings ?? throw new ArgumentNullException(nameof(jsonSettings)), powertoy, fileName);
            }
            catch (Exception e)
            {
                Logger.LogError($"Exception encountered while saving {powertoy} settings.", e);
            }
        }

        public override T GetSettingsOrDefault<T>(string powertoy = "", string fileName = DefaultFileName)
        {
            using (AcquireLock(GetSettingsFilePath(powertoy, fileName)))
            {
                return base.GetSettingsOrDefault<T>(powertoy, fileName);
            }
        }

        public override T GetSettingsOrDefaultReadOnly<T>(string powertoy = "", string fileName = DefaultFileName)
        {
            using (AcquireLock(GetSettingsFilePath(powertoy, fileName)))
            {
                return ReadSettingsOrDefaultReadOnlyUnlocked<T>(powertoy, fileName);
            }
        }

        public virtual TextExpanderSettings UpdateOptions(Action<TextExpanderProperties> update)
        {
            ArgumentNullException.ThrowIfNull(update);
            return UpdateSettings(update);
        }

        /// <summary>Sets the snippet file path on the latest settings, preserving options another process saved meanwhile.</summary>
        public virtual TextExpanderSettings UpdateSnippetsPath(string snippetsPath)
        {
            ArgumentNullException.ThrowIfNull(snippetsPath);
            return UpdateSettings(properties => properties.SnippetsPath = snippetsPath);
        }

        protected virtual void PublishStagedSettingsFile(string stagingPath, string settingsPath)
        {
            for (int attempt = 0; ; attempt++)
            {
                bool targetExisted = _file.Exists(settingsPath);
                try
                {
                    if (targetExisted)
                    {
                        _file.Replace(stagingPath, settingsPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                    }
                    else
                    {
                        _file.Move(stagingPath, settingsPath, overwrite: false);
                    }

                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt >= MaxPublishAttempts - 1)
                    {
                        throw;
                    }

                    // Retry immediately when Move or Replace raced with target creation or deletion.
                    if (targetExisted == _file.Exists(settingsPath))
                    {
                        Thread.Sleep(PublishRetryDelay);
                    }
                }
            }
        }

        internal static string BuildMutexSddl(SecurityIdentifier userSid)
        {
            ArgumentNullException.ThrowIfNull(userSid);

            var localSystemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            string userAce = userSid.Equals(localSystemSid)
                ? string.Empty
                : $"(A;;0x{NativeMethods.MutexDesiredAccess:X8};;;{userSid.Value})";
            return $"D:P{userAce}(A;;GA;;;SY)(A;;GA;;;BA)S:(ML;;NW;;;ME)";
        }

        internal static SafeWaitHandle CreateOrOpenNamedMutex(string mutexName, string settingsPath)
        {
            SecurityIdentifier userSid;
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                userSid = identity.User
                    ?? throw new IOException($"Could not determine the current user SID for settings lock '{settingsPath}'.");
            }

            string sddl = BuildMutexSddl(userSid);
            IntPtr securityDescriptor = IntPtr.Zero;
            try
            {
                if (!NativeMethods.ConvertStringSecurityDescriptorToSecurityDescriptor(
                        sddl,
                        NativeMethods.SddlRevision1,
                        out securityDescriptor,
                        out _))
                {
                    int error = Marshal.GetLastWin32Error();
                    throw new IOException(
                        $"Could not create security descriptor for settings lock '{settingsPath}'.",
                        new Win32Exception(error));
                }

                var securityAttributes = new NativeMethods.SecurityAttributes
                {
                    Length = Marshal.SizeOf<NativeMethods.SecurityAttributes>(),
                    SecurityDescriptor = securityDescriptor,
                    InheritHandle = false,
                };

                SafeWaitHandle handle = NativeMethods.CreateMutexEx(
                    ref securityAttributes,
                    mutexName,
                    0,
                    NativeMethods.MutexDesiredAccess);

                if (handle.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    handle.Dispose();
                    if (error == NativeMethods.ErrorAccessDenied)
                    {
                        throw new UnauthorizedAccessException(
                            $"Access denied while opening settings lock for '{settingsPath}'.",
                            new Win32Exception(error));
                    }

                    throw new IOException(
                        $"Could not open settings lock for '{settingsPath}'.",
                        new Win32Exception(error));
                }

                return handle;
            }
            finally
            {
                if (securityDescriptor != IntPtr.Zero)
                {
                    _ = NativeMethods.LocalFree(securityDescriptor);
                }
            }
        }

        internal IDisposable AcquireNamedMutex(string settingsPath, TimeSpan timeout)
        {
            uint timeoutMs = timeout == Timeout.InfiniteTimeSpan
                ? NativeMethods.Infinite
                : (uint)Math.Clamp((long)timeout.TotalMilliseconds, 0L, uint.MaxValue - 1);

            SafeWaitHandle handle = CreateOrOpenNamedMutex(AtomicSettingsClaimName(settingsPath), settingsPath);
            try
            {
                uint waitResult = NativeMethods.WaitForSingleObject(handle, timeoutMs);
                if (waitResult is NativeMethods.WaitObject0 or NativeMethods.WaitAbandoned)
                {
                    return new MutexLease(handle);
                }

                if (waitResult == NativeMethods.WaitTimeout)
                {
                    throw new IOException($"Timed out waiting to save settings at '{settingsPath}'.");
                }

                if (waitResult == NativeMethods.WaitFailed)
                {
                    int error = Marshal.GetLastWin32Error();
                    throw new IOException(
                        $"Failed while waiting to save settings at '{settingsPath}'.",
                        new Win32Exception(error));
                }

                throw new IOException($"Unexpected wait result 0x{waitResult:X8} while waiting to save settings at '{settingsPath}'.");
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        internal string AtomicSettingsClaimName(string settingsPath)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(NormalizeLockKey(settingsPath)));
            return @"Local\PowerToys.Settings.AtomicFile." + Convert.ToHexString(hash);
        }

        private TextExpanderSettings UpdateSettings(Action<TextExpanderProperties> update)
        {
            string settingsPath = GetSettingsFilePath(TextExpanderSettings.ModuleName);
            using (AcquireLock(settingsPath))
            {
                TextExpanderSettings settings = ReadSettingsOrDefaultReadOnlyUnlocked<TextExpanderSettings>(
                    TextExpanderSettings.ModuleName,
                    DefaultFileName);
                update(settings.Properties);
                SaveSettingsUnlocked(settings.ToJsonString(), TextExpanderSettings.ModuleName, settingsPath);
                return settings;
            }
        }

        private void SaveSettingsLocked(string jsonSettings, string powertoy, string fileName)
        {
            string settingsPath = GetSettingsFilePath(powertoy, fileName);
            using (AcquireLock(settingsPath))
            {
                SaveSettingsUnlocked(jsonSettings, powertoy, settingsPath);
            }
        }

        private T ReadSettingsOrDefaultReadOnlyUnlocked<T>(string powertoy, string fileName)
            where T : ISettingsConfig, new()
        {
            T settings;
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (!SettingsExists(powertoy, fileName))
                    {
                        return new T();
                    }

                    settings = GetFile<T>(powertoy, fileName);
                    break;
                }
                catch (JsonException ex)
                {
                    throw new InvalidOperationException(
                        $"Settings file {fileName} for {powertoy} could not be read consistently; no changes were made.",
                        ex);
                }
                catch (IOException ex)
                {
                    if (attempt >= MaxReadAttempts - 1)
                    {
                        throw new InvalidOperationException(
                            $"Settings file {fileName} for {powertoy} could not be read consistently; no changes were made.",
                            ex);
                    }

                    Thread.Sleep(ReadRetryDelay);
                }
            }

            if (typeof(T) == typeof(TextExpanderSettings) &&
                settings is not TextExpanderSettings { Properties: { SnippetsPath: not null, InjectionBackend: not null } })
            {
                throw new InvalidOperationException(
                    $"Settings file {fileName} for {powertoy} could not be read consistently; no changes were made.",
                    new JsonException("Text Expander settings and their properties cannot be null."));
            }

            return settings;
        }

        private void SaveSettingsUnlocked(string jsonSettings, string powertoy, string settingsPath)
        {
            string? directory = _fileSystem.Path.GetDirectoryName(settingsPath);
            if (string.IsNullOrEmpty(directory))
            {
                throw new IOException($"The settings folder for '{settingsPath}' could not be resolved.");
            }

            if (!_settingsPath.SettingsFolderExists(powertoy))
            {
                _settingsPath.CreateSettingsFolder(powertoy);
            }

            byte[] payload = Encoding.UTF8.GetBytes(jsonSettings);
            string stagingPath = _fileSystem.Path.Combine(
                directory,
                $".{_fileSystem.Path.GetFileName(settingsPath)}.{Guid.NewGuid():N}.tmp");

            bool published = false;
            try
            {
                using (FileSystemStream stream = _file.Open(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(payload, 0, payload.Length);
                    stream.Flush(flushToDisk: true);
                }

                PublishStagedSettingsFile(stagingPath, settingsPath);
                published = true;
            }
            finally
            {
                if (!published)
                {
                    TryDeleteStagingFile(stagingPath);
                }
            }
        }

        private void TryDeleteStagingFile(string stagingPath)
        {
            try
            {
                if (_file.Exists(stagingPath))
                {
                    _file.Delete(stagingPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.LogError($"Could not remove settings temporary file '{stagingPath}'.", ex);
            }
        }

        private IDisposable AcquireLock(string settingsPath)
            => _useNamedMutex
                ? AcquireNamedMutex(settingsPath, AtomicSettingsClaimTimeout)
                : AcquireInMemoryLock(settingsPath, AtomicSettingsClaimTimeout);

        private IDisposable AcquireInMemoryLock(string settingsPath, TimeSpan timeout)
        {
            ConcurrentDictionary<string, Lock> locks = InMemoryLocks.GetOrCreateValue(_fileSystem);
            Lock gate = locks.GetOrAdd(NormalizeLockKey(settingsPath), static _ => new Lock());
            if (!gate.TryEnter(timeout))
            {
                throw new IOException($"Timed out waiting to save settings at '{settingsPath}'.");
            }

            return new InMemoryLockLease(gate);
        }

        private string NormalizeLockKey(string settingsPath)
            => _fileSystem.Path.GetFullPath(settingsPath).ToUpperInvariant();

        private sealed class MutexLease : IDisposable
        {
            private SafeWaitHandle? _handle;

            public MutexLease(SafeWaitHandle handle)
            {
                _handle = handle;
            }

            public void Dispose()
            {
                SafeWaitHandle? handle = Interlocked.Exchange(ref _handle, null);
                if (handle is null)
                {
                    return;
                }

                try
                {
                    if (!NativeMethods.ReleaseMutex(handle))
                    {
                        int error = Marshal.GetLastWin32Error();
                        Logger.LogError($"Failed to release settings mutex (Win32 error {error}).");
                    }
                }
                finally
                {
                    handle.Dispose();
                }
            }
        }

        private sealed class InMemoryLockLease : IDisposable
        {
            private Lock? _gate;

            public InMemoryLockLease(Lock gate)
            {
                _gate = gate;
            }

            public void Dispose()
            {
                Lock? gate = Interlocked.Exchange(ref _gate, null);
                gate?.Exit();
            }
        }

        private static class NativeMethods
        {
            internal const uint Synchronize = 0x00100000;
            internal const uint MutexModifyState = 0x00000001;
            internal const uint MutexDesiredAccess = Synchronize | MutexModifyState;
            internal const uint SddlRevision1 = 1;
            internal const uint WaitObject0 = 0x00000000;
            internal const uint WaitAbandoned = 0x00000080;
            internal const uint WaitTimeout = 0x00000102;
            internal const uint WaitFailed = 0xFFFFFFFF;
            internal const uint Infinite = 0xFFFFFFFF;
            internal const int ErrorAccessDenied = 5;

            [StructLayout(LayoutKind.Sequential)]
            internal struct SecurityAttributes
            {
                internal int Length;
                internal IntPtr SecurityDescriptor;

                [MarshalAs(UnmanagedType.Bool)]
                internal bool InheritHandle;
            }

            [DllImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", CharSet = CharSet.Unicode, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
                string stringSecurityDescriptor,
                uint stringSdRevision,
                out IntPtr securityDescriptor,
                out uint securityDescriptorSize);

            [DllImport("kernel32.dll", EntryPoint = "CreateMutexExW", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern SafeWaitHandle CreateMutexEx(
                ref SecurityAttributes mutexAttributes,
                string name,
                uint flags,
                uint desiredAccess);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool ReleaseMutex(SafeWaitHandle mutexHandle);

            [DllImport("kernel32.dll")]
            internal static extern IntPtr LocalFree(IntPtr memory);
        }
    }
}
