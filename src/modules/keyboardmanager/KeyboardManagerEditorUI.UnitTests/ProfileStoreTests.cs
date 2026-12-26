// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using KeyboardManagerEditorUI.Interop;
using KeyboardManagerEditorUI.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    /// <summary>
    /// Tests of the profile stores against real files. Every test runs in its own empty folder
    /// under the test root that the module initializer set up, never in the user's live
    /// Keyboard Manager folder.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class ProfileStoreTests
    {
        private static readonly string LiveSettingsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft",
            "PowerToys",
            "Keyboard Manager");

        private string _directory = string.Empty;

        private EditorSettings _originalEditorSettings = new EditorSettings();

        private string EditorSettingsPath => Path.Combine(_directory, "editorSettings.json");

        [AssemblyCleanup]
        public static void DeleteTestRoot()
        {
            try
            {
                Directory.Delete(UnitTestModuleInitializer.TestRoot, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        [TestInitialize]
        public void SetUp()
        {
            _directory = Path.Combine(UnitTestModuleInitializer.TestRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            KeyboardManagerPaths.RedirectForTests(_directory);
            _originalEditorSettings = SettingsManager.EditorSettings;
        }

        [TestCleanup]
        public void TearDown()
        {
            ProfileManager.AfterCreateExistenceCheckForTests = null;
            ProfileManager.BeforeDeleteCommitForTests = null;
            ProfileManager.AfterDeleteCommitForTests = null;
            SettingsManager.EditorSettings = _originalEditorSettings;
            KeyboardManagerPaths.RedirectForTests(UnitTestModuleInitializer.TestRoot);
            try
            {
                foreach (string file in Directory.EnumerateFiles(_directory))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        [TestMethod]
        public void Stores_UseTheRedirectedFolder()
        {
            Assert.IsTrue(KeyboardManagerPaths.IsRedirectedForTests);
            Assert.AreEqual(_directory, KeyboardManagerPaths.SettingsDirectory);
            Assert.AreEqual(_directory, ProfileManager.SettingsDirectory);
            Assert.IsFalse(
                ProfileManager.SettingsDirectory.StartsWith(LiveSettingsDirectory, StringComparison.OrdinalIgnoreCase),
                "Tests must never use the live Keyboard Manager folder.");
        }

        [TestMethod]
        public void RedirectForTests_RefusesTheLiveFolder()
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => KeyboardManagerPaths.RedirectForTests(LiveSettingsDirectory));
            Assert.ThrowsExactly<InvalidOperationException>(() => KeyboardManagerPaths.RedirectForTests(LiveSettingsDirectory + Path.DirectorySeparatorChar));
            Assert.ThrowsExactly<InvalidOperationException>(() => KeyboardManagerPaths.RedirectForTests(Path.Combine(LiveSettingsDirectory, "sub")));
            Assert.AreEqual(_directory, KeyboardManagerPaths.SettingsDirectory);
        }

        [TestMethod]
        public void ProfileFiles_AreWrittenToTheRedirectedFolder()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));

            Assert.IsTrue(File.Exists(Path.Combine(_directory, "Work.json")));
            Assert.IsTrue(File.Exists(Path.Combine(_directory, "settings.json")));
            CollectionAssert.Contains(new List<string>(ProfileManager.GetProfiles()), "Work");
        }

        // E5: a second creator must fail instead of truncating a file another editor just created.
        [TestMethod]
        public void TryCreateFileExclusive_DoesNotTouchAnExistingFile()
        {
            string path = Path.Combine(_directory, "Work.json");
            File.WriteAllText(path, "copied mappings");

            Assert.IsFalse(ProfileManager.TryCreateFileExclusive(path, "{}"));
            Assert.AreEqual("copied mappings", File.ReadAllText(path));
        }

        [TestMethod]
        public void TryCreateFileExclusive_CreatesAMissingFile()
        {
            string path = Path.Combine(_directory, "Work.json");

            Assert.IsTrue(ProfileManager.TryCreateFileExclusive(path, "{}"));
            Assert.AreEqual("{}", File.ReadAllText(path));
        }

        // E1: a fresh setup can register "default" without a default.json yet. Switching back to it
        // must work and must create it empty.
        [TestMethod]
        public void SetActiveProfile_SwitchesToDefaultWhoseFileDoesNotExistYet()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));
            string defaultPath = Path.Combine(_directory, "default.json");
            Assert.IsFalse(File.Exists(defaultPath));

            Assert.IsTrue(ProfileManager.SetActiveProfile("default"));
            Assert.AreEqual("default", ProfileManager.GetActiveProfile());
            Assert.IsTrue(File.Exists(defaultPath));
            Assert.AreEqual(File.ReadAllText(Path.Combine(_directory, "Work.json")), File.ReadAllText(defaultPath));
        }

        [TestMethod]
        public void SetActiveProfile_KeepsAnExistingDefaultFile()
        {
            string defaultPath = Path.Combine(_directory, "default.json");
            File.WriteAllText(defaultPath, "default mappings");
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));

            Assert.IsTrue(ProfileManager.SetActiveProfile("default"));
            Assert.AreEqual("default mappings", File.ReadAllText(defaultPath));
        }

        // Only "default" is created on demand; any other profile without a file is still refused and
        // the active profile is left as it was.
        [TestMethod]
        public void SetActiveProfile_RefusesAMissingNonDefaultProfile()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));

            Assert.IsFalse(ProfileManager.SetActiveProfile("Home"));
            Assert.AreEqual("Work", ProfileManager.GetActiveProfile());
            Assert.IsFalse(File.Exists(Path.Combine(_directory, "Home.json")));
        }

        // #6 follow-up: when the membership cleanup cannot run (another editor holds the transaction
        // lock), the delete must fail without having removed anything.
        [TestMethod]
        public void DeleteProfile_FailsAndKeepsEverything_WhenTheTransactionLockIsHeld()
        {
            CreateWorkWithTaggedRows();
            string editorSettingsBefore = File.ReadAllText(EditorSettingsPath);
            string settingsBefore = File.ReadAllText(Path.Combine(_directory, "settings.json"));

            using (new FileStream(Path.Combine(_directory, "editorTransaction.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.AreEqual(ProfileManager.ProfileDeleteResult.Kept, ProfileManager.DeleteProfileWithResult("Work", lockTimeoutMS: 100));
            }

            Assert.IsTrue(File.Exists(Path.Combine(_directory, "Work.json")));
            Assert.AreEqual(editorSettingsBefore, File.ReadAllText(EditorSettingsPath));
            Assert.AreEqual(settingsBefore, File.ReadAllText(Path.Combine(_directory, "settings.json")));
            AssertNoLeftoverFiles();
        }

        // The membership is cleared only after the delete committed, so a membership write that
        // fails no longer undoes the delete. The delete is reported as done, the moved-aside file
        // stays as the mark of an unfinished cleanup, and the cleanup in GetProfiles() clears the
        // membership once the editor settings can be written again.
        [TestMethod]
        public void DeleteProfile_Succeeds_AndTheCleanupFinishesLater_WhenTheMembershipWriteFails()
        {
            CreateWorkWithTaggedRows();
            string editorSettingsBefore = File.ReadAllText(EditorSettingsPath);
            File.SetAttributes(EditorSettingsPath, FileAttributes.ReadOnly);

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.Deleted, ProfileManager.DeleteProfileWithResult("Work"));

            Assert.IsFalse(File.Exists(Path.Combine(_directory, "Work.json")));
            CollectionAssert.DoesNotContain(new List<string>(ProfileManager.GetProfiles()), "Work");
            Assert.AreEqual("default", ProfileManager.GetActiveProfile());
            Assert.AreEqual(editorSettingsBefore, File.ReadAllText(EditorSettingsPath));
            Assert.AreEqual(1, Directory.GetFiles(_directory, "Work.deleting-*.json").Length, "Kept until the membership is cleared.");

            File.SetAttributes(EditorSettingsPath, FileAttributes.Normal);
            CollectionAssert.DoesNotContain(new List<string>(ProfileManager.GetProfiles()), "Work");

            AssertWorkMembershipIsCleared();
            AssertNoLeftoverFiles();
        }

        // #6 follow-up: when settings.json can't be updated, the file is put back and the membership
        // is as it was (it is not changed before the commit).
        [TestMethod]
        public void DeleteProfile_RestoresMembershipAndFile_WhenSettingsJsonCannotBeWritten()
        {
            CreateWorkWithTaggedRows();
            string workContent = File.ReadAllText(Path.Combine(_directory, "Work.json"));
            string editorSettingsBefore = File.ReadAllText(EditorSettingsPath);
            string settingsPath = Path.Combine(_directory, "settings.json");
            string settingsBefore = File.ReadAllText(settingsPath);
            File.SetAttributes(settingsPath, FileAttributes.ReadOnly);

            Assert.IsFalse(ProfileManager.DeleteProfile("Work"));

            Assert.AreEqual(workContent, File.ReadAllText(Path.Combine(_directory, "Work.json")));
            Assert.AreEqual(settingsBefore, File.ReadAllText(settingsPath));
            Assert.AreEqual(editorSettingsBefore, File.ReadAllText(EditorSettingsPath));
            AssertNoLeftoverFiles();
        }

        [TestMethod]
        public void DeleteProfile_RemovesTheFileMembershipAndRegistration()
        {
            CreateWorkWithTaggedRows();
            WriteDeviceProfiles("{ \"autoSwitchEnabled\": true, \"map\": [ { \"device\": \"keyboard-1\", \"profile\": \"Work\", \"name\": \"Keyboard\" } ] }");
            ProfileManager.RenameProfile("Work", "Office");

            Assert.IsTrue(ProfileManager.DeleteProfile("Work"));

            Assert.IsFalse(File.Exists(Path.Combine(_directory, "Work.json")));
            CollectionAssert.DoesNotContain(new List<string>(ProfileManager.GetProfiles()), "Work");
            Assert.AreEqual("default", ProfileManager.GetActiveProfile());
            Assert.IsTrue(File.Exists(Path.Combine(_directory, "default.json")));
            Assert.IsTrue(SettingsManager.TryReloadSettings());
            Assert.IsFalse(SettingsManager.EditorSettings.ShortcutSettingsDictionary.ContainsKey("work-only"));
            CollectionAssert.AreEqual(new List<string> { "default" }, SettingsManager.EditorSettings.ShortcutSettingsDictionary["shared"].Profiles);
            Assert.AreEqual(0, DeviceProfileManager.GetSavedAssignments().Count);
            Assert.AreEqual("Work", ProfileManager.GetDisplayName("Work"));
            AssertNoLeftoverFiles();
        }

        // No editorSettings.json yet (nothing was ever saved in the editor): nothing to clean up, so
        // the delete still succeeds.
        [TestMethod]
        public void DeleteProfile_Succeeds_WhenThereIsNoEditorSettingsFile()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));

            Assert.IsTrue(ProfileManager.DeleteProfile("Work"));
            Assert.IsFalse(File.Exists(Path.Combine(_directory, "Work.json")));
            Assert.IsFalse(File.Exists(EditorSettingsPath));
            AssertNoLeftoverFiles();
        }

        // Leftovers of an earlier, partly failed delete (or an older build) must not reappear in a
        // new profile that reuses the id: no turned-off rows, keyboard assignments or display name.
        [TestMethod]
        public void CreateProfile_PurgesLeftoversOfAReusedProfileId()
        {
            WriteEditorSettings();
            WriteDeviceProfiles("{ \"autoSwitchEnabled\": true, \"map\": [ { \"device\": \"keyboard-1\", \"profile\": \"Work\", \"name\": \"Keyboard\" } ] }");
            ProfileMetadataManager.SetDisplayName("Work", "Office");

            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));

            Assert.IsTrue(SettingsManager.TryReloadSettings());
            Assert.IsFalse(SettingsManager.EditorSettings.ShortcutSettingsDictionary.ContainsKey("work-only"));
            CollectionAssert.AreEqual(new List<string> { "default" }, SettingsManager.EditorSettings.ShortcutSettingsDictionary["shared"].Profiles);
            Assert.AreEqual(0, DeviceProfileManager.GetSavedAssignments().Count);
            Assert.AreEqual("Work", ProfileManager.GetDisplayName("Work"));
        }

        // profileMetadata.json is held by another process at the moment of a rename: the rename
        // fails, and the names already stored are still there afterwards (a read that failed must
        // not be saved back as an empty file with one entry).
        [TestMethod]
        public void SetDisplayName_WhileTheFileIsHeldByAnotherProcess_FailsAndKeepsTheOtherNames()
        {
            Assert.IsTrue(ProfileMetadataManager.SetDisplayName("Work", "Office"));
            string path = Path.Combine(_directory, "profileMetadata.json");

            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.IsFalse(ProfileMetadataManager.SetDisplayName("Home", "House"));
            }

            Assert.AreEqual("Office", ProfileMetadataManager.GetDisplayName("Work"));
            Assert.AreEqual("Home", ProfileMetadataManager.GetDisplayName("Home"));
            AssertNoLeftoverFiles();
        }

        // Profile ids are compared without letter case, also after the file was read back.
        [TestMethod]
        public void DisplayName_IsFoundWithoutLetterCase_AfterTheFileIsReadBack()
        {
            Assert.IsTrue(ProfileMetadataManager.SetDisplayName("Work", "Office"));

            Assert.AreEqual("Office", ProfileMetadataManager.GetDisplayName("work"));
            Assert.IsTrue(ProfileMetadataManager.Remove("WORK"));
            Assert.AreEqual("Work", ProfileMetadataManager.GetDisplayName("Work"));
        }

        // "NUL.json" and the like are not files on every Windows version, so such a profile could
        // be registered without a file.
        [TestMethod]
        public void CreateProfile_RejectsReservedDeviceNames()
        {
            foreach (string name in new[] { "NUL", "Con", "AUX", "PRN", "COM1", "LPT9", "NUL.backup" })
            {
                Assert.IsTrue(ProfileManager.IsReservedDeviceName(name), name);
                Assert.IsFalse(ProfileManager.CreateProfile(name, copyFromActive: false), name);
            }

            foreach (string name in new[] { "null", "console", "COM", "COM10", "Work" })
            {
                Assert.IsFalse(ProfileManager.IsReservedDeviceName(name), name);
            }

            CollectionAssert.DoesNotContain(new List<string>(ProfileManager.GetProfiles()), "NUL");
        }

        // New profile: "copy the current profile" copies the profile shown when the dialog
        // opened, even if an auto-switch made another profile active before the user confirmed.
        [TestMethod]
        public void CreateProfile_CopiesTheProfileCapturedWhenTheDialogOpened()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.IsTrue(ProfileManager.CreateProfile("Home", copyFromActive: false));
            File.WriteAllText(Path.Combine(_directory, "Work.json"), "work mappings");
            File.WriteAllText(Path.Combine(_directory, "Home.json"), "home mappings");
            Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));
            string copySource = ProfileManager.GetActiveProfile(); // captured when the dialog opens

            Assert.IsTrue(ProfileManager.SetActiveProfile("Home")); // auto-switch while it is open

            Assert.IsTrue(ProfileManager.CreateProfile("Travel", copySource));
            Assert.AreEqual("work mappings", File.ReadAllText(Path.Combine(_directory, "Travel.json")));
            Assert.AreEqual("Home", ProfileManager.GetActiveProfile());
        }

        // The captured source was deleted before the user confirmed: creating an empty profile
        // instead would silently drop the copy the user asked for.
        [TestMethod]
        public void CreateProfile_Fails_WhenTheCapturedCopySourceNoLongerExists()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));
            Assert.IsTrue(ProfileManager.DeleteProfile("Work"));

            Assert.IsFalse(ProfileManager.CreateProfile("Travel", "Work"));
            Assert.IsFalse(File.Exists(Path.Combine(_directory, "Travel.json")));
            CollectionAssert.DoesNotContain(new List<string>(ProfileManager.GetProfiles()), "Travel");
        }

        // default may legitimately have no file yet (fresh setup); a copy of it is an empty profile.
        [TestMethod]
        public void CreateProfile_CopyOfADefaultWithoutAFile_IsEmpty()
        {
            Assert.IsFalse(File.Exists(Path.Combine(_directory, "default.json")));

            Assert.IsTrue(ProfileManager.CreateProfile("Travel", "default"));
            Assert.IsTrue(File.Exists(Path.Combine(_directory, "Travel.json")));
        }

        [TestMethod]
        public void CreateProfile_DoesNotOverwriteAnExistingProfileFile()
        {
            string path = Path.Combine(_directory, "Work.json");
            File.WriteAllText(path, "copied mappings");

            Assert.IsFalse(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.AreEqual("copied mappings", File.ReadAllText(path));
        }

        // Another editor creates the same profile between this call's existence check and its create.
        // This call must fail without overwriting that file (an exclusive create, not a plain write)
        // and without purging the membership the other editor's profile already has (the id is
        // reserved by the create before anything is purged).
        [TestMethod]
        public void CreateProfile_LeavesAnEmptyProfileCreatedMeanwhileByAnotherEditorUntouched()
        {
            string path = Path.Combine(_directory, "Work.json");
            ProfileManager.AfterCreateExistenceCheckForTests = () =>
            {
                File.WriteAllText(path, "other editor's mappings");
                WriteEditorSettings();
            };

            Assert.IsFalse(ProfileManager.CreateProfile("Work", copyFromActive: false));

            Assert.AreEqual("other editor's mappings", File.ReadAllText(path));
            Assert.IsTrue(SettingsManager.TryReloadSettings());
            Assert.IsTrue(
                SettingsManager.EditorSettings.ShortcutSettingsDictionary.ContainsKey("work-only"),
                "The other editor's Work row must not be purged.");
        }

        // Same race for the copy branch (File.Copy without overwrite).
        [TestMethod]
        public void CreateProfile_LeavesACopiedProfileCreatedMeanwhileByAnotherEditorUntouched()
        {
            File.WriteAllText(Path.Combine(_directory, "default.json"), "default mappings");
            string path = Path.Combine(_directory, "Work.json");
            ProfileManager.AfterCreateExistenceCheckForTests = () =>
            {
                File.WriteAllText(path, "other editor's mappings");
                WriteEditorSettings();
            };

            Assert.IsFalse(ProfileManager.CreateProfile("Work", "default"));

            Assert.AreEqual("other editor's mappings", File.ReadAllText(path));
            Assert.IsTrue(SettingsManager.TryReloadSettings());
            Assert.IsTrue(SettingsManager.EditorSettings.ShortcutSettingsDictionary.ContainsKey("work-only"));
        }

        // "default" is the built-in profile; creating it (in any case) must not purge its rows or
        // register a second, differently cased default.
        [TestMethod]
        public void CreateProfile_RejectsDefaultInAnyCase()
        {
            var settings = new EditorSettings();
            AddRow(settings, "default-off", "65", isActive: false, "default");
            Assert.IsTrue(SettingsManager.WriteSettings(settings));

            foreach (string name in new[] { "default", "Default", "DEFAULT" })
            {
                Assert.IsFalse(ProfileManager.CreateProfile(name, copyFromActive: false), name);
            }

            Assert.AreEqual(0, Directory.GetFiles(_directory, "default.json").Length);
            Assert.IsTrue(SettingsManager.TryReloadSettings());
            Assert.IsTrue(SettingsManager.EditorSettings.ShortcutSettingsDictionary.ContainsKey("default-off"));
            Assert.AreEqual(1, ProfileManager.GetProfiles().Count(p => p.Equals("default", StringComparison.OrdinalIgnoreCase)));
        }

        // A profile that is registered but whose file is gone must not get a second registration that
        // differs only in case.
        [TestMethod]
        public void CreateProfile_RejectsACaseVariantOfARegisteredProfile()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Home", copyFromActive: false));
            File.Delete(Path.Combine(_directory, "Home.json"));

            Assert.IsFalse(ProfileManager.CreateProfile("home", copyFromActive: false));

            Assert.AreEqual(1, ProfileManager.GetProfiles().Count(p => p.Equals("home", StringComparison.OrdinalIgnoreCase)));
        }

        // The engine may have reloaded while the active profile's file was moved aside, and then runs
        // with an empty remap table. After putting the file back, the delete must ask for a reload.
        [TestMethod]
        public void DeleteProfile_AsksTheEngineToReload_WhenItRollsBackTheActiveProfile()
        {
            CreateWorkWithTaggedRows();
            File.SetAttributes(Path.Combine(_directory, "settings.json"), FileAttributes.ReadOnly);
            int before = ProfileManager.SuppressedEngineReloadsForTests;

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.Kept, ProfileManager.DeleteProfileWithResult("Work"));

            Assert.AreEqual(before + 1, ProfileManager.SuppressedEngineReloadsForTests);
        }

        [TestMethod]
        public void DeleteProfile_DoesNotAskForAReload_WhenTheRolledBackProfileWasNotActive()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            WriteEditorSettings();
            File.SetAttributes(Path.Combine(_directory, "settings.json"), FileAttributes.ReadOnly);
            int before = ProfileManager.SuppressedEngineReloadsForTests;

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.Kept, ProfileManager.DeleteProfileWithResult("Work"));

            Assert.AreEqual(before, ProfileManager.SuppressedEngineReloadsForTests);
        }

        // The commit fails while the editor settings cannot be written either. The membership has
        // not been changed at that point, so there is nothing to write back: the profile is kept
        // exactly as it was.
        [TestMethod]
        public void DeleteProfile_KeepsTheProfileAsItWas_WhenTheCommitFailsAndTheEditorSettingsCannotBeWritten()
        {
            CreateWorkWithTaggedRows();
            string editorSettingsBefore = File.ReadAllText(EditorSettingsPath);
            string settingsPath = Path.Combine(_directory, "settings.json");
            ProfileManager.BeforeDeleteCommitForTests = () =>
            {
                File.SetAttributes(settingsPath, FileAttributes.ReadOnly);
                File.SetAttributes(EditorSettingsPath, FileAttributes.ReadOnly);
            };

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.Kept, ProfileManager.DeleteProfileWithResult("Work"));

            Assert.IsTrue(File.Exists(Path.Combine(_directory, "Work.json")));
            Assert.AreEqual(editorSettingsBefore, File.ReadAllText(EditorSettingsPath));
            CollectionAssert.Contains(new List<string>(ProfileManager.GetProfiles()), "Work");
            AssertNoLeftoverFiles();
        }

        // The editor ends after the profile file was moved aside and just before settings.json is
        // written. The next editor finds the profile still registered and moves its file back; the
        // profile's membership, and with it its turned-off mappings (which exist only in the editor
        // settings), must be exactly as before the delete.
        [TestMethod]
        public void DeleteInterruptedBeforeTheCommit_IsUndoneWithItsTurnedOffMappings()
        {
            CreateWorkWithTaggedRows();
            string workContent = File.ReadAllText(Path.Combine(_directory, "Work.json"));
            string editorSettingsBefore = File.ReadAllText(EditorSettingsPath);
            Dictionary<string, byte[]> folderAtExit = null;
            ProfileManager.BeforeDeleteCommitForTests = () => folderAtExit = CaptureFolder();

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.Deleted, ProfileManager.DeleteProfileWithResult("Work"));
            RestartEditorOn(folderAtExit);
            Assert.AreEqual(1, Directory.GetFiles(_directory, "Work.deleting-*.json").Length, "The editor ended with the file moved aside.");

            CollectionAssert.Contains(new List<string>(ProfileManager.GetProfiles()), "Work");

            Assert.AreEqual(workContent, File.ReadAllText(Path.Combine(_directory, "Work.json")));
            Assert.AreEqual("Work", ProfileManager.GetActiveProfile());
            Assert.AreEqual(editorSettingsBefore, File.ReadAllText(EditorSettingsPath));
            Assert.IsTrue(SettingsManager.TryReloadSettings());
            ShortcutSettings turnedOff = SettingsManager.EditorSettings.ShortcutSettingsDictionary["work-only"];
            Assert.IsFalse(turnedOff.IsActive);
            CollectionAssert.AreEqual(new List<string> { "Work" }, turnedOff.Profiles);
            CollectionAssert.AreEqual(new List<string> { "default", "Work" }, SettingsManager.EditorSettings.ShortcutSettingsDictionary["shared"].Profiles);
            AssertNoLeftoverFiles();
        }

        // The editor ends right after settings.json was written without the profile. At that point
        // the membership is still untouched; the next editor finds the moved-aside file of a
        // profile that is no longer registered and finishes the delete: membership, keyboard
        // assignments and display name are cleared and the file is removed.
        [TestMethod]
        public void DeleteInterruptedAfterTheCommit_IsFinishedByTheCleanup()
        {
            CreateWorkWithTaggedRows();
            WriteDeviceProfiles("{ \"autoSwitchEnabled\": true, \"map\": [ { \"device\": \"keyboard-1\", \"profile\": \"Work\", \"name\": \"Keyboard\" } ] }");
            ProfileManager.RenameProfile("Work", "Office");
            string editorSettingsBefore = File.ReadAllText(EditorSettingsPath);
            Dictionary<string, byte[]> folderAtExit = null;
            ProfileManager.AfterDeleteCommitForTests = () => folderAtExit = CaptureFolder();

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.Deleted, ProfileManager.DeleteProfileWithResult("Work"));
            RestartEditorOn(folderAtExit);
            Assert.AreEqual(1, Directory.GetFiles(_directory, "Work.deleting-*.json").Length, "The editor ended with the file moved aside.");
            Assert.AreEqual(editorSettingsBefore, File.ReadAllText(EditorSettingsPath), "The membership must not change before the cleanup that follows the commit.");

            CollectionAssert.DoesNotContain(new List<string>(ProfileManager.GetProfiles()), "Work");

            Assert.IsFalse(File.Exists(Path.Combine(_directory, "Work.json")));
            Assert.AreEqual("default", ProfileManager.GetActiveProfile());
            AssertWorkMembershipIsCleared();
            Assert.AreEqual(0, DeviceProfileManager.GetSavedAssignments().Count);
            Assert.AreEqual("Work", ProfileManager.GetDisplayName("Work"));
            AssertNoLeftoverFiles();
        }

        // Nothing in settings.json records the delete of a profile that was never registered, so the
        // cleanup moves its moved-aside file back whenever it finds one. The membership must then
        // still be there: it is cleared only after that file is gone.
        [TestMethod]
        public void DeleteOfAnUnregisteredProfile_InterruptedBeforeItsFileIsRemoved_IsUndoneWithItsTurnedOffMappings()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            string path = Path.Combine(_directory, "Travel.json");
            File.WriteAllText(path, "travel mappings");
            var settings = new EditorSettings();
            AddRow(settings, "travel-only", "65", isActive: false, "Travel");
            AddRow(settings, "shared", "66", isActive: true, "default", "Travel");
            Assert.IsTrue(SettingsManager.WriteSettings(settings));
            string editorSettingsBefore = File.ReadAllText(EditorSettingsPath);
            Dictionary<string, byte[]> folderAtExit = null;
            ProfileManager.AfterDeleteCommitForTests = () => folderAtExit = CaptureFolder();

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.Deleted, ProfileManager.DeleteProfileWithResult("Travel"));
            Assert.IsTrue(SettingsManager.TryReloadSettings());
            Assert.IsFalse(SettingsManager.EditorSettings.ShortcutSettingsDictionary.ContainsKey("travel-only"), "A delete that ran to its end clears the membership.");
            RestartEditorOn(folderAtExit);
            Assert.AreEqual(1, Directory.GetFiles(_directory, "Travel.deleting-unregistered-*.json").Length, "The editor ended with the file moved aside.");

            CollectionAssert.Contains(new List<string>(ProfileManager.GetProfiles()), "Travel");

            Assert.AreEqual("travel mappings", File.ReadAllText(path));
            Assert.AreEqual(editorSettingsBefore, File.ReadAllText(EditorSettingsPath));
            Assert.IsTrue(SettingsManager.TryReloadSettings());
            ShortcutSettings turnedOff = SettingsManager.EditorSettings.ShortcutSettingsDictionary["travel-only"];
            Assert.IsFalse(turnedOff.IsActive);
            CollectionAssert.AreEqual(new List<string> { "Travel" }, turnedOff.Profiles);
            AssertNoLeftoverFiles();
        }

        // A step after the commit throws: the profile is deleted all the same, so the delete must
        // not be reported as failed, and the cleanup finishes what was left.
        [TestMethod]
        public void DeleteProfile_ReportsDeleted_WhenAStepAfterTheCommitFails()
        {
            CreateWorkWithTaggedRows();
            ProfileManager.AfterDeleteCommitForTests = () => throw new IOException("simulated failure after the commit");

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.Deleted, ProfileManager.DeleteProfileWithResult("Work"));
            ProfileManager.AfterDeleteCommitForTests = null;

            CollectionAssert.DoesNotContain(new List<string>(ProfileManager.GetProfiles()), "Work");
            Assert.IsFalse(File.Exists(Path.Combine(_directory, "Work.json")));
            Assert.AreEqual("default", ProfileManager.GetActiveProfile());
            AssertWorkMembershipIsCleared();
            AssertNoLeftoverFiles();
        }

        // A settings.json restored from a backup, or edited by hand, can list one of Keyboard
        // Manager's own files as a profile. Such an entry is not a profile, in any letter case.
        [TestMethod]
        public void GetProfiles_SkipsReservedNamesInTheSavedList()
        {
            WriteSettingsJson("[\"default\",\"deviceProfiles\",\"DEVICEPROFILES\",\"settings\",\"editorSettings\",\"editorSettings_v2\",\"profileMetadata\",\"Work.backup-1\",\"Work\"]", "\"default\"");
            WriteDeviceProfiles("{ \"autoSwitchEnabled\": false, \"map\": [] }");

            CollectionAssert.AreEqual(new List<string> { "default", "Work" }, new List<string>(ProfileManager.GetProfiles()));
            CollectionAssert.AreEqual(
                new List<string> { "default", "Work" },
                ProfileManager.GetProfilesWithDisplayNames().Select(p => p.Id).ToList());
        }

        // Neither is an entry that is not a file name: with a path separator it would reach a
        // reserved file all the same.
        [TestMethod]
        public void GetProfiles_SkipsSavedNamesThatAreNotFileNames()
        {
            WriteSettingsJson("[\"default\",\"\\\\deviceProfiles\",\"/deviceProfiles\",\"sub\\\\Work\",\"Work?\",\"Work\"]", "\"default\"");
            WriteDeviceProfiles("{ \"autoSwitchEnabled\": false, \"map\": [] }");

            CollectionAssert.AreEqual(new List<string> { "default", "Work" }, new List<string>(ProfileManager.GetProfiles()));
        }

        // A settings.json that already names a reserved file as the active profile (restored, or
        // edited by hand): the editor shows and loads the built-in profile, as the engine does.
        [TestMethod]
        [DataRow("deviceProfiles")]
        [DataRow("DEVICEPROFILES")]
        [DataRow("settings")]
        [DataRow("editorSettings")]
        [DataRow("Work.backup-1")]
        public void GetActiveProfile_IsTheBuiltInProfile_WhenAReservedNameIsStoredAsActive(string name)
        {
            WriteSettingsJson("[\"default\",\"Work\"]", "\"" + name + "\"");
            WriteDeviceProfiles("{ \"autoSwitchEnabled\": false, \"map\": [] }");

            Assert.AreEqual("default", ProfileManager.GetActiveProfile());
            Assert.IsTrue(ProfileManager.TryGetActiveProfile(out string active));
            Assert.AreEqual("default", active);
        }

        // Activation refuses a reserved name also when the file exists (it always does for
        // "settings" and normally for "deviceProfiles"), so nothing can make the engine and the
        // editor read an internal store as mappings.
        [TestMethod]
        [DataRow("deviceProfiles")]
        [DataRow("DeviceProfiles")]
        [DataRow("settings")]
        [DataRow("editorSettings")]
        [DataRow("editorSettings_v2")]
        [DataRow("profileMetadata")]
        [DataRow("Work.backup-1")]
        public void SetActiveProfile_RefusesReservedNames(string name)
        {
            WriteSettingsJson("[\"default\",\"" + name + "\"]", "\"default\"");
            string settingsPath = Path.Combine(_directory, "settings.json");
            string file = Path.Combine(_directory, name + ".json");
            if (!File.Exists(file))
            {
                File.WriteAllText(file, "{}");
            }

            string settingsBefore = File.ReadAllText(settingsPath);
            int reloadsBefore = ProfileManager.SuppressedEngineReloadsForTests;

            Assert.IsFalse(ProfileManager.SetActiveProfile(name));

            Assert.AreEqual("default", ProfileManager.GetActiveProfile());
            Assert.AreEqual(settingsBefore, File.ReadAllText(settingsPath));
            Assert.AreEqual(reloadsBefore, ProfileManager.SuppressedEngineReloadsForTests);
        }

        // A delete of a reserved name must not move the store aside.
        [TestMethod]
        public void DeleteProfile_RefusesReservedNames()
        {
            WriteSettingsJson("[\"default\",\"deviceProfiles\"]", "\"default\"");
            WriteDeviceProfiles("{ \"autoSwitchEnabled\": false, \"map\": [] }");
            string settingsBefore = File.ReadAllText(Path.Combine(_directory, "settings.json"));

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.Kept, ProfileManager.DeleteProfileWithResult("deviceProfiles"));

            Assert.IsTrue(File.Exists(Path.Combine(_directory, "deviceProfiles.json")));
            Assert.AreEqual(settingsBefore, File.ReadAllText(Path.Combine(_directory, "settings.json")));
            AssertNoLeftoverFiles();
        }

        // The rollback itself fails (the file can't be moved back because a Work.json appeared): the
        // delete reports it and the original file is kept aside, not lost.
        [TestMethod]
        public void DeleteProfile_ReportsAnIncompleteUndo_WhenTheProfileFileCannotBeMovedBack()
        {
            CreateWorkWithTaggedRows();
            string settingsPath = Path.Combine(_directory, "settings.json");
            ProfileManager.BeforeDeleteCommitForTests = () =>
            {
                File.SetAttributes(settingsPath, FileAttributes.ReadOnly);
                File.WriteAllText(Path.Combine(_directory, "Work.json"), "created meanwhile");
            };

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.NotFullyRestored, ProfileManager.DeleteProfileWithResult("Work"));

            Assert.AreEqual(1, Directory.GetFiles(_directory, "Work.deleting-*.json").Length);
        }

        // A delete that died between moving the file aside and committing leaves the profile registered
        // with only its moved-aside file: put it back.
        [TestMethod]
        public void GetProfiles_MovesBackTheSetAsideFileOfAStillRegisteredProfile()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            string path = Path.Combine(_directory, "Work.json");
            File.WriteAllText(path, "work mappings");
            File.Move(path, Path.Combine(_directory, $"Work.deleting-{Guid.NewGuid():N}.json"));

            CollectionAssert.Contains(new List<string>(ProfileManager.GetProfiles()), "Work");

            Assert.AreEqual("work mappings", File.ReadAllText(path));
            AssertNoLeftoverFiles();
        }

        // A committed delete whose moved-aside file could not be removed: delete it.
        [TestMethod]
        public void GetProfiles_DeletesTheSetAsideFileOfAnUnregisteredProfile()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            File.WriteAllText(Path.Combine(_directory, $"Old.deleting-{Guid.NewGuid():N}.json"), "old mappings");

            CollectionAssert.DoesNotContain(new List<string>(ProfileManager.GetProfiles()), "Old");

            Assert.IsFalse(File.Exists(Path.Combine(_directory, "Old.json")));
            AssertNoLeftoverFiles();
        }

        // A profile that was never registered (a "{name}.json" found by scanning the folder) leaves no
        // trace of a committed delete in settings.json. Its moved-aside file is put back rather than
        // removed: deleting it again is possible, getting it back would not be.
        [TestMethod]
        public void GetProfiles_MovesBackTheSetAsideFileOfAProfileThatWasUnregisteredWhenDeleted()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            File.WriteAllText(Path.Combine(_directory, $"Travel.deleting-unregistered-{Guid.NewGuid():N}.json"), "travel mappings");

            CollectionAssert.Contains(new List<string>(ProfileManager.GetProfiles()), "Travel");

            Assert.AreEqual("travel mappings", File.ReadAllText(Path.Combine(_directory, "Travel.json")));
            AssertNoLeftoverFiles();
        }

        // The rollback of an unregistered profile's delete cannot move its file back (another editor
        // created the same id meanwhile). Once that file is gone, the cleanup restores the original
        // instead of removing it.
        [TestMethod]
        public void UnregisteredProfile_WhoseDeleteCouldNotBeUndone_IsRestoredByTheCleanup()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            string path = Path.Combine(_directory, "Travel.json");
            File.WriteAllText(path, "travel mappings");
            CollectionAssert.Contains(new List<string>(ProfileManager.GetProfiles()), "Travel");
            string settingsPath = Path.Combine(_directory, "settings.json");
            ProfileManager.BeforeDeleteCommitForTests = () =>
            {
                File.SetAttributes(settingsPath, FileAttributes.ReadOnly);
                File.WriteAllText(path, "created meanwhile");
            };

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.NotFullyRestored, ProfileManager.DeleteProfileWithResult("Travel"));
            Assert.AreEqual(1, Directory.GetFiles(_directory, "Travel.deleting-*.json").Length);

            ProfileManager.BeforeDeleteCommitForTests = null;
            File.SetAttributes(settingsPath, FileAttributes.Normal);
            File.Delete(path);
            CollectionAssert.Contains(new List<string>(ProfileManager.GetProfiles()), "Travel");

            Assert.AreEqual("travel mappings", File.ReadAllText(path));
            AssertNoLeftoverFiles();
        }

        // Only "{id}.deleting-<32 hex>.json" without an "{id}.json" is cleaned up, and only while no
        // other editor holds the transaction lock (a delete may be in progress).
        [TestMethod]
        public void GetProfiles_LeavesOtherFilesAndInProgressDeletesAlone()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.IsTrue(ProfileManager.CreateProfile("Home", copyFromActive: false));
            File.Delete(Path.Combine(_directory, "Home.json"));
            string[] untouched =
            {
                Path.Combine(_directory, "default.backup-1.json"),
                Path.Combine(_directory, "Old.deleting-not-a-guid.json"),
                Path.Combine(_directory, $"Work.deleting-{Guid.NewGuid():N}.json"), // Work.json exists
            };
            foreach (string file in untouched)
            {
                File.WriteAllText(file, "x");
            }

            string homeAside = Path.Combine(_directory, $"Home.deleting-{Guid.NewGuid():N}.json");
            File.WriteAllText(homeAside, "home mappings");
            using (new FileStream(Path.Combine(_directory, "editorTransaction.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                ProfileManager.GetProfiles();
            }

            foreach (string file in untouched)
            {
                Assert.IsTrue(File.Exists(file), file);
            }

            Assert.IsTrue(File.Exists(homeAside), "Must not be moved back while another editor may be deleting Home.");
            Assert.IsFalse(File.Exists(Path.Combine(_directory, "Home.json")));
        }

        // The live folder must also be refused when given in its 8.3 short form.
        [TestMethod]
        public void RedirectForTests_RefusesTheLiveFolderInShortForm()
        {
            string shortForm = ToShortPath(LiveSettingsDirectory);

            Assert.ThrowsExactly<InvalidOperationException>(() => KeyboardManagerPaths.RedirectForTests(shortForm));
            Assert.ThrowsExactly<InvalidOperationException>(() => KeyboardManagerPaths.RedirectForTests(Path.Combine(shortForm, "sub")));
            Assert.AreEqual(_directory, KeyboardManagerPaths.SettingsDirectory);
        }

        // Settings restores an old backup (a version-0 editorSettings.json) while
        // Work is active, and the editor reconciles it on reload (ReloadIfChangedOnDisk). The legacy
        // rows go to default, not to Work, and the file is marked as migrated.
        [TestMethod]
        public void RestoredVersion0EditorSettings_ReconciledWhileWorkIsActive_GoesToDefault()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));
            Assert.IsTrue(SettingsManager.WriteSettings(new EditorSettings { ActiveProfile = "Work", SchemaVersion = EditorSettings.CurrentSchemaVersion }));
            Assert.IsTrue(SettingsManager.TryReloadSettings());

            File.WriteAllText(EditorSettingsPath, LegacyMembershipMigrationTests.V0100DisabledRowJson); // the restore
            Assert.IsTrue(SettingsManager.HasSettingsChangedOnDisk());
            Assert.IsTrue(SettingsManager.TryReloadSettings());

            Assert.IsTrue(SettingsManager.ReconcileLoadedSettings(new List<ShortcutKeyMapping>(), ProfileManager.GetActiveProfile()));

            EditorSettings onDisk = ReadEditorSettings();
            CollectionAssert.AreEqual(new List<string> { "default" }, onDisk.ShortcutSettingsDictionary[LegacyMembershipMigrationTests.RowId].Profiles);
            Assert.AreEqual(EditorSettings.CurrentSchemaVersion, onDisk.SchemaVersion);
            Assert.AreEqual("Work", onDisk.ActiveProfile);
            Assert.IsFalse(SettingsManager.IsMappingInActiveProfile(onDisk.ShortcutSettingsDictionary[LegacyMembershipMigrationTests.RowId], "Work"));
        }

        // A version-0 file without tagged rows goes to default even when it records another profile
        // that exists in the real profile store.
        [TestMethod]
        public void RestoredVersion0EditorSettings_GoesToDefault_EvenWhenItRecordsAnExistingProfile()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Home", copyFromActive: false));
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));
            File.WriteAllText(
                EditorSettingsPath,
                LegacyMembershipMigrationTests.V0100DisabledRowJson.Replace("\"ActiveProfile\": \"\"", "\"ActiveProfile\": \"Home\"", StringComparison.Ordinal));
            Assert.IsTrue(SettingsManager.TryReloadSettings());

            Assert.IsTrue(SettingsManager.ReconcileLoadedSettings(new List<ShortcutKeyMapping>(), "Work"));

            CollectionAssert.AreEqual(new List<string> { "default" }, ReadEditorSettings().ShortcutSettingsDictionary[LegacyMembershipMigrationTests.RowId].Profiles);
        }

        // A version-0 file from a pre-release profile-aware build (rows tagged with other profiles, a recorded profile
        // other than default): its untagged row goes to every profile of the real store.
        [TestMethod]
        public void Version0DevBuildEditorSettings_TagsUntaggedRowsWithEveryExistingProfile()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Apple Magic Keyboard", copyFromActive: false));
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));
            File.WriteAllText(EditorSettingsPath, LegacyMembershipMigrationTests.DevBuildJson);
            Assert.IsTrue(SettingsManager.TryReloadSettings());

            Assert.IsTrue(SettingsManager.ReconcileLoadedSettings(new List<ShortcutKeyMapping>(), "Work"));

            EditorSettings onDisk = ReadEditorSettings();
            CollectionAssert.AreEquivalent(
                new List<string> { "default", "Apple Magic Keyboard", "Work" },
                onDisk.ShortcutSettingsDictionary[LegacyMembershipMigrationTests.RowId].Profiles);
            Assert.AreEqual(EditorSettings.CurrentSchemaVersion, onDisk.SchemaVersion);
        }

        // An edit saved before any reconcile has migrated a released version-0 file must not tag
        // a row first: that would make the file look like one from a profile-aware build. The
        // write migrates the file, so the untagged rows go to default and Work cannot claim them.
        [TestMethod]
        public void WriteToAVersion0File_MigratesFirst_SoWorkCannotClaimDefaultsRows()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));
            File.WriteAllText(EditorSettingsPath, LegacyMembershipMigrationTests.V0100DisabledRowJson);
            Assert.IsTrue(SettingsManager.TryReloadSettings());

            Assert.IsFalse(SettingsManager.TrySetShortcutKeyMappingActiveState(LegacyMembershipMigrationTests.RowId, true, "Work"));
            var mapping = new ShortcutKeyMapping { OperationType = ShortcutOperationType.RemapShortcut, OriginalKeys = "80", TargetKeys = "81", TargetText = string.Empty };
            Assert.IsTrue(SettingsManager.TryCommitShortcutKeyMapping(mapping, null, "Work"));

            EditorSettings onDisk = ReadEditorSettings();
            Assert.AreEqual(EditorSettings.CurrentSchemaVersion, onDisk.SchemaVersion);
            CollectionAssert.AreEqual(new List<string> { "default" }, onDisk.ShortcutSettingsDictionary[LegacyMembershipMigrationTests.RowId].Profiles);
            Assert.IsFalse(onDisk.ShortcutSettingsDictionary[LegacyMembershipMigrationTests.RowId].IsActive);

            // A later reconcile does not move it either.
            Assert.IsTrue(SettingsManager.TryReloadSettings());
            SettingsManager.ReconcileLoadedSettings(new List<ShortcutKeyMapping> { mapping }, "Work");
            CollectionAssert.AreEqual(new List<string> { "default" }, ReadEditorSettings().ShortcutSettingsDictionary[LegacyMembershipMigrationTests.RowId].Profiles);
        }

        // settings.json is replaced while a reader (the engine's ifstream shares read and write, not
        // delete) has it open for a moment. Windows reports access denied for that; the switch waits
        // for the reader instead of failing.
        [TestMethod]
        public void SetActiveProfile_WaitsForAReaderThatHasSettingsJsonOpenForAMoment()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));

            using (HoldOpenBriefly(Path.Combine(_directory, "settings.json"), millisecondsHeld: 150))
            {
                Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));
            }

            Assert.AreEqual("Work", ProfileManager.GetActiveProfile());
            AssertNoLeftoverFiles();
        }

        [TestMethod]
        public void ReplaceFile_GivesUp_WhenTheTargetStaysOpen()
        {
            string target = Path.Combine(_directory, "target.json");
            string temporary = Path.Combine(_directory, "target.tmp");
            File.WriteAllText(target, "old");
            File.WriteAllText(temporary, "new");

            using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                Assert.ThrowsExactly<UnauthorizedAccessException>(() => SettingsFileReplacer.Replace(temporary, target));
            }

            Assert.AreEqual("old", File.ReadAllText(target));
        }

        // A read-only target will not change by waiting, so it fails at once (ten attempts would take
        // about half a second).
        [TestMethod]
        public void ReplaceFile_FailsAtOnce_WhenTheTargetIsReadOnly()
        {
            string target = Path.Combine(_directory, "target.json");
            string temporary = Path.Combine(_directory, "target.tmp");
            File.WriteAllText(target, "old");
            File.WriteAllText(temporary, "new");
            File.SetAttributes(target, FileAttributes.ReadOnly);

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            Assert.ThrowsExactly<UnauthorizedAccessException>(() => SettingsFileReplacer.Replace(temporary, target));
            stopwatch.Stop();

            Assert.IsTrue(stopwatch.ElapsedMilliseconds < 250, $"Took {stopwatch.ElapsedMilliseconds} ms.");
            Assert.AreEqual("old", File.ReadAllText(target));
        }

        // A hand-edited or damaged settings.json can list entries that are not strings. The engine
        // skips them; the editor must too, instead of failing every action that reads the list.
        [TestMethod]
        public void GetProfiles_SkipsListEntriesThatAreNotStrings()
        {
            WriteSettingsJson(ListWithEntriesThatAreNotStrings, "\"default\"");

            // "Work" has no file here, so it can only come from the list, after the bad entries.
            CollectionAssert.AreEqual(new List<string> { "default", "Work" }, new List<string>(ProfileManager.GetProfiles()));
        }

        [TestMethod]
        public void SetActiveProfile_Works_WhenTheListHasEntriesThatAreNotStrings()
        {
            WriteSettingsJson(ListWithEntriesThatAreNotStrings, "\"default\"");
            File.WriteAllText(Path.Combine(_directory, "Work.json"), "{}");

            Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));

            Assert.AreEqual("Work", ProfileManager.GetActiveProfile());
            Assert.AreEqual(ListWithEntriesThatAreNotStrings, ReadConfigurationListJson());
        }

        [TestMethod]
        public void CreateProfile_Works_WhenTheListHasEntriesThatAreNotStrings()
        {
            WriteSettingsJson(ListWithEntriesThatAreNotStrings, "\"default\"");

            Assert.IsTrue(ProfileManager.CreateProfile("Play", copyFromActive: false));

            Assert.IsTrue(File.Exists(Path.Combine(_directory, "Play.json")));
            Assert.AreEqual("[\"default\",7,{\"a\":1},null,\"Work\",\"Play\"]", ReadConfigurationListJson());
        }

        [TestMethod]
        public void DeleteProfile_Works_WhenTheListHasEntriesThatAreNotStrings()
        {
            WriteSettingsJson(ListWithEntriesThatAreNotStrings, "\"Work\"");
            File.WriteAllText(Path.Combine(_directory, "Work.json"), "{}");

            Assert.AreEqual(ProfileManager.ProfileDeleteResult.Deleted, ProfileManager.DeleteProfileWithResult("Work"));

            Assert.IsFalse(File.Exists(Path.Combine(_directory, "Work.json")));
            Assert.AreEqual("default", ProfileManager.GetActiveProfile());
            Assert.AreEqual("[\"default\",7,{\"a\":1},null]", ReadConfigurationListJson());
            AssertNoLeftoverFiles();
        }

        // An active profile value that is not a string names no profile, so "default" is active, as
        // for the engine. It must not look like an unreadable file (the live reload would retry
        // forever) and must not block a delete.
        [TestMethod]
        public void ActiveProfileValueThatIsNotAString_CountsAsDefault()
        {
            WriteSettingsJson("[\"default\",\"Work\"]", "7");
            File.WriteAllText(Path.Combine(_directory, "Work.json"), "{}");

            Assert.IsTrue(ProfileManager.TryGetActiveProfile(out string active));
            Assert.AreEqual("default", active);
            Assert.AreEqual("default", ProfileManager.GetActiveProfile());
            Assert.AreEqual(ProfileManager.ProfileDeleteResult.Deleted, ProfileManager.DeleteProfileWithResult("Work"));
            Assert.AreEqual("[\"default\"]", ReadConfigurationListJson());
        }

        // The New profile dialog asks this before it closes, so that it can say what is wrong with
        // the name. It must agree with what CreateProfile refuses.
        [TestMethod]
        [DataRow("")]
        [DataRow("   ")]
        [DataRow("v1.2")]
        [DataRow("a/b")]
        [DataRow("what?")]
        [DataRow("settings")]
        [DataRow("editorSettingsX")]
        [DataRow("deviceProfiles")]
        [DataRow("profileMetadata")]
        [DataRow("COM1")]
        public void CheckNewProfileName_RefusesNamesThatAreNotAllowed(string name)
        {
            Assert.AreEqual(ProfileManager.ProfileNameCheck.NotAllowed, ProfileManager.CheckNewProfileName(name));
            Assert.IsFalse(ProfileManager.CreateProfile(name, copyFromActive: false));
        }

        [TestMethod]
        public void CheckNewProfileName_ReportsAnExistingProfileInAnyLetterCase()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));

            Assert.AreEqual(ProfileManager.ProfileNameCheck.AlreadyExists, ProfileManager.CheckNewProfileName("Work"));
            Assert.AreEqual(ProfileManager.ProfileNameCheck.AlreadyExists, ProfileManager.CheckNewProfileName("work"));
            Assert.AreEqual(ProfileManager.ProfileNameCheck.AlreadyExists, ProfileManager.CheckNewProfileName("default"));
            Assert.AreEqual(ProfileManager.ProfileNameCheck.AlreadyExists, ProfileManager.CheckNewProfileName("Default"));
        }

        [TestMethod]
        public void CheckNewProfileName_AcceptsANewName_AndCreatesNothing()
        {
            Assert.AreEqual(ProfileManager.ProfileNameCheck.Valid, ProfileManager.CheckNewProfileName("Mac keyboard"));

            Assert.IsFalse(File.Exists(Path.Combine(_directory, "Mac keyboard.json")));
            Assert.IsTrue(ProfileManager.CreateProfile("Mac keyboard", copyFromActive: false));
        }

        private const string ListWithEntriesThatAreNotStrings = "[\"default\",7,{\"a\":1},null,\"Work\"]";

        private void WriteSettingsJson(string configurationListJson, string activeValueJson) =>
            File.WriteAllText(
                Path.Combine(_directory, "settings.json"),
                "{\"properties\":{\"activeConfiguration\":{\"value\":" + activeValueJson + "},\"keyboardConfigurations\":{\"value\":" + configurationListJson + "}},\"name\":\"Keyboard Manager\",\"version\":\"1.0\"}");

        private string ReadConfigurationListJson() =>
            System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(_directory, "settings.json")))!["properties"]!["keyboardConfigurations"]!["value"]!.ToJsonString();

        // Opens path for reading without delete sharing, as a native reader does, and closes it on
        // another thread after millisecondsHeld. Disposing waits for that.
        internal static IDisposable HoldOpenBriefly(string path, int millisecondsHeld)
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var release = System.Threading.Tasks.Task.Run(() =>
            {
                System.Threading.Thread.Sleep(millisecondsHeld);
                stream.Dispose();
            });
            return new HeldFile(release);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetShortPathNameW(string longPath, StringBuilder shortPath, uint bufferLength);

        // The 8.3 form of the deepest existing part of path, with the rest appended unchanged.
        private static string ToShortPath(string path)
        {
            string existing = path;
            string rest = string.Empty;
            while (!Directory.Exists(existing) && Path.GetDirectoryName(existing) is string parent)
            {
                rest = Path.Combine(Path.GetFileName(existing), rest);
                existing = parent;
            }

            var buffer = new StringBuilder(1024);
            uint length = GetShortPathNameW(existing, buffer, (uint)buffer.Capacity);
            string shortExisting = length > 0 && length < buffer.Capacity ? buffer.ToString() : existing;
            return Path.TrimEndingDirectorySeparator(Path.Combine(shortExisting, rest));
        }

        // Work exists and is active; editorSettings.json has a turned-off row owned only by Work and
        // a row shared by default and Work.
        private void CreateWorkWithTaggedRows()
        {
            Assert.IsTrue(ProfileManager.CreateProfile("Work", copyFromActive: false));
            Assert.IsTrue(ProfileManager.SetActiveProfile("Work"));
            WriteEditorSettings();
        }

        private void WriteDeviceProfiles(string json) => File.WriteAllText(Path.Combine(_directory, "deviceProfiles.json"), json);

        private EditorSettings ReadEditorSettings() =>
            System.Text.Json.JsonSerializer.Deserialize<EditorSettings>(File.ReadAllText(EditorSettingsPath)) ?? new EditorSettings();

        private static void WriteEditorSettings()
        {
            var settings = new EditorSettings();
            AddRow(settings, "work-only", "65", isActive: false, "Work");
            AddRow(settings, "shared", "66", isActive: true, "default", "Work");
            Assert.IsTrue(SettingsManager.WriteSettings(settings));
        }

        private static void AddRow(EditorSettings settings, string id, string originalKeys, bool isActive, params string[] profiles)
        {
            var mapping = new ShortcutKeyMapping
            {
                OperationType = ShortcutOperationType.RemapShortcut,
                OriginalKeys = originalKeys,
                TargetKeys = "70",
                TargetText = string.Empty,
            };
            settings.ShortcutSettingsDictionary[id] = new ShortcutSettings { Id = id, Shortcut = mapping, IsActive = isActive, Profiles = new List<string>(profiles) };
            if (!settings.ShortcutsByOperationType.TryGetValue(mapping.OperationType, out List<string> ids))
            {
                ids = new List<string>();
                settings.ShortcutsByOperationType[mapping.OperationType] = ids;
            }

            ids.Add(id);
            foreach (string profile in profiles)
            {
                if (!settings.ProfileDictionary.TryGetValue(profile, out List<string> members))
                {
                    members = new List<string>();
                    settings.ProfileDictionary[profile] = members;
                }

                members.Add(id);
            }
        }

        // The files of the folder as they are on disk right now, which is what an editor that ended
        // at this point would leave behind. The transaction lock file is left out: the running
        // delete holds it open, and it has no content.
        private Dictionary<string, byte[]> CaptureFolder()
        {
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.EnumerateFiles(_directory))
            {
                string name = Path.GetFileName(file);
                if (!name.Equals("editorTransaction.lock", StringComparison.OrdinalIgnoreCase))
                {
                    files[name] = File.ReadAllBytes(file);
                }
            }

            return files;
        }

        // Puts the folder back to a captured state and drops what the editor holds in memory, as
        // if the editor had ended at the moment of the capture and a new one now starts.
        private void RestartEditorOn(Dictionary<string, byte[]> files)
        {
            Assert.IsNotNull(files, "The step at which the editor should end was not reached.");
            foreach (string file in Directory.EnumerateFiles(_directory))
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }

            foreach (KeyValuePair<string, byte[]> file in files)
            {
                File.WriteAllBytes(Path.Combine(_directory, file.Key), file.Value);
            }

            SettingsManager.EditorSettings = new EditorSettings();
        }

        // After Work is deleted, its turned-off row is gone and the shared row belongs to default only.
        private static void AssertWorkMembershipIsCleared()
        {
            Assert.IsTrue(SettingsManager.TryReloadSettings());
            Assert.IsFalse(SettingsManager.EditorSettings.ShortcutSettingsDictionary.ContainsKey("work-only"));
            CollectionAssert.AreEqual(new List<string> { "default" }, SettingsManager.EditorSettings.ShortcutSettingsDictionary["shared"].Profiles);
        }

        // Only profile configs and the stores may remain: no moved-aside profile file or temp file.
        private void AssertNoLeftoverFiles()
        {
            foreach (string file in Directory.EnumerateFiles(_directory))
            {
                string name = Path.GetFileName(file);
                Assert.IsFalse(
                    name.Count(c => c == '.') > 1 || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase),
                    $"Unexpected leftover file '{name}'.");
            }
        }

        private sealed class HeldFile(System.Threading.Tasks.Task release) : IDisposable
        {
            public void Dispose() => release.Wait();
        }
    }
}
