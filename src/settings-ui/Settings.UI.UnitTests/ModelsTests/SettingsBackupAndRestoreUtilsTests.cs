// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.Settings.UI.UnitTests
{
    [TestClass]
    public sealed class SettingsBackupAndRestoreUtilsTests
    {
        private const string SettingsFile = "settings.json";
        private const string BackupConfiguration = """
            {
                "IncludeFiles": ["*settings.json"],
                "IgnoreFiles": [],
                "CustomRestoreSettings": {}
            }
            """;

        [TestMethod]
        public void RestoreSettings_UsesProvidedBackupDirectory()
        {
            using var folders = new BackupFolders();
            folders.WriteBackup("{\"value\":2}");
            string liveSettings = folders.WriteCurrent(SettingsFile, "{\"value\":1,\"keep\":true}");

            var result = folders.Service.RestoreSettings(folders.Current, folders.Backups);

            Assert.IsTrue(result.Success, result.Message);
            using JsonDocument restored = JsonDocument.Parse(File.ReadAllText(liveSettings));
            Assert.AreEqual(2, restored.RootElement.GetProperty("value").GetInt32());
            Assert.IsTrue(restored.RootElement.GetProperty("keep").GetBoolean());
        }

        [TestMethod]
        public void BackupSettings_ComparesAgainstProvidedBackupDirectory()
        {
            using var folders = new BackupFolders();
            folders.WriteBackup("{\"value\":1}");
            folders.WriteCurrent(SettingsFile, "{\"value\":1}");

            var unchanged = folders.Service.BackupSettings(folders.Current, folders.Backups, dryRun: false);

            Assert.IsFalse(unchanged.Success);
            Assert.AreEqual("General_SettingsBackupAndRestore_NothingToBackup", unchanged.Message);
            Assert.IsTrue(unchanged.LastBackupExists);
            Assert.AreEqual(1, folders.GetBackupCount());

            folders.WriteCurrent(SettingsFile, "{\"value\":2}");

            var changed = folders.Service.BackupSettings(folders.Current, folders.Backups, dryRun: false);

            Assert.IsTrue(changed.Success, changed.Message);
            Assert.IsTrue(changed.LastBackupExists);
            Assert.AreEqual(2, folders.GetBackupCount());
            using ZipArchive newest = folders.OpenLatestBackup();
            using JsonDocument settings = ReadArchiveEntry(newest, SettingsFile);
            Assert.AreEqual(2, settings.RootElement.GetProperty("value").GetInt32());
        }

        private static JsonDocument ReadArchiveEntry(ZipArchive archive, string relativePath)
        {
            ZipArchiveEntry entry = archive.GetEntry(relativePath.TrimStart('\\').Replace('\\', '/'));
            Assert.IsNotNull(entry);
            using Stream contents = entry.Open();
            return JsonDocument.Parse(contents);
        }

        private sealed class BackupFolders : IDisposable
        {
            private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("PowerToys-SettingsBackupTests-");

            public BackupFolders()
            {
                Current = _root.CreateSubdirectory("live").FullName;
                Backups = _root.CreateSubdirectory("backups").FullName;
                string staging = _root.CreateSubdirectory("staging").FullName;

                Service = new SettingsBackupAndRestoreUtils(() => staging, () => BackupConfiguration);
            }

            public string Current { get; }

            public string Backups { get; }

            public SettingsBackupAndRestoreUtils Service { get; }

            public string WriteCurrent(string relativePath, string json)
            {
                string path = Path.Combine(Current, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, json);
                return path;
            }

            public void WriteBackup(string settings)
            {
                string backupId = DateTime.UtcNow.AddDays(-1).ToFileTimeUtc().ToString(CultureInfo.InvariantCulture);
                using ZipArchive archive = ZipFile.Open(Path.Combine(Backups, $"settings_{backupId}.ptb"), ZipArchiveMode.Create);
                WriteEntry(archive, SettingsFile, settings);
                WriteEntry(archive, "manifest.json", "{}");
            }

            public int GetBackupCount() => Directory.GetFiles(Backups, "*.ptb").Length;

            public ZipArchive OpenLatestBackup()
            {
                string latest = Directory.GetFiles(Backups, "*.ptb").OrderByDescending(path => path, StringComparer.Ordinal).First();
                return ZipFile.OpenRead(latest);
            }

            public void Dispose()
            {
                try
                {
                    _root.Delete(recursive: true);
                }
                catch (IOException)
                {
                    // Best-effort cleanup if background RemoveOldBackups briefly holds a directory handle.
                }
            }

            private static void WriteEntry(ZipArchive archive, string relativePath, string contents)
            {
                using var writer = new StreamWriter(archive.CreateEntry(relativePath).Open());
                writer.Write(contents);
            }
        }
    }
}
