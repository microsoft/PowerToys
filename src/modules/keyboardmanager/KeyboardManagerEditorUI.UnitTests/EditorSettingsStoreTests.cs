// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using KeyboardManagerEditorUI.Interop;
using KeyboardManagerEditorUI.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public class EditorSettingsStoreTests
    {
        private const string MappingId = "00000000-0000-0000-0000-000000000001";
        private const string InactiveId = "00000000-0000-0000-0000-000000000002";
        private const string SharedId = "00000000-0000-0000-0000-000000000003";
        private const string OtherProfileId = "00000000-0000-0000-0000-000000000004";
        private static readonly string[] PrimaryProfiles = { "Primary" };
        private static readonly string[] SecondaryProfiles = { "Secondary" };
        private static readonly string[] SharedProfiles = { "Primary", "Secondary" };
        private static readonly string[] SelectedMappingIds = { MappingId };
        private string _directory = null!;
        private EditorSettingsStore _store = null!;

        [TestInitialize]
        public void Initialize()
        {
            // Keep disposable test data under the build output, never in the user's PowerToys settings.
            _directory = Path.Combine(AppContext.BaseDirectory, "StorageTestData", Guid.NewGuid().ToString("N"));
            _store = new EditorSettingsStore(new EditorSettingsPaths(_directory));
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }

        [TestMethod]
        [DataRow(ShortcutOperationType.RemapShortcut)]
        [DataRow(ShortcutOperationType.RemapText)]
        [DataRow(ShortcutOperationType.RunProgram)]
        [DataRow(ShortcutOperationType.OpenUri)]
        public void Toggle_RoundTripsOffAndOnWithoutLosingIdentityOrOtherProfiles(ShortcutOperationType operation)
        {
            EditorSettings settings = Seed(operation);
            foreach (bool active in new[] { false, true })
            {
                using (FileStream transaction = _store.TryAcquireMappingTransactionLock(0))
                {
                    Assert.IsNotNull(transaction);
                    Assert.IsTrue(_store.TryReload(out settings));
                    Assert.IsTrue(SettingsManager.TryApplyShortcutKeyMappingActiveState(settings, MappingId, active, "Primary"));
                    Assert.IsTrue(_store.WriteSettings(settings));
                }

                settings = ReloadFromAnotherStore();
                Assert.AreEqual(active, settings.ShortcutSettingsDictionary[MappingId].IsActive);
                Assert.AreEqual(MappingId, settings.ShortcutSettingsDictionary[MappingId].Id);
                Assert.AreEqual(CreateMapping(operation), settings.ShortcutSettingsDictionary[MappingId].Shortcut);
                AssertUnrelatedRowsAndIndexes(settings, operation);
            }
        }

        [TestMethod]
        [DataRow(ShortcutOperationType.RemapShortcut)]
        [DataRow(ShortcutOperationType.RemapText)]
        [DataRow(ShortcutOperationType.RunProgram)]
        [DataRow(ShortcutOperationType.OpenUri)]
        public void Edit_PreservesUuidAndProfileWhileUpdatingPayloadAndOperationIndex(ShortcutOperationType operation)
        {
            EditorSettings settings = Seed(operation);
            ShortcutOperationType replacementType = (ShortcutOperationType)(((int)operation + 1) % 4);
            ShortcutKeyMapping edited = CreateMapping(replacementType, edited: true);
            Assert.IsTrue(SettingsManager.TryApplyShortcutKeyMapping(settings, edited, MappingId, "Primary"));
            Assert.IsTrue(_store.WriteSettings(settings));

            settings = ReloadFromAnotherStore();
            Assert.AreEqual(edited, settings.ShortcutSettingsDictionary[MappingId].Shortcut);
            Assert.AreEqual(MappingId, settings.ShortcutSettingsDictionary[MappingId].Id);
            Assert.IsTrue(settings.ShortcutSettingsDictionary[MappingId].IsActive);
            CollectionAssert.AreEqual(PrimaryProfiles, settings.ShortcutSettingsDictionary[MappingId].Profiles);
            CollectionAssert.Contains(settings.ShortcutsByOperationType[replacementType], MappingId);
            CollectionAssert.DoesNotContain(settings.ShortcutsByOperationType[operation], MappingId);
            AssertUnrelatedRowsAndIndexes(settings, operation);
        }

        [TestMethod]
        [DataRow(ShortcutOperationType.RemapShortcut)]
        [DataRow(ShortcutOperationType.RemapText)]
        [DataRow(ShortcutOperationType.RunProgram)]
        [DataRow(ShortcutOperationType.OpenUri)]
        public void Delete_RemovesOnlySelectedUuidAndUpdatesBothIndexes(ShortcutOperationType operation)
        {
            EditorSettings settings = Seed(operation);
            Assert.IsTrue(SettingsManager.TryApplyShortcutKeyMappingRemoval(settings, MappingId, "Primary"));
            Assert.IsTrue(_store.WriteSettings(settings));

            settings = ReloadFromAnotherStore();
            Assert.IsFalse(settings.ShortcutSettingsDictionary.ContainsKey(MappingId));
            Assert.IsFalse(settings.ShortcutsByOperationType.Values.Any(ids => ids.Contains(MappingId)));
            Assert.IsFalse(settings.ProfileDictionary.Values.Any(ids => ids.Contains(MappingId)));
            AssertUnrelatedRowsAndIndexes(settings, operation);
        }

        [TestMethod]
        [DataRow(ShortcutOperationType.RemapShortcut)]
        [DataRow(ShortcutOperationType.RemapText)]
        [DataRow(ShortcutOperationType.RunProgram)]
        [DataRow(ShortcutOperationType.OpenUri)]
        public void EditInactiveMapping_ReactivatesTheSameUuidWithoutDroppingOtherInactiveRows(ShortcutOperationType operation)
        {
            EditorSettings settings = Seed(operation);
            ShortcutKeyMapping edited = CreateMapping(operation, edited: true);
            Assert.IsTrue(SettingsManager.TryApplyShortcutKeyMapping(settings, edited, InactiveId, "Primary"));
            Assert.IsTrue(_store.WriteSettings(settings));

            settings = ReloadFromAnotherStore();
            Assert.AreEqual(InactiveId, settings.ShortcutSettingsDictionary[InactiveId].Id);
            Assert.AreEqual(edited, settings.ShortcutSettingsDictionary[InactiveId].Shortcut);
            Assert.IsTrue(settings.ShortcutSettingsDictionary[InactiveId].IsActive);
            Assert.IsFalse(settings.ShortcutSettingsDictionary[SharedId].IsActive);
            CollectionAssert.Contains(settings.ShortcutsByOperationType[operation], InactiveId);
            CollectionAssert.Contains(settings.ProfileDictionary["Primary"], InactiveId);
            Assert.AreEqual(4, settings.ShortcutSettingsDictionary.Count);
        }

        [TestMethod]
        [DataRow(ShortcutOperationType.RemapShortcut)]
        [DataRow(ShortcutOperationType.RemapText)]
        [DataRow(ShortcutOperationType.RunProgram)]
        [DataRow(ShortcutOperationType.OpenUri)]
        public void DeleteInactiveMapping_RemovesItsMetadataWithoutRemovingOtherProfiles(ShortcutOperationType operation)
        {
            EditorSettings settings = Seed(operation);
            Assert.IsTrue(SettingsManager.TryApplyShortcutKeyMappingRemoval(settings, InactiveId, "Primary"));
            Assert.IsTrue(_store.WriteSettings(settings));

            settings = ReloadFromAnotherStore();
            Assert.IsFalse(settings.ShortcutSettingsDictionary.ContainsKey(InactiveId));
            Assert.IsFalse(settings.ProfileDictionary.Values.Any(ids => ids.Contains(InactiveId)));
            Assert.IsFalse(settings.ShortcutsByOperationType.Values.Any(ids => ids.Contains(InactiveId)));
            CollectionAssert.AreEqual(SharedProfiles, settings.ShortcutSettingsDictionary[SharedId].Profiles);
            Assert.IsFalse(settings.ShortcutSettingsDictionary[SharedId].IsActive);
            Assert.IsTrue(settings.ShortcutSettingsDictionary[OtherProfileId].IsActive);
            Assert.AreEqual(3, settings.ShortcutSettingsDictionary.Count);
        }

        [TestMethod]
        [DataRow(ShortcutOperationType.RemapShortcut)]
        [DataRow(ShortcutOperationType.RemapText)]
        [DataRow(ShortcutOperationType.RunProgram)]
        [DataRow(ShortcutOperationType.OpenUri)]
        public void EditSharedMapping_SplitsOnlyTheEditedProfileAndPreservesOriginalUuid(ShortcutOperationType operation)
        {
            EditorSettings settings = Seed(operation);
            ShortcutKeyMapping edited = CreateMapping(operation, edited: true);
            Assert.IsTrue(SettingsManager.TryApplyShortcutKeyMapping(settings, edited, SharedId, "Primary"));
            Assert.IsTrue(_store.WriteSettings(settings));

            settings = ReloadFromAnotherStore();
            ShortcutSettings original = settings.ShortcutSettingsDictionary[SharedId];
            Assert.AreEqual(SharedId, original.Id);
            Assert.IsFalse(original.IsActive);
            Assert.AreEqual(CreateMapping(operation), original.Shortcut);
            CollectionAssert.AreEqual(SecondaryProfiles, original.Profiles);
            KeyValuePair<string, ShortcutSettings> replacement = settings.ShortcutSettingsDictionary.Single(entry =>
                entry.Key != MappingId && entry.Key != InactiveId && entry.Key != SharedId && entry.Key != OtherProfileId);
            Assert.IsTrue(Guid.TryParse(replacement.Key, out _));
            Assert.AreEqual(replacement.Key, replacement.Value.Id);
            Assert.IsTrue(replacement.Value.IsActive);
            Assert.AreEqual(edited, replacement.Value.Shortcut);
            CollectionAssert.AreEqual(PrimaryProfiles, replacement.Value.Profiles);
            CollectionAssert.DoesNotContain(settings.ProfileDictionary["Primary"], SharedId);
            CollectionAssert.Contains(settings.ProfileDictionary["Secondary"], SharedId);
            CollectionAssert.Contains(settings.ShortcutsByOperationType[operation], replacement.Key);
        }

        [TestMethod]
        [DataRow(ShortcutOperationType.RemapShortcut)]
        [DataRow(ShortcutOperationType.RemapText)]
        [DataRow(ShortcutOperationType.RunProgram)]
        [DataRow(ShortcutOperationType.OpenUri)]
        public void DeleteSharedMapping_PreservesTheOtherProfilesEntry(ShortcutOperationType operation)
        {
            EditorSettings settings = Seed(operation);
            Assert.IsTrue(SettingsManager.TryApplyShortcutKeyMappingRemoval(settings, SharedId, "Primary"));
            Assert.IsTrue(_store.WriteSettings(settings));

            settings = ReloadFromAnotherStore();
            ShortcutSettings preserved = settings.ShortcutSettingsDictionary[SharedId];
            Assert.AreEqual(SharedId, preserved.Id);
            Assert.IsFalse(preserved.IsActive);
            CollectionAssert.AreEqual(SecondaryProfiles, preserved.Profiles);
            CollectionAssert.Contains(settings.ShortcutsByOperationType[operation], SharedId);
            CollectionAssert.DoesNotContain(settings.ProfileDictionary["Primary"], SharedId);
            CollectionAssert.Contains(settings.ProfileDictionary["Secondary"], SharedId);
        }

        [TestMethod]
        public void RejectedMetadataOperations_LeaveFileBytesAndLoadedRowsUnchanged()
        {
            EditorSettings settings = Seed(ShortcutOperationType.RemapText);
            byte[] originalBytes = File.ReadAllBytes(_store.Paths.SettingsFilePath);
            Assert.IsFalse(SettingsManager.TryApplyShortcutKeyMapping(settings, CreateMapping(ShortcutOperationType.OpenUri), OtherProfileId, "Primary"));
            Assert.IsFalse(SettingsManager.TryApplyShortcutKeyMappingRemoval(settings, OtherProfileId, "Primary"));
            Assert.IsFalse(SettingsManager.TryApplyShortcutKeyMappingActiveState(settings, OtherProfileId, false, "Primary"));
            Assert.IsFalse(SettingsManager.TryApplyShortcutKeyMappingRemoval(settings, Guid.NewGuid().ToString()));
            Assert.IsFalse(_store.HasSettingsChangedOnDisk(settings));
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(_store.Paths.SettingsFilePath));
            AssertUnrelatedRowsAndIndexes(ReloadFromAnotherStore(), ShortcutOperationType.RemapText);
        }

        [TestMethod]
        public void MissingFile_ReloadFailsWithoutCreatingFilesOrDirectory()
        {
            Assert.IsFalse(_store.TryReload(out EditorSettings settings));
            Assert.AreEqual(0, settings.ShortcutSettingsDictionary.Count);
            Assert.IsTrue(_store.HasSettingsChangedOnDisk(settings));
            Assert.IsFalse(Directory.Exists(_directory));
        }

        [TestMethod]
        public void DeletedFile_IsDetectedAndFailedReloadDoesNotMutateTheLoadedSnapshot()
        {
            EditorSettings loaded = Seed(ShortcutOperationType.OpenUri);
            File.Delete(_store.Paths.SettingsFilePath);

            Assert.IsTrue(_store.HasSettingsChangedOnDisk(loaded));
            Assert.IsFalse(_store.TryReload(out _));
            Assert.AreEqual(4, loaded.ShortcutSettingsDictionary.Count);
            Assert.IsFalse(File.Exists(_store.Paths.SettingsFilePath));
        }

        [TestMethod]
        public void CorruptFile_ReloadFailsAndPreservesExactBytes()
        {
            Directory.CreateDirectory(_directory);
            byte[] corrupt = Encoding.UTF8.GetBytes("{ \"ShortcutSettingsDictionary\": [ broken \r\n");
            File.WriteAllBytes(_store.Paths.SettingsFilePath, corrupt);

            Assert.IsFalse(_store.TryReload(out _));
            CollectionAssert.AreEqual(corrupt, File.ReadAllBytes(_store.Paths.SettingsFilePath));
            Assert.ThrowsExactly<JsonException>(() => _store.HasSettingsChangedOnDisk(new EditorSettings()));
            AssertNoTemporaryFiles();
        }

        [TestMethod]
        public void ReadLock_ReloadFailsWithoutChangingFileAndSucceedsAfterRelease()
        {
            Seed(ShortcutOperationType.RunProgram);
            byte[] original = File.ReadAllBytes(_store.Paths.SettingsFilePath);
            using (var locked = new FileStream(_store.Paths.SettingsFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.IsFalse(_store.TryReload(out _));
            }

            Assert.IsTrue(_store.TryReload(out EditorSettings settings));
            Assert.AreEqual(4, settings.ShortcutSettingsDictionary.Count);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(_store.Paths.SettingsFilePath));
        }

        [TestMethod]
        public void WriteLock_FailedReplacePreservesOriginalBytesAndCleansTemporaryFile()
        {
            EditorSettings settings = Seed(ShortcutOperationType.OpenUri);
            byte[] original = File.ReadAllBytes(_store.Paths.SettingsFilePath);
            settings.ShortcutSettingsDictionary.Clear();
            using (var locked = new FileStream(_store.Paths.SettingsFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.IsFalse(_store.WriteSettings(settings));
            }

            CollectionAssert.AreEqual(original, File.ReadAllBytes(_store.Paths.SettingsFilePath));
            Assert.AreEqual(4, ReloadFromAnotherStore().ShortcutSettingsDictionary.Count);
            AssertNoTemporaryFiles();
        }

        [TestMethod]
        public void ReadOnlyDestination_FailedWritePreservesOriginalAndCleansTemporaryFile()
        {
            EditorSettings settings = Seed(ShortcutOperationType.RemapText);
            byte[] original = File.ReadAllBytes(_store.Paths.SettingsFilePath);
            File.SetAttributes(_store.Paths.SettingsFilePath, FileAttributes.ReadOnly);
            try
            {
                settings.ShortcutSettingsDictionary.Clear();
                Assert.IsFalse(_store.WriteSettings(settings));
                CollectionAssert.AreEqual(original, File.ReadAllBytes(_store.Paths.SettingsFilePath));
                AssertNoTemporaryFiles();
            }
            finally
            {
                File.SetAttributes(_store.Paths.SettingsFilePath, FileAttributes.Normal);
            }
        }

        [TestMethod]
        public void DirectoryAtSettingsPath_WriteAndReloadFailWithoutDeletingIt()
        {
            Directory.CreateDirectory(_store.Paths.SettingsFilePath);
            Assert.IsFalse(_store.WriteSettings(new EditorSettings()));
            Assert.IsFalse(_store.TryReload(out _));
            Assert.IsTrue(Directory.Exists(_store.Paths.SettingsFilePath));
            AssertNoTemporaryFiles();
        }

        [TestMethod]
        public void FileAtSettingsDirectory_WriteFailsAndPreservesObstruction()
        {
            Directory.CreateDirectory(_directory);
            string obstruction = Path.Combine(_directory, "not-a-directory");
            File.WriteAllText(obstruction, "keep");
            var store = new EditorSettingsStore(new EditorSettingsPaths(obstruction));
            Assert.IsFalse(store.WriteSettings(new EditorSettings()));
            Assert.AreEqual("keep", File.ReadAllText(obstruction));
            AssertNoTemporaryFiles();
        }

        [TestMethod]
        public void OpenReader_ReplacementFailurePreservesBytesThenSucceedsAfterReaderCloses()
        {
            EditorSettings settings = Seed(ShortcutOperationType.RemapShortcut);
            byte[] original = File.ReadAllBytes(_store.Paths.SettingsFilePath);
            settings.ShortcutSettingsDictionary[MappingId].Shortcut.TargetKeys = "70";
            using (var oldReader = new FileStream(_store.Paths.SettingsFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                // Preserve the existing Windows File.Move overwrite behavior, which rejects an open destination.
                Assert.IsFalse(_store.WriteSettings(settings));
                using var previousContents = new MemoryStream();
                oldReader.CopyTo(previousContents);
                CollectionAssert.AreEqual(original, previousContents.ToArray());
                CollectionAssert.AreEqual(original, File.ReadAllBytes(_store.Paths.SettingsFilePath));
                AssertNoTemporaryFiles();
            }

            Assert.IsTrue(_store.WriteSettings(settings));
            Assert.AreEqual("70", ReloadFromAnotherStore().ShortcutSettingsDictionary[MappingId].Shortcut.TargetKeys);
            AssertNoTemporaryFiles();
        }

        [TestMethod]
        public void Reload_SeesExternalReplacementWithoutRewritingOrMutatingPreviouslyLoadedSettings()
        {
            EditorSettings previous = Seed(ShortcutOperationType.RemapText);
            EditorSettings restored = ReloadFromAnotherStore();
            restored.ShortcutSettingsDictionary[MappingId].IsActive = false;
            string replacementJson = JsonSerializer.Serialize(restored);
            File.WriteAllText(_store.Paths.SettingsFilePath, replacementJson);
            byte[] replacementBytes = File.ReadAllBytes(_store.Paths.SettingsFilePath);

            Assert.IsTrue(_store.HasSettingsChangedOnDisk(previous));
            Assert.IsTrue(_store.TryReload(out EditorSettings reloaded));
            Assert.IsFalse(reloaded.ShortcutSettingsDictionary[MappingId].IsActive);
            Assert.IsTrue(previous.ShortcutSettingsDictionary[MappingId].IsActive);
            Assert.IsFalse(_store.HasSettingsChangedOnDisk(reloaded));
            CollectionAssert.AreEqual(replacementBytes, File.ReadAllBytes(_store.Paths.SettingsFilePath));
        }

        [TestMethod]
        public void Reload_NormalizesLegacyIndexesWithoutRewritingDisk()
        {
            Directory.CreateDirectory(_directory);
            var settings = new EditorSettings
            {
                ShortcutSettingsDictionary = new Dictionary<string, ShortcutSettings>
                {
                    [MappingId] = new ShortcutSettings
                    {
                        Id = "stale",
                        Shortcut = CreateMapping(ShortcutOperationType.RemapText),
                        Profiles = new List<string> { "Primary", "Primary" },
                    },
                },
            };
            byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(settings));
            File.WriteAllBytes(_store.Paths.SettingsFilePath, bytes);

            Assert.IsTrue(_store.TryReload(out EditorSettings loaded));
            Assert.AreEqual(MappingId, loaded.ShortcutSettingsDictionary[MappingId].Id);
            CollectionAssert.AreEqual(SelectedMappingIds, loaded.ShortcutsByOperationType[ShortcutOperationType.RemapText]);
            CollectionAssert.AreEqual(SelectedMappingIds, loaded.ProfileDictionary["Primary"]);
            Assert.IsFalse(_store.HasSettingsChangedOnDisk(loaded));
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_store.Paths.SettingsFilePath));
        }

        [TestMethod]
        public void TransactionLock_IsExclusiveAcrossStoreInstancesAndReleasedOnDispose()
        {
            var second = new EditorSettingsStore(new EditorSettingsPaths(_directory));
            using (FileStream firstLock = _store.TryAcquireMappingTransactionLock(0))
            {
                Assert.IsNotNull(firstLock);
                using FileStream rejected = second.TryAcquireMappingTransactionLock(75);
                Assert.IsNull(rejected);
            }

            using FileStream reacquired = second.TryAcquireMappingTransactionLock(0);
            Assert.IsNotNull(reacquired);
        }

        [TestMethod]
        public void TransactionLock_IsReleasedWhenMutationThrows()
        {
            Assert.ThrowsExactly<InvalidOperationException>(() =>
            {
                using FileStream transaction = _store.TryAcquireMappingTransactionLock(0);
                Assert.IsNotNull(transaction);
                throw new InvalidOperationException("Simulated caller failure");
            });

            using FileStream reacquired = _store.TryAcquireMappingTransactionLock(0);
            Assert.IsNotNull(reacquired);
        }

        [TestMethod]
        public void SeparateStores_DoNotSharePathsOrSettings()
        {
            Seed(ShortcutOperationType.RemapText);
            var second = new EditorSettingsStore(new EditorSettingsPaths(Path.Combine(_directory, "other")));
            Assert.IsTrue(second.WriteSettings(new EditorSettings { ActiveProfile = "Independent" }));
            Assert.IsTrue(second.TryReload(out EditorSettings settings));
            Assert.AreEqual("Independent", settings.ActiveProfile);
            Assert.AreEqual(0, settings.ShortcutSettingsDictionary.Count);
            Assert.AreEqual(4, ReloadFromAnotherStore().ShortcutSettingsDictionary.Count);
        }

        private EditorSettings Seed(ShortcutOperationType operation)
        {
            var settings = new EditorSettings { ActiveProfile = "Primary", SortOrder = MappingSortOrder.AlphabeticalDescending };
            settings.ShortcutSettingsDictionary[MappingId] = CreateRow(operation, true, "Primary");
            settings.ShortcutSettingsDictionary[InactiveId] = CreateRow(operation, false, "Primary");
            settings.ShortcutSettingsDictionary[SharedId] = CreateRow(operation, false, "Primary", "Secondary");
            settings.ShortcutSettingsDictionary[OtherProfileId] = CreateRow(operation, true, "Secondary");
            SettingsManager.NormalizeSettings(settings);
            Assert.IsTrue(_store.WriteSettings(settings));
            return ReloadFromAnotherStore();
        }

        private EditorSettings ReloadFromAnotherStore()
        {
            var store = new EditorSettingsStore(new EditorSettingsPaths(_directory));
            Assert.IsTrue(store.TryReload(out EditorSettings settings));
            return settings;
        }

        private void AssertNoTemporaryFiles() =>
            Assert.AreEqual(0, Directory.GetFiles(_directory, "editorSettings.*.tmp").Length);

        private static ShortcutSettings CreateRow(ShortcutOperationType operation, bool active, params string[] profiles) =>
            new()
            {
                Shortcut = CreateMapping(operation),
                IsActive = active,
                Profiles = profiles.ToList(),
            };

        private static ShortcutKeyMapping CreateMapping(ShortcutOperationType operation, bool edited = false) =>
            new()
            {
                OperationType = operation,
                OriginalKeys = "162;65",
                TargetKeys = operation == ShortcutOperationType.RemapShortcut ? edited ? "164;67" : "164;66" : string.Empty,
                TargetText = operation == ShortcutOperationType.RemapText ? edited ? "edited text \u03bb\r\n" : "original text \u03bb\r\n" : string.Empty,
                ProgramPath = operation == ShortcutOperationType.RunProgram ? @"C:\Program Files\Example\app.exe" : string.Empty,
                ProgramArgs = operation == ShortcutOperationType.RunProgram ? edited ? "--edited \"two words\"" : "--original \"two words\"" : string.Empty,
                StartInDirectory = operation == ShortcutOperationType.RunProgram ? @"C:\Program Files\Example" : string.Empty,
                UriToOpen = operation == ShortcutOperationType.OpenUri ? edited ? "https://example.test/edited?q=1" : "https://example.test/original?q=1" : string.Empty,
                TargetApp = "example.exe",
                ExactMatch = true,
                Elevation = ShortcutKeyMapping.ElevationLevel.DifferentUser,
                IfRunningAction = ShortcutKeyMapping.ProgramAlreadyRunningAction.DoNothing,
                Visibility = ShortcutKeyMapping.StartWindowType.Minimized,
            };

        private static void AssertUnrelatedRowsAndIndexes(EditorSettings settings, ShortcutOperationType operation)
        {
            Assert.AreEqual("Primary", settings.ActiveProfile);
            Assert.AreEqual(MappingSortOrder.AlphabeticalDescending, settings.SortOrder);
            Assert.IsFalse(settings.ShortcutSettingsDictionary[InactiveId].IsActive);
            Assert.IsFalse(settings.ShortcutSettingsDictionary[SharedId].IsActive);
            Assert.IsTrue(settings.ShortcutSettingsDictionary[OtherProfileId].IsActive);
            CollectionAssert.AreEqual(SharedProfiles, settings.ShortcutSettingsDictionary[SharedId].Profiles);
            CollectionAssert.AreEqual(SecondaryProfiles, settings.ShortcutSettingsDictionary[OtherProfileId].Profiles);
            foreach (string id in new[] { InactiveId, SharedId, OtherProfileId })
            {
                Assert.AreEqual(id, settings.ShortcutSettingsDictionary[id].Id);
                Assert.AreEqual(CreateMapping(operation), settings.ShortcutSettingsDictionary[id].Shortcut);
                CollectionAssert.Contains(settings.ShortcutsByOperationType[operation], id);
            }

            CollectionAssert.Contains(settings.ProfileDictionary["Primary"], InactiveId);
            CollectionAssert.Contains(settings.ProfileDictionary["Primary"], SharedId);
            CollectionAssert.Contains(settings.ProfileDictionary["Secondary"], SharedId);
            CollectionAssert.Contains(settings.ProfileDictionary["Secondary"], OtherProfileId);
            CollectionAssert.DoesNotContain(settings.ProfileDictionary["Primary"], OtherProfileId);
        }
    }
}
