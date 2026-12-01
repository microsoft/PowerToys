// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.TextExpander.Storage;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CommonLibTest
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
            Assert.AreEqual(@"C:\Synced\snippets.json", finalSettings.Properties.SnippetsPath.Value);
            Assert.AreEqual(1, FilesBeside(fileSystem, settingsPath));
        }

        [TestMethod]
        [DataRow("{")]
        [DataRow("null")]
        [DataRow("{\"properties\":null}")]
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
        public void MockFileSystemUsesInMemoryLockIsolatedFromOsNamedMutex()
        {
            var fileSystem = new MockFileSystem();
            var store = new TextExpanderSettingsUtils(fileSystem);
            string settingsPath = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            string mutexName = NamedMutexName(fileSystem.Path.GetFullPath(settingsPath));

            using var mutexAcquired = new ManualResetEventSlim(false);
            using var releaseMutex = new ManualResetEventSlim(false);
            Exception holderError = null;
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
                Assert.AreEqual(@"C:\Isolated\snippets.json", withPath.Properties.SnippetsPath.Value);
                Assert.IsFalse(readBack.Properties.CaseSensitive);
                Assert.AreEqual(@"C:\Isolated\snippets.json", readBack.Properties.SnippetsPath.Value);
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
            fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(settingsPath));
            fileSystem.File.WriteAllText(settingsPath, content);
        }

        private static int FilesBeside(MockFileSystem fileSystem, string settingsPath)
            => fileSystem.Directory.GetFiles(fileSystem.Path.GetDirectoryName(settingsPath)).Length;

        private static string NamedMutexName(string fullSettingsPath)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(fullSettingsPath.ToUpperInvariant()));
            return @"Local\PowerToys.Settings.AtomicFile." + Convert.ToHexString(hash);
        }

        private static IFileSystem CreateInterceptedFileSystem(
            MockFileSystem inner,
            Action<string, string, bool> onMove = null,
            Action<string, string, string, bool> onReplace = null)
        {
            var file = new Mock<IFile>();
            file.Setup(f => f.Exists(It.IsAny<string>()))
                .Returns((string path) => inner.File.Exists(path));
            file.Setup(f => f.Open(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
                .Returns((string path, FileMode mode, FileAccess access, FileShare share) => inner.File.Open(path, mode, access, share));
            file.Setup(f => f.ReadAllText(It.IsAny<string>()))
                .Returns((string path) => inner.File.ReadAllText(path));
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
            file.Setup(f => f.Replace(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()))
                .Callback((string source, string destination, string backup, bool ignoreMetadataErrors) =>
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

            public string LastStagedContents { get; private set; }

            protected override void PublishStagedSettingsFile(string stagingPath, string settingsPath)
            {
                LastStagedContents = _fileSystem.File.ReadAllText(stagingPath);
                throw new IOException("Injected atomic publish failure.");
            }
        }
    }
}
