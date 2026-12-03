// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32.SafeHandles;
using Moq;

namespace Settings.UI.UnitTests.ModelsTests
{
    [TestClass]
    public class TextExpanderSettingsUtilsTests
    {
        private const string Original = "{\"value\":\"original\"}";
        private const string Updated = "{\"value\":\"updated\"}";
        private const string Concurrent = "{\"value\":\"concurrent\"}";

        [TestMethod]
        public void SaveSettingsOrThrowCreatesNewAndReplacesExistingWithoutArtifacts()
        {
            var fileSystem = new MockFileSystem();
            var store = new TextExpanderSettingsUtils(fileSystem);
            string module = UniqueModuleName();
            string settingsPath = store.GetSettingsFilePath(module);

            store.SaveSettingsOrThrow(Original, module);

            Assert.AreEqual(Original, fileSystem.File.ReadAllText(settingsPath));
            Assert.AreEqual(1, FilesBeside(fileSystem, settingsPath));

            store.SaveSettingsOrThrow(Updated, module);

            Assert.AreEqual(Updated, fileSystem.File.ReadAllText(settingsPath));
            Assert.AreEqual(1, FilesBeside(fileSystem, settingsPath));
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void SaveSettingsOrThrowCleansUpStagingFileWhenPublicationFails(bool existing)
        {
            var fileSystem = new MockFileSystem();
            var store = new FailingPublishStore(fileSystem);
            string module = UniqueModuleName();
            string settingsPath = store.GetSettingsFilePath(module);
            if (existing)
            {
                WriteExisting(fileSystem, settingsPath, Original);
            }

            IOException error = Assert.Throws<IOException>(() => store.SaveSettingsOrThrow(Updated, module));

            Assert.AreEqual("Injected atomic publish failure.", error.Message);
            Assert.AreEqual(Updated, store.LastStagedContents);
            if (existing)
            {
                Assert.AreEqual(Original, fileSystem.File.ReadAllText(settingsPath));
            }
            else
            {
                Assert.IsFalse(fileSystem.File.Exists(settingsPath));
            }

            Assert.AreEqual(existing ? 1 : 0, FilesBeside(fileSystem, settingsPath));
        }

        [TestMethod]
        public void SaveSettingsSwallowsPublicationErrorAndCleansUpStagingFile()
        {
            var fileSystem = new MockFileSystem();
            var store = new FailingPublishStore(fileSystem);
            string module = UniqueModuleName();
            string settingsPath = store.GetSettingsFilePath(module);
            WriteExisting(fileSystem, settingsPath, Original);

            store.SaveSettings(Updated, module);

            Assert.AreEqual(Original, fileSystem.File.ReadAllText(settingsPath));
            Assert.AreEqual(1, FilesBeside(fileSystem, settingsPath));
        }

        [TestMethod]
        public void SaveSettingsOrThrowRetriesTransientReplaceFailure()
        {
            var inner = new MockFileSystem();
            int replaceAttempts = 0;
            IFileSystem fileSystem = CreateInterceptedFileSystem(
                inner,
                onReplace: (source, destination, backup, ignoreMetadataErrors) =>
                {
                    if (++replaceAttempts == 1)
                    {
                        throw new IOException("Transient sharing violation.");
                    }

                    Assert.IsNull(backup);
                    Assert.IsTrue(ignoreMetadataErrors);
                    inner.File.Replace(source, destination, backup, ignoreMetadataErrors);
                });

            var store = new TextExpanderSettingsUtils(fileSystem);
            string module = UniqueModuleName();
            string settingsPath = store.GetSettingsFilePath(module);
            WriteExisting(inner, settingsPath, Original);

            store.SaveSettingsOrThrow(Updated, module);

            Assert.AreEqual(2, replaceAttempts);
            Assert.AreEqual(Updated, inner.File.ReadAllText(settingsPath));
            Assert.AreEqual(1, FilesBeside(inner, settingsPath));
        }

        [TestMethod]
        public void SaveSettingsOrThrowSwitchesToReplaceWhenTargetRacesIntoExistence()
        {
            var inner = new MockFileSystem();
            int moveAttempts = 0;
            int replaceAttempts = 0;
            IFileSystem fileSystem = CreateInterceptedFileSystem(
                inner,
                onMove: (source, destination, overwrite) =>
                {
                    moveAttempts++;
                    Assert.IsFalse(overwrite);
                    WriteExisting(inner, destination, Concurrent);
                    throw new IOException("Target raced into existence.");
                },
                onReplace: (source, destination, backup, ignoreMetadataErrors) =>
                {
                    replaceAttempts++;
                    Assert.IsNull(backup);
                    Assert.IsTrue(ignoreMetadataErrors);
                    inner.File.Replace(source, destination, backup, ignoreMetadataErrors);
                });

            var store = new TextExpanderSettingsUtils(fileSystem);
            string module = UniqueModuleName();
            string settingsPath = store.GetSettingsFilePath(module);

            store.SaveSettingsOrThrow(Updated, module);

            Assert.AreEqual(1, moveAttempts);
            Assert.AreEqual(1, replaceAttempts);
            Assert.AreEqual(Updated, inner.File.ReadAllText(settingsPath));
            Assert.AreEqual(1, FilesBeside(inner, settingsPath));
        }

        [TestMethod]
        public void UpdateOptionsAndUpdateSnippetsPathMergeConcurrentlyWithoutLosingUpdates()
        {
            var fileSystem = new MockFileSystem();
            var optionsWriter = new TextExpanderSettingsUtils(fileSystem);
            var pathWriter = new TextExpanderSettingsUtils(fileSystem);
            string settingsPath = optionsWriter.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            optionsWriter.SaveSettingsOrThrow(new TextExpanderSettings().ToJsonString(), TextExpanderSettings.ModuleName);

            using var enteredUpdate = new ManualResetEventSlim(false);
            using var releaseUpdate = new ManualResetEventSlim(false);
            using var secondStarted = new ManualResetEventSlim(false);

            Task<TextExpanderSettings> first = Task.Run(() => optionsWriter.UpdateOptions(properties =>
            {
                enteredUpdate.Set();
                Assert.IsTrue(releaseUpdate.Wait(TimeSpan.FromSeconds(5)));
                properties.CaseSensitive = false;
                properties.RequireWordBoundary = false;
            }));

            Assert.IsTrue(enteredUpdate.Wait(TimeSpan.FromSeconds(5)));

            Task<TextExpanderSettings> second = Task.Run(() =>
            {
                secondStarted.Set();
                return pathWriter.UpdateSnippetsPath(@"C:\Synced\snippets.json");
            });

            try
            {
                Assert.IsTrue(secondStarted.Wait(TimeSpan.FromSeconds(5)));
                Assert.IsFalse(second.Wait(TimeSpan.FromMilliseconds(150)), "The second writer must wait for the in-memory settings lock.");
            }
            finally
            {
                releaseUpdate.Set();
            }

            Assert.IsTrue(Task.WaitAll(new Task[] { first, second }, TimeSpan.FromSeconds(5)));

            TextExpanderSettings finalSettings = optionsWriter.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(TextExpanderSettings.ModuleName);
            Assert.IsFalse(finalSettings.Properties.CaseSensitive);
            Assert.IsFalse(finalSettings.Properties.RequireWordBoundary);
            Assert.AreEqual(@"C:\Synced\snippets.json", finalSettings.Properties.SnippetsPath);
            Assert.AreEqual(1, FilesBeside(fileSystem, settingsPath));
        }

        [TestMethod]
        [DataRow("{")]
        [DataRow("null")]
        [DataRow("{\"properties\":null}")]
        [DataRow("{\"properties\":{\"snippets_path\":null}}")]
        [DataRow("{\"properties\":{\"injection_backend\":null}}")]
        [DataRow("{\"properties\":{\"snippets_path\":{\"value\":\"C:\\\\Snippets\"}}}")]
        public void UpdateOptionsAndUpdateSnippetsPathPreserveCorruptFile(string corruptJson)
        {
            var fileSystem = new MockFileSystem();
            var store = new TextExpanderSettingsUtils(fileSystem);
            string settingsPath = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            WriteExisting(fileSystem, settingsPath, corruptJson);

            InvalidOperationException optionsError = Assert.Throws<InvalidOperationException>(
                () => store.UpdateOptions(properties => properties.CaseSensitive = false));
            Assert.IsInstanceOfType<JsonException>(optionsError.InnerException);
            Assert.AreEqual(corruptJson, fileSystem.File.ReadAllText(settingsPath));

            InvalidOperationException pathError = Assert.Throws<InvalidOperationException>(
                () => store.UpdateSnippetsPath(@"C:\Snippets\work.json"));
            Assert.IsInstanceOfType<JsonException>(pathError.InnerException);
            Assert.AreEqual(corruptJson, fileSystem.File.ReadAllText(settingsPath));
            Assert.AreEqual(1, FilesBeside(fileSystem, settingsPath));
        }

        [TestMethod]
        public void ReadCorruptJsonFailsFastWithoutRetry()
        {
            var inner = new MockFileSystem();
            int readAttempts = 0;
            IFileSystem fileSystem = CreateInterceptedFileSystem(
                inner,
                onReadAllText: path =>
                {
                    readAttempts++;
                    return inner.File.ReadAllText(path);
                });

            var store = new TextExpanderSettingsUtils(fileSystem);
            string settingsPath = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            WriteExisting(inner, settingsPath, "{");

            InvalidOperationException error = Assert.Throws<InvalidOperationException>(
                () => store.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(TextExpanderSettings.ModuleName));

            Assert.IsInstanceOfType<JsonException>(error.InnerException);
            Assert.AreEqual(1, readAttempts);
        }

        [TestMethod]
        public void ReadRetriesTransientIOExceptionAndSucceeds()
        {
            var inner = new MockFileSystem();
            int readAttempts = 0;
            IFileSystem fileSystem = CreateInterceptedFileSystem(
                inner,
                onReadAllText: path =>
                {
                    if (++readAttempts == 1)
                    {
                        throw new IOException("Transient sharing violation.");
                    }

                    return inner.File.ReadAllText(path);
                });

            var store = new TextExpanderSettingsUtils(fileSystem);
            string settingsPath = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            WriteExisting(inner, settingsPath, "{\"properties\":{\"case_sensitive\":false}}");

            TextExpanderSettings loaded = store.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(TextExpanderSettings.ModuleName);

            Assert.AreEqual(2, readAttempts);
            Assert.IsFalse(loaded.Properties.CaseSensitive);
        }

        [TestMethod]
        public void BuildMutexSddlIncludesExpectedDaclAndMediumIntegrityLabel()
        {
            var standardUser = new SecurityIdentifier("S-1-5-21-100-200-300-1001");
            Assert.AreEqual(
                "D:P(A;;0x00100001;;;S-1-5-21-100-200-300-1001)(A;;GA;;;SY)(A;;GA;;;BA)S:(ML;;NW;;;ME)",
                TextExpanderSettingsUtils.BuildMutexSddl(standardUser));

            var localSystem = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            Assert.AreEqual(
                "D:P(A;;GA;;;SY)(A;;GA;;;BA)S:(ML;;NW;;;ME)",
                TextExpanderSettingsUtils.BuildMutexSddl(localSystem));
        }

        [TestMethod]
        public void NamedMutexAppliesRestrictedDaclAndMediumIntegrityLabelAndAllowsMinimalReopen()
        {
            var store = new TextExpanderSettingsUtils(new FileSystem());
            string settingsPath = Path.Combine(
                Path.GetTempPath(),
                "PowerToys-TextExpander-MutexDacl-" + Guid.NewGuid().ToString("N"),
                "settings.json");
            string mutexName = store.AtomicSettingsClaimName(settingsPath);

            using SafeWaitHandle createdHandle = TextExpanderSettingsUtils.CreateOrOpenNamedMutex(mutexName, settingsPath);
            Assert.IsFalse(createdHandle.IsInvalid);

            using SafeWaitHandle minimalHandle = NativeMethods.OpenMutex(
                NativeMethods.MutexDesiredAccess,
                inheritHandle: false,
                mutexName);
            Assert.IsFalse(minimalHandle.IsInvalid, "Reopening with SYNCHRONIZE | MUTEX_MODIFY_STATE must succeed.");

            using SafeWaitHandle reopenedHandle = TextExpanderSettingsUtils.CreateOrOpenNamedMutex(mutexName, settingsPath);
            Assert.IsFalse(reopenedHandle.IsInvalid);

            using SafeWaitHandle inspectHandle = NativeMethods.OpenMutex(
                NativeMethods.ReadControl,
                inheritHandle: false,
                mutexName);
            Assert.IsFalse(inspectHandle.IsInvalid);

            (string daclSddl, string labelSddl) = ReadMutexSecurityDescriptors(inspectHandle);
            Assert.IsTrue(
                labelSddl is "S:(ML;;NW;;;ME)" or "S:AI(ML;;NW;;;ME)",
                $"Unexpected mandatory integrity label SDDL: '{labelSddl}'.");

            var descriptor = new RawSecurityDescriptor(daclSddl);
            Assert.IsTrue(descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected));
            RawAcl? dacl = descriptor.DiscretionaryAcl;
            Assert.IsNotNull(dacl);

            using WindowsIdentity currentIdentity = WindowsIdentity.GetCurrent();
            SecurityIdentifier currentUser = currentIdentity.User!;
            var localSystem = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var builtinAdmins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

            int expectedAceCount = currentUser.Equals(localSystem) ? 2 : 3;
            Assert.AreEqual(expectedAceCount, dacl.Count);

            var seenSids = new HashSet<SecurityIdentifier>();
            foreach (GenericAce genericAce in dacl)
            {
                var ace = genericAce as CommonAce;
                Assert.IsNotNull(ace);
                Assert.AreEqual(AceQualifier.AccessAllowed, ace.AceQualifier);
                Assert.IsTrue(seenSids.Add(ace.SecurityIdentifier));

                if (ace.SecurityIdentifier.Equals(localSystem) || ace.SecurityIdentifier.Equals(builtinAdmins))
                {
                    Assert.AreEqual(
                        (int)NativeMethods.MutexAllAccess,
                        ace.AccessMask & (int)NativeMethods.MutexAllAccess);
                }
                else
                {
                    Assert.AreEqual(currentUser, ace.SecurityIdentifier);
                    Assert.AreEqual((int)NativeMethods.MutexDesiredAccess, ace.AccessMask);
                }
            }

            Assert.IsTrue(seenSids.Contains(localSystem));
            Assert.IsTrue(seenSids.Contains(builtinAdmins));
            if (!currentUser.Equals(localSystem))
            {
                Assert.IsTrue(seenSids.Contains(currentUser));
            }
        }

        [TestMethod]
        public void AcquireNamedMutexRecoversFromAbandonedMutex()
        {
            var store = new TextExpanderSettingsUtils(new FileSystem());
            string settingsPath = Path.Combine(
                Path.GetTempPath(),
                "PowerToys-TextExpander-MutexAbandoned-" + Guid.NewGuid().ToString("N"),
                "settings.json");
            string mutexName = store.AtomicSettingsClaimName(settingsPath);

            using SafeWaitHandle abandonedHandle = TextExpanderSettingsUtils.CreateOrOpenNamedMutex(mutexName, settingsPath);
            Exception? holderError = null;
            var abandoner = new Thread(() =>
            {
                try
                {
                    uint waitResult = NativeMethods.WaitForSingleObject(abandonedHandle, 5000);
                    if (waitResult != NativeMethods.WaitObject0)
                    {
                        throw new IOException($"Unexpected wait result {waitResult} while setting up abandoned mutex.");
                    }

                    // Exit thread intentionally without releasing the mutex so Windows marks it abandoned.
                }
                catch (Exception ex)
                {
                    holderError = ex;
                }
            })
            {
                IsBackground = true,
            };

            abandoner.Start();
            Assert.IsTrue(abandoner.Join(TimeSpan.FromSeconds(5)));
            Assert.IsNull(holderError);

            using (IDisposable recoveredLease = store.AcquireNamedMutex(settingsPath, TimeSpan.FromSeconds(5)))
            {
                Assert.IsNotNull(recoveredLease);
            }

            using (IDisposable followUpLease = store.AcquireNamedMutex(settingsPath, TimeSpan.FromSeconds(5)))
            {
                Assert.IsNotNull(followUpLease);
            }
        }

        [TestMethod]
        public void AcquireNamedMutexThrowsIOExceptionOnTimeout()
        {
            var store = new TextExpanderSettingsUtils(new FileSystem());
            string settingsPath = Path.Combine(
                Path.GetTempPath(),
                "PowerToys-TextExpander-MutexTimeout-" + Guid.NewGuid().ToString("N"),
                "settings.json");

            using var acquired = new ManualResetEventSlim(false);
            using var release = new ManualResetEventSlim(false);
            Exception? holderError = null;
            var holder = new Thread(() =>
            {
                try
                {
                    using IDisposable lease = store.AcquireNamedMutex(settingsPath, TimeSpan.FromSeconds(5));
                    acquired.Set();
                    release.Wait(TimeSpan.FromSeconds(10));
                }
                catch (Exception ex)
                {
                    holderError = ex;
                    acquired.Set();
                }
            })
            {
                IsBackground = true,
            };

            holder.Start();
            try
            {
                Assert.IsTrue(acquired.Wait(TimeSpan.FromSeconds(5)));
                Assert.IsNull(holderError);

                Assert.Throws<IOException>(() => store.AcquireNamedMutex(settingsPath, TimeSpan.FromMilliseconds(50)));
            }
            finally
            {
                release.Set();
                holder.Join(TimeSpan.FromSeconds(5));
            }
        }

        [TestMethod]
        public void MockFileSystemUsesInMemoryLockIsolatedFromOsNamedMutex()
        {
            var fileSystem = new MockFileSystem();
            var store = new TextExpanderSettingsUtils(fileSystem);
            string settingsPath = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            string mutexName = NamedMutexName(fileSystem.Path.GetFullPath(settingsPath));

            using var mutexAcquired = new ManualResetEventSlim(false);
            using var releaseMutex = new ManualResetEventSlim(false);
            Exception? holderError = null;
            var holder = new Thread(() =>
            {
                try
                {
                    using var mutex = new Mutex(initiallyOwned: false, mutexName);
                    bool owned = false;
                    try
                    {
                        try
                        {
                            owned = mutex.WaitOne(TimeSpan.FromSeconds(5));
                        }
                        catch (AbandonedMutexException)
                        {
                            owned = true;
                        }

                        if (!owned)
                        {
                            throw new IOException("Could not acquire test OS mutex.");
                        }

                        mutexAcquired.Set();
                        releaseMutex.Wait(TimeSpan.FromSeconds(10));
                    }
                    finally
                    {
                        if (owned)
                        {
                            mutex.ReleaseMutex();
                        }
                    }
                }
                catch (Exception ex)
                {
                    holderError = ex;
                    mutexAcquired.Set();
                }
            })
            {
                IsBackground = true,
            };

            holder.Start();
            try
            {
                Assert.IsTrue(mutexAcquired.Wait(TimeSpan.FromSeconds(5)));
                Assert.IsNull(holderError);

                store.SaveSettingsOrThrow(new TextExpanderSettings().ToJsonString(), TextExpanderSettings.ModuleName);
                TextExpanderSettings updated = store.UpdateOptions(properties => properties.CaseSensitive = false);
                TextExpanderSettings withPath = store.UpdateSnippetsPath(@"C:\Isolated\snippets.json");
                TextExpanderSettings readBack = store.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(TextExpanderSettings.ModuleName);

                Assert.IsFalse(updated.Properties.CaseSensitive);
                Assert.AreEqual(@"C:\Isolated\snippets.json", withPath.Properties.SnippetsPath);
                Assert.IsFalse(readBack.Properties.CaseSensitive);
                Assert.AreEqual(@"C:\Isolated\snippets.json", readBack.Properties.SnippetsPath);
            }
            finally
            {
                releaseMutex.Set();
                holder.Join(TimeSpan.FromSeconds(5));
            }
        }

        [TestMethod]
        public void SeparateMockFileSystemsDoNotContendOnLocks()
        {
            var firstFileSystem = new MockFileSystem();
            var secondFileSystem = new MockFileSystem();
            var firstStore = new TextExpanderSettingsUtils(firstFileSystem);
            var secondStore = new TextExpanderSettingsUtils(secondFileSystem);
            firstStore.SaveSettingsOrThrow(new TextExpanderSettings().ToJsonString(), TextExpanderSettings.ModuleName);
            secondStore.SaveSettingsOrThrow(new TextExpanderSettings().ToJsonString(), TextExpanderSettings.ModuleName);

            using var firstLocked = new ManualResetEventSlim(false);
            using var releaseFirst = new ManualResetEventSlim(false);

            Task first = Task.Run(() => firstStore.UpdateOptions(properties =>
            {
                firstLocked.Set();
                Assert.IsTrue(releaseFirst.Wait(TimeSpan.FromSeconds(5)));
                properties.CaseSensitive = false;
            }));

            try
            {
                Assert.IsTrue(firstLocked.Wait(TimeSpan.FromSeconds(5)));

                Task<TextExpanderSettings> second = Task.Run(() => secondStore.UpdateOptions(properties => properties.RequireWordBoundary = false));
                Assert.IsTrue(second.Wait(TimeSpan.FromSeconds(2)), "Independent mock file systems must not block each other.");
                Assert.IsFalse(second.Result.Properties.RequireWordBoundary);
            }
            finally
            {
                releaseFirst.Set();
            }

            Assert.IsTrue(first.Wait(TimeSpan.FromSeconds(5)));
        }

        private static string UniqueModuleName()
            => "TextExpanderSettingsTest-" + Guid.NewGuid().ToString("N");

        private static void WriteExisting(MockFileSystem fileSystem, string settingsPath, string content)
        {
            fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(settingsPath)!);
            fileSystem.File.WriteAllText(settingsPath, content);
        }

        private static int FilesBeside(MockFileSystem fileSystem, string settingsPath)
            => fileSystem.Directory.GetFiles(fileSystem.Path.GetDirectoryName(settingsPath)!).Length;

        private static string NamedMutexName(string fullSettingsPath)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(fullSettingsPath.ToUpperInvariant()));
            return @"Local\PowerToys.Settings.AtomicFile." + Convert.ToHexString(hash);
        }

        private static (string DaclSddl, string LabelSddl) ReadMutexSecurityDescriptors(SafeWaitHandle handle)
        {
            uint status = NativeMethods.GetSecurityInfo(
                handle,
                NativeMethods.SeKernelObject,
                NativeMethods.DaclSecurityInformation | NativeMethods.LabelSecurityInformation,
                out _,
                out _,
                out _,
                out _,
                out IntPtr securityDescriptor);
            Assert.AreEqual(0u, status, $"GetSecurityInfo failed with Win32 error {status}.");
            Assert.AreNotEqual(IntPtr.Zero, securityDescriptor);

            try
            {
                string daclSddl = ConvertSecurityDescriptorPartToSddl(securityDescriptor, NativeMethods.DaclSecurityInformation);
                string labelSddl = ConvertSecurityDescriptorPartToSddl(securityDescriptor, NativeMethods.LabelSecurityInformation);
                return (daclSddl, labelSddl);
            }
            finally
            {
                _ = NativeMethods.LocalFree(securityDescriptor);
            }
        }

        private static string ConvertSecurityDescriptorPartToSddl(IntPtr securityDescriptor, uint securityInformation)
        {
            bool converted = NativeMethods.ConvertSecurityDescriptorToStringSecurityDescriptor(
                securityDescriptor,
                NativeMethods.SddlRevision1,
                securityInformation,
                out IntPtr sddlPointer,
                out _);
            Assert.IsTrue(converted, $"ConvertSecurityDescriptorToStringSecurityDescriptor failed with Win32 error {Marshal.GetLastWin32Error()}.");
            try
            {
                return Marshal.PtrToStringUni(sddlPointer) ?? string.Empty;
            }
            finally
            {
                if (sddlPointer != IntPtr.Zero)
                {
                    _ = NativeMethods.LocalFree(sddlPointer);
                }
            }
        }

        private static IFileSystem CreateInterceptedFileSystem(
            MockFileSystem inner,
            Func<string, string>? onReadAllText = null,
            Action<string, string, bool>? onMove = null,
            Action<string, string, string?, bool>? onReplace = null)
        {
            var file = new Mock<IFile>();
            file.Setup(f => f.Exists(It.IsAny<string>()))
                .Returns((string path) => inner.File.Exists(path));
            file.Setup(f => f.Open(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
                .Returns((string path, FileMode mode, FileAccess access, FileShare share) => inner.File.Open(path, mode, access, share));
            file.Setup(f => f.ReadAllText(It.IsAny<string>()))
                .Returns((string path) => onReadAllText != null ? onReadAllText(path) : inner.File.ReadAllText(path));
            file.Setup(f => f.Delete(It.IsAny<string>()))
                .Callback((string path) => inner.File.Delete(path));
            file.Setup(f => f.Move(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()))
                .Callback((string source, string destination, bool overwrite) =>
                {
                    if (onMove != null)
                    {
                        onMove(source, destination, overwrite);
                    }
                    else
                    {
                        inner.File.Move(source, destination, overwrite);
                    }
                });
            file.Setup(f => f.Replace(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<bool>()))
                .Callback((string source, string destination, string? backup, bool ignoreMetadataErrors) =>
                {
                    if (onReplace != null)
                    {
                        onReplace(source, destination, backup, ignoreMetadataErrors);
                    }
                    else
                    {
                        inner.File.Replace(source, destination, backup, ignoreMetadataErrors);
                    }
                });

            var fileSystem = new Mock<IFileSystem>();
            fileSystem.SetupGet(fs => fs.File).Returns(file.Object);
            fileSystem.SetupGet(fs => fs.Directory).Returns(inner.Directory);
            fileSystem.SetupGet(fs => fs.Path).Returns(inner.Path);
            return fileSystem.Object;
        }

        private sealed class FailingPublishStore : TextExpanderSettingsUtils
        {
            private readonly MockFileSystem _fileSystem;

            public FailingPublishStore(MockFileSystem fileSystem)
                : base(fileSystem)
            {
                _fileSystem = fileSystem;
            }

            public string? LastStagedContents { get; private set; }

            protected override void PublishStagedSettingsFile(string stagingPath, string settingsPath)
            {
                LastStagedContents = _fileSystem.File.ReadAllText(stagingPath);
                throw new IOException("Injected atomic publish failure.");
            }
        }

        private static class NativeMethods
        {
            internal const uint SeKernelObject = 6;
            internal const uint ReadControl = 0x00020000;
            internal const uint MutexDesiredAccess = 0x00100001;
            internal const uint MutexAllAccess = 0x001F0001;
            internal const uint DaclSecurityInformation = 0x00000004;
            internal const uint LabelSecurityInformation = 0x00000010;
            internal const uint SddlRevision1 = 1;
            internal const uint WaitObject0 = 0x00000000;

            [DllImport("kernel32.dll", EntryPoint = "OpenMutexW", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern SafeWaitHandle OpenMutex(
                uint desiredAccess,
                [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
                string name);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);

            [DllImport("advapi32.dll", SetLastError = false)]
            internal static extern uint GetSecurityInfo(
                SafeWaitHandle handle,
                uint objectType,
                uint securityInfo,
                out IntPtr sidOwner,
                out IntPtr sidGroup,
                out IntPtr dacl,
                out IntPtr sacl,
                out IntPtr securityDescriptor);

            [DllImport("advapi32.dll", EntryPoint = "ConvertSecurityDescriptorToStringSecurityDescriptorW", CharSet = CharSet.Unicode, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool ConvertSecurityDescriptorToStringSecurityDescriptor(
                IntPtr securityDescriptor,
                uint requestedStringSdRevision,
                uint securityInformation,
                out IntPtr stringSecurityDescriptor,
                out uint stringSecurityDescriptorLen);

            [DllImport("kernel32.dll")]
            internal static extern IntPtr LocalFree(IntPtr memory);
        }
    }
}
