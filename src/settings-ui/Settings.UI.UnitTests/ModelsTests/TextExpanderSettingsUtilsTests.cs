// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Settings.UI.UnitTests.ModelsTests
{
    [TestClass]
    public class TextExpanderSettingsUtilsTests
    {
        [TestMethod]
        public void GetSettingsFilePathMatchesSettingsUtils()
        {
            var fileSystem = new MockFileSystem();
            var settingsUtils = new SettingsUtils(fileSystem);
            var store = new TextExpanderSettingsUtils(fileSystem);

            string expectedPath = settingsUtils.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            Assert.AreEqual(expectedPath, store.GetSettingsFilePath(TextExpanderSettings.ModuleName));
            Assert.AreEqual(expectedPath, store.GetSettingsFilePath());
            Assert.IsFalse(fileSystem.File.Exists(expectedPath));

            store.UpdateOptions(properties => properties.CaseSensitive = false);

            Assert.IsTrue(fileSystem.File.Exists(expectedPath));
        }

        [TestMethod]
        public void UpdateOptionsCreatesNewAndReplacesExistingWithoutStagingArtifacts()
        {
            using var folder = new TempSettingsFolder();
            TextExpanderSettingsUtils store = folder.CreateStore();

            TextExpanderSettings created = store.UpdateOptions(properties => properties.CaseSensitive = false);

            Assert.IsFalse(created.Properties.CaseSensitive);
            Assert.IsTrue(File.Exists(folder.SettingsPath));
            Assert.AreEqual(0, folder.GetStagingFiles().Length);

            TextExpanderSettings replaced = store.UpdateOptions(properties => properties.RequireWordBoundary = false);

            Assert.IsFalse(replaced.Properties.CaseSensitive);
            Assert.IsFalse(replaced.Properties.RequireWordBoundary);
            TextExpanderSettings reloaded = store.GetSettingsOrDefaultReadOnly();
            Assert.IsFalse(reloaded.Properties.CaseSensitive);
            Assert.IsFalse(reloaded.Properties.RequireWordBoundary);
            Assert.AreEqual(0, folder.GetStagingFiles().Length);
        }

        [TestMethod]
        public void UpdateOptionsPreservesUnchangedFlatOptions()
        {
            using var folder = new TempSettingsFolder();
            const string json = """
                {
                    "properties": {
                        "snippets_path": "C:\\Snippets",
                        "injection_backend": "type",
                        "clipboard_threshold_chars": 18,
                        "case_sensitive": false,
                        "require_word_boundary": true,
                        "treat_remaps_as_typing": false,
                        "word_boundary_keeps_space": false
                    }
                }
                """;
            File.WriteAllText(folder.SettingsPath, json);
            TextExpanderSettingsUtils store = folder.CreateStore();

            TextExpanderSettings updated = store.UpdateOptions(properties => properties.RequireWordBoundary = false);

            Assert.AreEqual(@"C:\Snippets", updated.Properties.SnippetsPath);
            Assert.AreEqual("type", updated.Properties.InjectionBackend);
            Assert.AreEqual(18, updated.Properties.ClipboardThresholdChars);
            Assert.IsFalse(updated.Properties.CaseSensitive);
            Assert.IsFalse(updated.Properties.RequireWordBoundary);
            Assert.IsFalse(updated.Properties.TreatRemapsAsTyping);
            Assert.IsFalse(updated.Properties.WordBoundaryKeepsSpace);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void UpdateOptionsCleansUpStagingFileWhenPublicationFails(bool existing)
        {
            var inner = new MockFileSystem();
            string? lastStagedContents = null;
            IFileSystem fileSystem = CreateInterceptedFileSystem(
                inner,
                onMove: (source, _, _) =>
                {
                    lastStagedContents = inner.File.ReadAllText(source);
                    throw new IOException("Injected atomic publish failure.");
                });
            var store = new TextExpanderSettingsUtils(fileSystem);
            string settingsPath = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            string original = new TextExpanderSettings().ToJsonString();
            if (existing)
            {
                WriteExisting(inner, settingsPath, original);
            }

            IOException error = Assert.Throws<IOException>(
                () => store.UpdateOptions(properties => properties.CaseSensitive = false));

            Assert.AreEqual("Injected atomic publish failure.", error.Message);
            Assert.IsNotNull(lastStagedContents);
            StringAssert.Contains(lastStagedContents, "\"case_sensitive\":false");
            if (existing)
            {
                Assert.AreEqual(original, inner.File.ReadAllText(settingsPath));
            }
            else
            {
                Assert.IsFalse(inner.File.Exists(settingsPath));
            }

            Assert.AreEqual(0, StagingFilesBeside(inner, settingsPath).Length);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void UpdateOptionsRetriesTransientMoveFailure(bool unauthorizedAccess)
        {
            var inner = new MockFileSystem();
            int moveAttempts = 0;
            IFileSystem fileSystem = CreateInterceptedFileSystem(
                inner,
                onMove: (source, destination, overwrite) =>
                {
                    Assert.IsTrue(overwrite);
                    if (++moveAttempts == 1)
                    {
                        throw unauthorizedAccess
                            ? new UnauthorizedAccessException("Transient destination lock.")
                            : new IOException("Transient sharing violation.");
                    }

                    inner.File.Move(source, destination, overwrite);
                });

            var store = new TextExpanderSettingsUtils(fileSystem);
            string settingsPath = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            WriteExisting(inner, settingsPath, new TextExpanderSettings().ToJsonString());

            TextExpanderSettings updated = store.UpdateOptions(properties => properties.CaseSensitive = false);

            Assert.AreEqual(2, moveAttempts);
            Assert.IsFalse(updated.Properties.CaseSensitive);
            Assert.IsFalse(store.GetSettingsOrDefaultReadOnly().Properties.CaseSensitive);
            Assert.AreEqual(0, StagingFilesBeside(inner, settingsPath).Length);
        }

        [TestMethod]
        public void UpdateOptionsAndUpdateSnippetsPathSerializeConcurrentlyOnRealLockFile()
        {
            using var folder = new TempSettingsFolder();
            File.WriteAllText(folder.SettingsPath, new TextExpanderSettings().ToJsonString());
            TextExpanderSettingsUtils optionsWriter = folder.CreateStore();
            TextExpanderSettingsUtils pathWriter = folder.CreateStore();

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
                Assert.IsFalse(second.Wait(TimeSpan.FromMilliseconds(150)), "The second writer must wait for the settings lock file.");
            }
            finally
            {
                releaseUpdate.Set();
            }

            Assert.IsTrue(Task.WaitAll(new Task[] { first, second }, TimeSpan.FromSeconds(5)));

            TextExpanderSettings finalSettings = optionsWriter.GetSettingsOrDefaultReadOnly();
            Assert.IsFalse(finalSettings.Properties.CaseSensitive);
            Assert.IsFalse(finalSettings.Properties.RequireWordBoundary);
            Assert.AreEqual(@"C:\Synced\snippets.json", finalSettings.Properties.SnippetsPath);
            Assert.AreEqual(0, folder.GetStagingFiles().Length);
        }

        [TestMethod]
        public void UpdateOptionsThrowsIOExceptionWhenLockFileTimesOut()
        {
            using var folder = new TempSettingsFolder();
            TextExpanderSettingsUtils store = folder.CreateStore(TimeSpan.FromMilliseconds(100));

            using (new FileStream(folder.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Throws<IOException>(() => store.UpdateOptions(properties => properties.CaseSensitive = false));
            }

            TextExpanderSettings updated = store.UpdateOptions(properties => properties.CaseSensitive = false);
            Assert.IsFalse(updated.Properties.CaseSensitive);
        }

        [TestMethod]
        public void ReadDoesNotBlockOnHeldWriteLockFile()
        {
            using var folder = new TempSettingsFolder();
            var initial = new TextExpanderSettings();
            initial.Properties.CaseSensitive = false;
            File.WriteAllText(folder.SettingsPath, initial.ToJsonString());

            TextExpanderSettingsUtils store = folder.CreateStore(TimeSpan.FromMilliseconds(100));
            using (new FileStream(folder.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                TextExpanderSettings loaded = store.GetSettingsOrDefaultReadOnly();
                Assert.IsFalse(loaded.Properties.CaseSensitive);
            }
        }

        [TestMethod]
        [DataRow("{")]
        [DataRow("{}")]
        [DataRow("{\"name\":\"TextExpander\"}")]
        [DataRow("null")]
        [DataRow("{\"properties\":null}")]
        [DataRow("{\"properties\":{\"snippets_path\":{\"value\":\"C:\\\\Snippets\"}}}")]
        [DataRow("{\"properties\":{\"snippets_path\":\"\\ud800\"}}")]
        public void UpdateOptionsAndUpdateSnippetsPathPreserveCorruptFile(string corruptJson)
        {
            using var folder = new TempSettingsFolder();
            File.WriteAllText(folder.SettingsPath, corruptJson);
            TextExpanderSettingsUtils store = folder.CreateStore();

            Assert.Throws<JsonException>(() => store.UpdateOptions(properties => properties.CaseSensitive = false));
            Assert.AreEqual(corruptJson, File.ReadAllText(folder.SettingsPath));

            Assert.Throws<JsonException>(() => store.UpdateSnippetsPath(@"C:\Snippets\work.json"));
            Assert.AreEqual(corruptJson, File.ReadAllText(folder.SettingsPath));
            Assert.AreEqual(0, folder.GetStagingFiles().Length);
        }

        [TestMethod]
        [DataRow("{\"properties\":{\"snippets_path\":null}}", "", "auto")]
        [DataRow("{\"properties\":{\"injection_backend\":null}}", "", "auto")]
        [DataRow("{\"properties\":{\"snippets_path\":null,\"injection_backend\":null,\"case_sensitive\":false}}", "", "auto")]
        public void ReadCoalescesNullStringProperties(string json, string expectedPath, string expectedBackend)
        {
            using var folder = new TempSettingsFolder();
            File.WriteAllText(folder.SettingsPath, json);
            TextExpanderSettingsUtils store = folder.CreateStore();

            TextExpanderSettings loaded = store.GetSettingsOrDefaultReadOnly();
            Assert.AreEqual(expectedPath, loaded.Properties.SnippetsPath);
            Assert.AreEqual(expectedBackend, loaded.Properties.InjectionBackend);

            TextExpanderSettings updated = store.UpdateOptions(properties => properties.RequireWordBoundary = false);
            Assert.AreEqual(expectedPath, updated.Properties.SnippetsPath);
            Assert.AreEqual(expectedBackend, updated.Properties.InjectionBackend);
            Assert.IsFalse(updated.Properties.RequireWordBoundary);
        }

        [TestMethod]
        public void ReadMissingFileReturnsDefaultsWithoutCreatingFile()
        {
            using var folder = new TempSettingsFolder();
            TextExpanderSettingsUtils store = folder.CreateStore();

            TextExpanderSettings loaded = store.GetSettingsOrDefaultReadOnly();

            Assert.IsTrue(loaded.Properties.CaseSensitive);
            Assert.IsTrue(loaded.Properties.RequireWordBoundary);
            Assert.AreEqual(string.Empty, loaded.Properties.SnippetsPath);
            Assert.AreEqual("auto", loaded.Properties.InjectionBackend);
            Assert.IsFalse(File.Exists(folder.SettingsPath));
            Assert.IsFalse(File.Exists(folder.LockPath));
        }

        [TestMethod]
        public void ReadCorruptJsonFailsFastWithoutRetry()
        {
            var inner = new MockFileSystem();
            int readAttempts = 0;
            IFileSystem fileSystem = CreateInterceptedFileSystem(
                inner,
                onOpenRead: (path, mode, access, share) =>
                {
                    Assert.AreEqual(FileShare.ReadWrite | FileShare.Delete, share);
                    readAttempts++;
                    return inner.File.Open(path, mode, access, share);
                });

            var store = new TextExpanderSettingsUtils(fileSystem);
            string settingsPath = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            WriteExisting(inner, settingsPath, "{");

            Assert.Throws<JsonException>(() => store.GetSettingsOrDefaultReadOnly());
            Assert.AreEqual(1, readAttempts);
        }

        [TestMethod]
        public void ReadRetriesTransientIOExceptionAndSucceeds()
        {
            var inner = new MockFileSystem();
            int readAttempts = 0;
            IFileSystem fileSystem = CreateInterceptedFileSystem(
                inner,
                onOpenRead: (path, mode, access, share) =>
                {
                    Assert.AreEqual(FileShare.ReadWrite | FileShare.Delete, share);
                    if (++readAttempts == 1)
                    {
                        throw new IOException("Transient sharing violation.");
                    }

                    return inner.File.Open(path, mode, access, share);
                });

            var store = new TextExpanderSettingsUtils(fileSystem);
            string settingsPath = store.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            WriteExisting(inner, settingsPath, "{\"properties\":{\"case_sensitive\":false}}");

            TextExpanderSettings loaded = store.GetSettingsOrDefaultReadOnly();

            Assert.AreEqual(2, readAttempts);
            Assert.IsFalse(loaded.Properties.CaseSensitive);
        }

        private static void WriteExisting(MockFileSystem fileSystem, string settingsPath, string content)
        {
            fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(settingsPath)!);
            fileSystem.File.WriteAllText(settingsPath, content);
        }

        private static string[] StagingFilesBeside(MockFileSystem fileSystem, string settingsPath)
        {
            return fileSystem.Directory.GetFiles(fileSystem.Path.GetDirectoryName(settingsPath)!, "*.tmp");
        }

        private static IFileSystem CreateInterceptedFileSystem(
            MockFileSystem inner,
            Func<string, FileMode, FileAccess, FileShare, FileSystemStream>? onOpenRead = null,
            Action<string, string, bool>? onMove = null)
        {
            var file = new Mock<IFile>();
            file.Setup(f => f.Exists(It.IsAny<string>()))
                .Returns((string path) => inner.File.Exists(path));
            file.Setup(f => f.Open(It.IsAny<string>(), It.IsAny<FileMode>(), It.IsAny<FileAccess>(), It.IsAny<FileShare>()))
                .Returns((string path, FileMode mode, FileAccess access, FileShare share) =>
                    access == FileAccess.Read && onOpenRead != null
                        ? onOpenRead(path, mode, access, share)
                        : inner.File.Open(path, mode, access, share));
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

            var fileSystem = new Mock<IFileSystem>();
            fileSystem.SetupGet(fs => fs.File).Returns(file.Object);
            fileSystem.SetupGet(fs => fs.Directory).Returns(inner.Directory);
            fileSystem.SetupGet(fs => fs.Path).Returns(inner.Path);
            return fileSystem.Object;
        }

        private sealed class TempSettingsFolder : IDisposable
        {
            private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("PowerToys-TextExpanderSettings-");

            public string DirectoryPath => _root.FullName;

            public string SettingsPath => Path.Combine(_root.FullName, SettingsUtils.DefaultFileName);

            public string LockPath => SettingsPath + ".lock";

            public TextExpanderSettingsUtils CreateStore(TimeSpan? lockTimeout = null)
            {
                return new TextExpanderSettingsUtils(new FileSystem(), SettingsPath, lockTimeout ?? TimeSpan.FromSeconds(5));
            }

            public string[] GetStagingFiles()
            {
                return Directory.GetFiles(DirectoryPath, "*.tmp");
            }

            public void Dispose()
            {
                _root.Delete(recursive: true);
            }
        }
    }
}
