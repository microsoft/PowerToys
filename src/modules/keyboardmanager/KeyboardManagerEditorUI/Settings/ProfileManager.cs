// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using ManagedCommon;

namespace KeyboardManagerEditorUI.Settings
{
    /// <summary>
    /// Manages Keyboard Manager profiles. Each profile is one engine config file "{name}.json"
    /// in the Keyboard Manager folder; the active profile is recorded in settings.json under
    /// "activeConfiguration" and listed in "keyboardConfigurations". Switching the active profile
    /// rewrites those values and signals the engine's reload event, which live-swaps the whole
    /// active remap set (verified: the engine re-reads activeConfiguration on that event).
    /// </summary>
    internal static class ProfileManager
    {
        /// <summary>How <see cref="DeleteProfileWithResult(string)"/> ended.</summary>
        public enum ProfileDeleteResult
        {
            /// <summary>The profile was deleted.</summary>
            Deleted,

            /// <summary>The profile could not be deleted and was kept exactly as it was.</summary>
            Kept,

            /// <summary>The profile could not be deleted, and undoing the step already done failed
            /// too: its file could not be moved back (it is kept under its moved-aside name).</summary>
            NotFullyRestored,
        }

        /// <summary>What <see cref="CheckNewProfileName(string)"/> found.</summary>
        public enum ProfileNameCheck
        {
            /// <summary>A profile can be created with this name.</summary>
            Valid,

            /// <summary>The name is empty, has a character a file name can't have or a period, or is
            /// a name that Windows or Keyboard Manager reserves.</summary>
            NotAllowed,

            /// <summary>A profile with this name exists (letter case does not count).</summary>
            AlreadyExists,
        }

        internal const string DefaultProfile = "default";

        // Named event the KBM engine waits on; signaling it makes the engine reload its settings.
        private const string SettingsChangedEventName = "PowerToys_KeyboardManager_Event_Settings";

        // A valid but empty engine config, used when creating a fresh profile.
        private const string EmptyConfigJson =
            "{\"remapKeys\":{\"inProcess\":[]},\"remapKeysToText\":{\"inProcess\":[]}," +
            "\"remapShortcuts\":{\"global\":[],\"appSpecific\":[]}," +
            "\"remapShortcutsToText\":{\"global\":[],\"appSpecific\":[]}}";

        // Win32 error codes reported when a create-new target already exists.
        private const int ErrorFileExists = 80;
        private const int ErrorAlreadyExists = 183;

        // A config file moved aside by DeleteProfile: "{id}.deleting-<guid "N" format>.json", or
        // "{id}.deleting-unregistered-<guid>.json" for a profile that was not registered in
        // settings.json (a "{name}.json" file that GetProfiles found by scanning the folder).
        private static readonly Regex SetAsideFileName = new(
            @"^(?<id>[^.]+)\.deleting-(?<unregistered>unregistered-)?[0-9a-f]{32}\.json$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Lock wait used by the UI; tests pass a shorter one.
        private const int DefaultLockTimeoutMS = 10_000;

        private static string SettingsJsonPath => Path.Combine(SettingsDirectory, "settings.json");

        /// <summary>Gets or sets an action run by CreateProfile right after it checked that the
        /// profile does not exist yet. Unit tests use it to create the file there, as another editor
        /// could. Always null in the product.</summary>
        internal static Action? AfterCreateExistenceCheckForTests { get; set; }

        /// <summary>Gets or sets an action run by DeleteProfile just before it writes settings.json.
        /// Unit tests use it to make later steps fail. Always null in the product.</summary>
        internal static Action? BeforeDeleteCommitForTests { get; set; }

        /// <summary>Gets or sets an action run by DeleteProfile right after it wrote settings.json.
        /// Unit tests use it to capture the folder as an editor that ended there would leave it, or
        /// to make later steps fail. Always null in the product.</summary>
        internal static Action? AfterDeleteCommitForTests { get; set; }

        /// <summary>Gets or sets the number of engine reloads requested while the folder was redirected
        /// for tests (and therefore not sent).</summary>
        internal static int SuppressedEngineReloadsForTests { get; set; }

        /// <summary>Folder holding the profile configs + settings.json — exposed so the editor can
        /// watch settings.json for engine-driven active-profile changes (auto-switch / cycle hotkey).</summary>
        public static string SettingsDirectory => KeyboardManagerPaths.SettingsDirectory;

        private static string ConfigPath(string profile) => Path.Combine(SettingsDirectory, profile + ".json");

        /// <summary>
        /// Creates an empty default.json only when it is missing; never overwrites an existing one
        /// (its mappings must be preserved). "default" is the engine's fallback profile, but on a
        /// fresh setup its file need not exist yet, so any code path that points activeConfiguration
        /// at "default" must first make sure the file is there for the engine to load.
        /// </summary>
        private static void EnsureDefaultProfileExists()
        {
            try
            {
                // Exclusive create: another editor's first save can create default.json between
                // any existence check and our write, and a plain write would truncate it.
                TryCreateFileExclusive(ConfigPath(DefaultProfile), EmptyConfigJson);
            }
            catch (Exception ex)
            {
                Logger.LogError($"ProfileManager.EnsureDefaultProfileExists: {ex.Message}");
            }
        }

        /// <summary>
        /// Creates <paramref name="path"/> with <paramref name="content"/> only if no file exists
        /// there yet. Returns false, leaving the existing file untouched, when another process
        /// created it first; any other I/O failure is thrown. Unlike a File.Exists check followed by
        /// a write, the create and the existence test are one atomic file-system operation.
        /// </summary>
        internal static bool TryCreateFileExclusive(string path, string content)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var writer = new StreamWriter(stream);
                writer.Write(content);
                return true;
            }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is ErrorFileExists or ErrorAlreadyExists)
            {
                return false;
            }
        }

        // Files that live in the save folder but are NOT remap-profile configs and must never
        // be surfaced as selectable profiles: the module settings, the editor's per-profile
        // caches ("editorSettings*"), the device->profile auto-switch map ("deviceProfiles"),
        // and dotted backups like "default.backup-...". Kept in one place so the discovery scan
        // and the name validator can never drift apart; the rule itself lives in the settings
        // library, where backup and restore and the DSC profile resource use it too.
        private static bool IsReservedConfigStem(string stem) =>
            Microsoft.PowerToys.Settings.UI.Library.KeyboardManagerSettings.IsReservedProfileFileStem(stem);

        /// <summary>
        /// Returns the known profile names. Reads "keyboardConfigurations" from settings.json and
        /// also scans "{name}.json" files so externally created profiles are picked up. Always
        /// includes the built-in "default".
        /// </summary>
        public static IReadOnlyList<string> GetProfiles()
        {
            var names = new List<string>();

            RecoverSetAsideFiles();

            try
            {
                if (ReadSettingsRoot()?["properties"]?["keyboardConfigurations"]?["value"] is JsonArray configs)
                {
                    foreach (JsonNode? item in configs)
                    {
                        string? name = AsString(item);

                        // A saved list (restored from a backup, or edited by hand) can name one of
                        // the module's own files, such as "deviceProfiles", or something that is not
                        // a file name at all. Like the scan below, it must not offer that as a profile.
                        if (!string.IsNullOrEmpty(name) && IsUsableProfileId(name) && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                        {
                            names.Add(name);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"ProfileManager.GetProfiles: failed reading settings.json: {ex.Message}");
            }

            try
            {
                if (Directory.Exists(SettingsDirectory))
                {
                    foreach (string file in Directory.EnumerateFiles(SettingsDirectory, "*.json"))
                    {
                        string stem = Path.GetFileNameWithoutExtension(file);

                        // Skip settings.json, editor caches, the device map, and dotted backups.
                        if (IsReservedConfigStem(stem))
                        {
                            continue;
                        }

                        // Profile ids are file names, so ids differing only in case are one profile.
                        if (!names.Contains(stem, StringComparer.OrdinalIgnoreCase))
                        {
                            names.Add(stem);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"ProfileManager.GetProfiles: failed scanning config files: {ex.Message}");
            }

            if (!names.Contains(DefaultProfile, StringComparer.OrdinalIgnoreCase))
            {
                names.Insert(0, DefaultProfile);
            }

            return names;
        }

        // The moved-aside config files ("{id}.deleting-[unregistered-]<guid>.json") in the folder,
        // with their ids and whether the profile was unregistered when it was deleted.
        private static IEnumerable<(string Path, string Id, bool WasUnregistered)> FindSetAsideFiles()
        {
            if (!Directory.Exists(SettingsDirectory))
            {
                yield break;
            }

            foreach (string file in Directory.EnumerateFiles(SettingsDirectory, "*.deleting-*.json"))
            {
                Match match = SetAsideFileName.Match(Path.GetFileName(file));
                if (match.Success)
                {
                    yield return (file, match.Groups["id"].Value, match.Groups["unregistered"].Success);
                }
            }
        }

        /// <summary>
        /// Cleans up config files that DeleteProfile moved aside and never finished with: the process
        /// ended mid-delete, or a step afterwards failed. Only set-aside files whose "{id}.json" is
        /// absent are touched:
        /// <list type="bullet">
        /// <item>The id is still registered in settings.json: the delete did not commit, so the file
        /// is moved back.</item>
        /// <item>The profile was not registered when it was deleted (its file name says so): nothing
        /// on disk tells whether that delete committed, so the file is moved back. Restoring a
        /// deleted profile only means deleting it again; removing a kept one would lose it.</item>
        /// <item>Otherwise the delete unregistered the profile, so it committed, and it is finished
        /// here: what the profile left in the other stores (its mappings' membership, keyboard
        /// assignments, display name) is cleared, then the file is removed.</item>
        /// </list>
        /// DeleteProfile changes the membership only after its commit, so a file that is moved back
        /// here always finds the profile's membership, and with it its turned-off mappings, as it was.
        /// Runs only when the editor transaction lock is free right now, because a delete in progress
        /// holds it while its file is moved aside.
        /// </summary>
        private static void RecoverSetAsideFiles()
        {
            try
            {
                var leftovers = FindSetAsideFiles()
                    .Where(f => !File.Exists(ConfigPath(f.Id)))
                    .ToList();
                if (leftovers.Count == 0)
                {
                    return;
                }

                using FileStream? transactionLock = SettingsManager.TryAcquireMappingTransactionLock(timeoutMS: 0);
                if (transactionLock == null)
                {
                    return;
                }

                HashSet<string> registered = ReadRegisteredProfiles();
                bool restoredAny = false;
                foreach ((string file, string id, bool wasUnregistered) in leftovers)
                {
                    string path = ConfigPath(id);
                    if (File.Exists(path))
                    {
                        continue; // an earlier leftover of the same id was just moved back
                    }

                    if (registered.Contains(id) || wasUnregistered)
                    {
                        Logger.LogWarning($"ProfileManager: restoring '{file}', left behind by a delete that did not finish.");
                        restoredAny |= RestoreSetAsideFile(file, path);
                    }
                    else
                    {
                        // The file goes last, and stays when the membership could not be cleared:
                        // while it is there, this cleanup runs again.
                        Logger.LogWarning($"ProfileManager: removing '{file}', left behind by a committed delete, and what the profile left in the other stores.");
                        if (RemoveLeftoversOfDeletedProfile(id))
                        {
                            TryDeleteFile(file);
                        }
                    }
                }

                // While a file was moved aside the engine may have reloaded and found no file for
                // that profile (empty tables if it is the active one). Have it read the file again,
                // as the rollback inside DeleteProfile does.
                if (restoredAny)
                {
                    SignalEngineReload();
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"ProfileManager: could not clean up moved-aside profile files: {ex.Message}");
            }
        }

        /// <summary>
        /// A profile as the UI should present it: <see cref="Id"/> is the stable identity (the config
        /// filename stem, used in activeConfiguration / keyboardConfigurations / mapping membership /
        /// device assignments), and <see cref="DisplayName"/> is the editable label shown to the user
        /// (equal to the id until it has been renamed).
        /// </summary>
        public readonly record struct ProfileInfo(string Id, string DisplayName);

        /// <summary>
        /// Returns the known profiles as (id, display name) pairs, in the same order as
        /// <see cref="GetProfiles"/>. The display name falls back to the id when none has been set.
        /// </summary>
        public static IReadOnlyList<ProfileInfo> GetProfilesWithDisplayNames()
        {
            var result = new List<ProfileInfo>();
            foreach (string id in GetProfiles())
            {
                result.Add(new ProfileInfo(id, ProfileMetadataManager.GetDisplayName(id)));
            }

            return result;
        }

        /// <summary>Gets the editable display name for a profile id (falls back to the id itself).</summary>
        public static string GetDisplayName(string id) => ProfileMetadataManager.GetDisplayName(id);

        /// <summary>
        /// Renames a profile by changing only its display name. The profile's id (its {id}.json file
        /// and every reference in settings.json / mapping membership / device assignments) is left
        /// untouched, so a rename can never orphan a config or silently break auto-switching — the cost
        /// that made a filename-based rename risky. The new name is a free-form label; it need not be a
        /// valid filename because it is never used as one. Returns false for a blank name.
        /// </summary>
        public static bool RenameProfile(string id, string newDisplayName)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(newDisplayName))
            {
                return false;
            }

            return ProfileMetadataManager.SetDisplayName(id, newDisplayName.Trim());
        }

        /// <summary>Gets the active profile name (defaults to "default").</summary>
        public static string GetActiveProfile()
        {
            try
            {
                string? active = AsString(ReadSettingsRoot()?["properties"]?["activeConfiguration"]?["value"]);
                return ActiveProfileOrDefault(active);
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"ProfileManager.GetActiveProfile: {ex.Message}");
                return DefaultProfile;
            }
        }

        // The active profile a settings.json names. One that names no profile, or a name that cannot
        // be a profile (one of the module's own files such as "deviceProfiles", after a restore or a
        // hand edit), means the built-in profile: the engine loads "default" in that case too
        // (MappingConfiguration::LoadSettings), and neither side reads an internal store as mappings.
        private static string ActiveProfileOrDefault(string? active) =>
            string.IsNullOrEmpty(active) || !IsUsableProfileId(active) ? DefaultProfile : active;

        // Whether a profile id read from a file can be a profile: a file name that is not reserved.
        // The engine's rule is KeyboardManagerSettingsFile::IsActivatableProfileName.
        private static bool IsUsableProfileId(string id) => IsValidProfileName(id, allowReservedDeviceName: true);

        /// <summary>
        /// Reads the active profile for callers that must not act on a guess (a live reload):
        /// returns false when settings.json exists but cannot be read or parsed right now, where
        /// <see cref="GetActiveProfile"/> would answer "default". No settings.json at all means
        /// "default" is active, as it does there.
        /// </summary>
        internal static bool TryGetActiveProfile(out string profile, bool logFailure = true)
        {
            try
            {
                string? active = AsString(ReadSettingsRoot()?["properties"]?["activeConfiguration"]?["value"]);
                profile = ActiveProfileOrDefault(active);
                return true;
            }
            catch (Exception ex)
            {
                // A caller that tries again on a timer logs the first failure only.
                if (logFailure)
                {
                    Logger.LogWarning($"ProfileManager.TryGetActiveProfile: {ex.Message}");
                }

                profile = DefaultProfile;
                return false;
            }
        }

        /// <summary>
        /// Makes <paramref name="profile"/> the active profile and signals the engine to reload.
        /// Returns false if the profile's config file does not exist (an empty one is created for
        /// the built-in "default" profile).
        /// </summary>
        public static bool SetActiveProfile(string profile)
        {
            if (string.IsNullOrWhiteSpace(profile))
            {
                return false;
            }

            // One of the module's own files ("deviceProfiles", "settings", ...) is never a profile,
            // also when a restored or hand-edited settings.json lists it. Activating it would make
            // the engine and the editor read that file as mappings.
            if (!IsUsableProfileId(profile))
            {
                Logger.LogWarning("ProfileManager.SetActiveProfile: not a profile name (reserved for Keyboard Manager's own files, or not a file name)");
                return false;
            }

            try
            {
                // The picker always lists "default", but a fresh setup need not have default.json
                // yet (e.g. a profile was created before any default mapping was saved). Create it
                // empty so switching back to the built-in profile works.
                if (profile.Equals(DefaultProfile, StringComparison.OrdinalIgnoreCase))
                {
                    EnsureDefaultProfileExists();
                }

                // Under the transaction lock, like a delete: otherwise another editor window could
                // delete this profile between the check below and the write, and the write would
                // put the deleted profile back as registered and active.
                using (FileStream? transactionLock = SettingsManager.TryAcquireMappingTransactionLock())
                {
                    if (transactionLock == null)
                    {
                        Logger.LogWarning("ProfileManager.SetActiveProfile: could not acquire the editor transaction lock.");
                        return false;
                    }

                    if (!File.Exists(ConfigPath(profile)))
                    {
                        Logger.LogWarning("ProfileManager.SetActiveProfile: the profile's file does not exist");
                        return false;
                    }

                    JsonObject root = (ReadSettingsRoot() as JsonObject) ?? CreateDefaultSettingsRoot();
                    JsonObject properties = EnsureObject(root, "properties");
                    SetValueProperty(properties, "activeConfiguration", profile);
                    AddToConfigurationList(properties, profile);
                    WriteSettingsRoot(root);
                }

                SignalEngineReload();
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogError($"ProfileManager.SetActiveProfile('{profile}'): {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Tells whether <see cref="CreateProfile(string, string?)"/> would refuse
        /// <paramref name="profile"/> because of the name itself, and why, so that the dialog can say
        /// so while the user can still correct the name. Creates nothing, and a create can still
        /// fail afterwards for another reason.
        /// </summary>
        public static ProfileNameCheck CheckNewProfileName(string profile)
        {
            if (!IsValidProfileName(profile))
            {
                return ProfileNameCheck.NotAllowed;
            }

            return ProfileExists(profile) ? ProfileNameCheck.AlreadyExists : ProfileNameCheck.Valid;
        }

        // Whether a profile with this id exists, for a create. "default" is the built-in profile: it
        // always exists for the user, even without a file. Profile ids are file names, so ids
        // differing only in case are the same profile, and a registered profile whose file is
        // missing still counts as existing.
        private static bool ProfileExists(string profile) =>
            profile.Equals(DefaultProfile, StringComparison.OrdinalIgnoreCase) ||
            File.Exists(ConfigPath(profile)) ||
            GetProfiles().Any(p => p.Equals(profile, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Creates a new profile config file (empty, or copied from the current active profile) and
        /// registers it in settings.json. Does not switch to it. Returns false on invalid name or if
        /// a profile with that name already exists.
        /// </summary>
        public static bool CreateProfile(string profile, bool copyFromActive) =>
            CreateProfile(profile, copyFromActive ? GetActiveProfile() : null);

        /// <summary>
        /// Creates a new profile config file and registers it in settings.json. Does not switch to it.
        /// <paramref name="copyFromProfile"/> names the profile to copy, or is null for an empty
        /// profile. Callers with a dialog pass the profile captured when it opened, so a profile switch
        /// while it is open does not change what is copied. Returns false on an invalid name (including
        /// "default" in any case), if a profile with that name already exists (ignoring case), if the
        /// profile to copy no longer exists ("default" without a file yet is copied as an empty
        /// profile), or if what an earlier profile with the id left behind can't be cleared. The id is
        /// reserved by creating its file exclusively before anything is cleared, and the file is
        /// removed again when a later step fails.
        /// </summary>
        public static bool CreateProfile(string profile, string? copyFromProfile)
        {
            // "default" is the built-in profile: it always exists for the user, even without a file,
            // and must never be created (or purged) through here, in any letter case.
            if (!IsValidProfileName(profile) || profile.Equals(DefaultProfile, StringComparison.OrdinalIgnoreCase))
            {
                Logger.LogWarning($"ProfileManager.CreateProfile: invalid name '{profile}'");
                return false;
            }

            string target = ConfigPath(profile);
            bool created = false;
            try
            {
                if (ProfileExists(profile))
                {
                    Logger.LogWarning($"ProfileManager.CreateProfile: '{profile}' already exists");
                    return false;
                }

                AfterCreateExistenceCheckForTests?.Invoke();

                string? copySource = null;
                if (copyFromProfile != null)
                {
                    bool isDefault = copyFromProfile.Equals(DefaultProfile, StringComparison.OrdinalIgnoreCase);
                    if (!isDefault && !IsValidProfileName(copyFromProfile, allowReservedDeviceName: true))
                    {
                        Logger.LogWarning($"ProfileManager.CreateProfile: invalid profile to copy '{copyFromProfile}'");
                        return false;
                    }

                    if (File.Exists(ConfigPath(copyFromProfile)))
                    {
                        copySource = ConfigPath(copyFromProfile);
                    }
                    else if (!isDefault)
                    {
                        // Creating an empty profile instead would silently drop the copy asked for.
                        Logger.LogWarning($"ProfileManager.CreateProfile: the profile to copy, '{copyFromProfile}', no longer exists");
                        return false;
                    }
                }

                // Reserve the id first: both branches create the file exclusively, so if another editor
                // created the same profile after the check above, this one fails instead of
                // overwriting it, and before it has purged anything that profile owns.
                if (copySource != null)
                {
                    try
                    {
                        File.Copy(copySource, target, overwrite: false);
                    }
                    catch (IOException ex) when ((ex.HResult & 0xFFFF) is ErrorFileExists or ErrorAlreadyExists)
                    {
                        Logger.LogWarning($"ProfileManager.CreateProfile: '{profile}' was created by another editor");
                        return false;
                    }
                }
                else if (!TryCreateFileExclusive(target, EmptyConfigJson))
                {
                    Logger.LogWarning($"ProfileManager.CreateProfile: '{profile}' was created by another editor");
                    return false;
                }

                created = true;

                if (!PurgeLeftoversOfReusedId(profile))
                {
                    RemoveCreatedProfileFile(target);
                    return false;
                }

                // Register it under the transaction lock, so that this read-modify-write of
                // settings.json cannot interleave with another editor window's delete or switch.
                using (FileStream? transactionLock = SettingsManager.TryAcquireMappingTransactionLock())
                {
                    if (transactionLock == null)
                    {
                        Logger.LogWarning("ProfileManager.CreateProfile: could not acquire the editor transaction lock.");
                        RemoveCreatedProfileFile(target);
                        return false;
                    }

                    JsonObject root = (ReadSettingsRoot() as JsonObject) ?? CreateDefaultSettingsRoot();
                    JsonObject properties = EnsureObject(root, "properties");
                    AddToConfigurationList(properties, profile);
                    WriteSettingsRoot(root);
                }

                return true;
            }
            catch (Exception ex)
            {
                Logger.LogError($"ProfileManager.CreateProfile('{profile}'): {ex.Message}");
                if (created)
                {
                    RemoveCreatedProfileFile(target);
                }

                return false;
            }
        }

        // A profile that used this id before may have left mapping membership, keyboard assignments or
        // a display name behind (a delete from an older build, or one whose last cleanup steps failed).
        // Clears them, so a new profile with the id starts empty instead of showing the old profile's
        // turned-off rows or being auto-switched to. Call only after the id was reserved by creating
        // its file. Runs under the editor transaction lock, which a running delete holds until it has
        // finished or rolled back.
        private static bool PurgeLeftoversOfReusedId(string profile)
        {
            using FileStream? transactionLock = SettingsManager.TryAcquireMappingTransactionLock();
            if (transactionLock == null)
            {
                Logger.LogWarning($"ProfileManager.CreateProfile('{profile}'): could not acquire the editor transaction lock.");
                return false;
            }

            // A moved-aside "{id}.deleting-*.json" means a delete of this id is unfinished: it rolled
            // back but could not move its file back (our new file was in the way), or it committed and
            // its cleanup is still pending. In the first case that profile still exists, so neither
            // purge its membership nor take its id. Once our file is removed, the leftover cleanup in
            // GetProfiles() puts the original back (the id of such a delete is still registered, or
            // the set-aside name records that it never was), or finishes the committed delete.
            if (FindSetAsideFiles().Any(f => f.Id.Equals(profile, StringComparison.OrdinalIgnoreCase)))
            {
                Logger.LogWarning($"ProfileManager.CreateProfile('{profile}'): a profile with this id is still being deleted or restored.");
                return false;
            }

            if (!SettingsManager.RemoveProfileMembershipWhileLocked(profile, out _) ||
                !DeviceProfileManager.RemoveAssignmentsForProfile(profile) ||
                !ProfileMetadataManager.Remove(profile))
            {
                Logger.LogWarning($"ProfileManager.CreateProfile: could not clear what an earlier '{profile}' left behind");
                return false;
            }

            return true;
        }

        // Undoes the file creation of a CreateProfile that failed after reserving the id.
        private static void RemoveCreatedProfileFile(string path)
        {
            if (!TryDeleteFile(path))
            {
                Logger.LogError($"ProfileManager.CreateProfile: could not remove '{path}' after a failed create.");
            }
        }

        /// <summary>
        /// Deletes a profile's config file and unregisters it, dropping the profile from the editor
        /// settings' membership as well. The built-in "default" profile cannot be deleted. If the
        /// deleted profile was active, switches to "default" and signals a reload.
        /// Returns false when the profile could not be deleted. In that case the profile is normally
        /// kept as it was (its {name}.json, its registration and its mappings' membership); see
        /// <see cref="DeleteProfileWithResult(string)"/> for the rare case where undoing failed too.
        /// </summary>
        public static bool DeleteProfile(string profile) => DeleteProfileWithResult(profile) == ProfileDeleteResult.Deleted;

        /// <summary>
        /// Like <see cref="DeleteProfile"/>, but tells a failure that left the profile exactly as it was
        /// (<see cref="ProfileDeleteResult.Kept"/>) apart from one whose undo also failed
        /// (<see cref="ProfileDeleteResult.NotFullyRestored"/>).
        /// </summary>
        public static ProfileDeleteResult DeleteProfileWithResult(string profile) =>
            DeleteProfileWithResult(profile, DefaultLockTimeoutMS);

        internal static ProfileDeleteResult DeleteProfileWithResult(string profile, int lockTimeoutMS)
        {
            if (string.IsNullOrWhiteSpace(profile) || profile.Equals(DefaultProfile, StringComparison.OrdinalIgnoreCase))
            {
                return ProfileDeleteResult.Kept;
            }

            // One of the module's own files is not a profile; moving it aside would take the store away.
            if (IsReservedConfigStem(profile))
            {
                Logger.LogWarning("ProfileManager.DeleteProfile: the name is reserved for Keyboard Manager's own files");
                return ProfileDeleteResult.Kept;
            }

            string path = ConfigPath(profile);
            string? setAsidePath = null;
            bool committed = false;

            // Take the editor transaction lock BEFORE touching any file. If another editor holds it,
            // nothing has been changed yet and the delete fails cleanly. It is held for the whole
            // delete, rollback and cleanup included, so no other editor acts on a half-deleted profile.
            //
            // The order of the steps is what makes a delete safe against the editor ending at any
            // point (see RecoverSetAsideFiles for the other half):
            //   1. move {id}.json aside;
            //   2. commit: write settings.json without the profile;
            //   3. only then clear the profile's membership in the editor settings (its turned-off
            //      mappings exist nowhere else), its keyboard assignments and its display name;
            //   4. remove the moved-aside file.
            // Ending before the commit leaves the profile registered with its membership untouched, and
            // the cleanup moves the file back. Ending after it leaves the moved-aside file of a
            // profile that is no longer registered, and the cleanup finishes steps 3 and 4.
            FileStream? transactionLock;
            try
            {
                transactionLock = SettingsManager.TryAcquireMappingTransactionLock(lockTimeoutMS);
            }
            catch (Exception ex)
            {
                Logger.LogError($"ProfileManager.DeleteProfile('{profile}'): {ex.Message}");
                return ProfileDeleteResult.Kept;
            }

            if (transactionLock == null)
            {
                Logger.LogWarning($"ProfileManager.DeleteProfile('{profile}'): could not acquire the editor transaction lock.");
                return ProfileDeleteResult.Kept;
            }

            using (transactionLock)
            {
                try
                {
                    // Move the config file aside instead of deleting it, so it can be put back if a later
                    // step fails. The dotted name hides it from GetProfiles() (IsReservedConfigStem), and
                    // the engine only opens {name}.json. If the file can't be moved (e.g. it is locked),
                    // abort before touching any other store.
                    bool wasRegistered = IsRegistered(profile);
                    if (File.Exists(path))
                    {
                        // An unregistered profile's delete leaves no trace in settings.json, so its
                        // set-aside name records that; see RecoverSetAsideFiles.
                        string marker = wasRegistered ? string.Empty : "unregistered-";
                        string target = Path.Combine(SettingsDirectory, $"{profile}.deleting-{marker}{Guid.NewGuid():N}.json");
                        File.Move(path, target);
                        setAsidePath = target;
                    }

                    // The membership is NOT touched before the commit. If the editor ends between the
                    // two, the cleanup moves the file back, and the profile's turned-off mappings must
                    // then still be there: they exist only in the editor settings.
                    JsonObject root = (ReadSettingsRoot() as JsonObject) ?? CreateDefaultSettingsRoot();
                    JsonObject properties = EnsureObject(root, "properties");
                    RemoveFromConfigurationList(properties, profile);

                    // Decide the fallback from the state on disk RIGHT NOW, not from a snapshot taken at
                    // the top of this method: an engine auto-switch in another process can set
                    // activeConfiguration to this very profile in the window between that snapshot and
                    // here (the switch writes active=profile while its {name}.json still exists, then we
                    // delete the file). A stale "was it active when I started?" check misses that and would
                    // persist a just-deleted profile as active. Re-reading activeConfiguration here and
                    // normalizing when it names the deleted profile closes that interleaving; the mirror
                    // ordering (we delete first, the switch fires after) is refused by the engine's
                    // commit-time validation in SwitchActiveProfile. Basing the decision purely on the
                    // fresh value also avoids wrongly forcing "default" when an in-between switch moved the
                    // active profile to a different, still-valid one.
                    string? currentActive = AsString(properties["activeConfiguration"]?["value"]);
                    bool activeIsDeleted = !string.IsNullOrEmpty(currentActive)
                        && currentActive.Equals(profile, StringComparison.OrdinalIgnoreCase);
                    if (activeIsDeleted)
                    {
                        // Guarantee the fallback target exists before we point activeConfiguration at it.
                        // The engine resolves activeConfiguration by opening {name}.json and, on a failed
                        // read, keeps its previous in-memory mappings — so falling back to "default" with
                        // no default.json would leave the just-deleted profile's remaps live while the
                        // editor shows an empty default.
                        EnsureDefaultProfileExists();
                        SetValueProperty(properties, "activeConfiguration", DefaultProfile);
                    }

                    BeforeDeleteCommitForTests?.Invoke();
                    WriteSettingsRoot(root);
                    committed = true;

                    if (activeIsDeleted)
                    {
                        SignalEngineReload();
                    }

                    AfterDeleteCommitForTests?.Invoke();

                    // The profile is now deleted; what is left is cleanup, so a failure from here on is
                    // logged, not reported.
                    if (wasRegistered)
                    {
                        // settings.json records the commit, and the moved-aside file marks the cleanup
                        // as unfinished: it goes last, and stays when the membership could not be
                        // cleared, so that the cleanup in GetProfiles() finishes the job later (also
                        // if the editor ends in between).
                        if (RemoveLeftoversOfDeletedProfile(profile) && setAsidePath != null)
                        {
                            TryDeleteFile(setAsidePath);
                        }
                    }
                    else if (setAsidePath == null || TryDeleteFile(setAsidePath))
                    {
                        // Nothing in settings.json records the delete of an unregistered profile, so
                        // the cleanup in GetProfiles() moves a moved-aside file of it back. Its stores
                        // are therefore cleared only once that file is gone; while it is still there,
                        // the profile can come back and must find its turned-off mappings.
                        RemoveLeftoversOfDeletedProfile(profile);
                    }

                    return ProfileDeleteResult.Deleted;
                }
                catch (Exception ex)
                {
                    Logger.LogError($"ProfileManager.DeleteProfile('{profile}'): {ex.Message}");
                    if (committed)
                    {
                        return ProfileDeleteResult.Deleted;
                    }

                    // A step before settings.json was updated failed: put the file back so the profile
                    // stays exactly as it was (its membership has not been touched yet). The lock is
                    // still held here.
                    return RollBackDelete(profile, path, setAsidePath);
                }
            }
        }

        // Clears what a deleted profile left in the other stores, after its delete committed. The
        // caller holds the editor transaction lock. A step that fails is logged, and the delete still
        // counts as done. Returns whether the membership was cleared: when it was not, the caller
        // keeps the moved-aside file, so that the cleanup in GetProfiles() tries again. CreateProfile
        // purges whatever is still left before the id is reused. Dropping the membership removes the
        // profile's turned-off rows; dropping the assignments keeps auto-switch from targeting the
        // deleted profile (the engine also refuses a switch to a missing file); dropping the metadata
        // keeps a later profile with the same id from inheriting the old display name.
        private static bool RemoveLeftoversOfDeletedProfile(string profile)
        {
            bool membershipRemoved = SettingsManager.RemoveProfileMembershipWhileLocked(profile, out _);
            bool assignmentsRemoved = DeviceProfileManager.RemoveAssignmentsForProfile(profile);
            bool metadataRemoved = ProfileMetadataManager.Remove(profile);
            if (!membershipRemoved || !assignmentsRemoved || !metadataRemoved)
            {
                Logger.LogWarning($"ProfileManager: cleanup after deleting '{profile}' did not complete (membership: {membershipRemoved}, keyboard assignments: {assignmentsRemoved}, display name: {metadataRemoved}).");
            }

            return membershipRemoved;
        }

        // Undoes the one step of a DeleteProfile that failed before settings.json was updated: the
        // file it moved aside. The caller still holds the editor transaction lock. Reports
        // NotFullyRestored when that fails too, so the UI does not claim the profile was kept as it was.
        private static ProfileDeleteResult RollBackDelete(string profile, string path, string? setAsidePath)
        {
            bool restored = RestoreSetAsideFile(setAsidePath, path);

            // While the file was moved aside, the engine may have reloaded (e.g. after a change in
            // Settings) and found no {name}.json for the active profile, which leaves it with an empty
            // remap table. Ask it to reload now that the file is back; an extra reload is harmless.
            if (setAsidePath != null && GetActiveProfile().Equals(profile, StringComparison.OrdinalIgnoreCase))
            {
                SignalEngineReload();
            }

            return restored ? ProfileDeleteResult.Kept : ProfileDeleteResult.NotFullyRestored;
        }

        // Puts a config file moved aside by DeleteProfile back under its own name. If that fails, the
        // moved file is left in place (hidden, but not lost), the failure is logged with its path, and
        // false is returned.
        private static bool RestoreSetAsideFile(string? setAsidePath, string path)
        {
            if (setAsidePath == null)
            {
                return true;
            }

            try
            {
                File.Move(setAsidePath, path);
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogError($"ProfileManager: could not move '{setAsidePath}' back to '{path}': {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Signals the KBM engine to reload its settings (picking up a changed activeConfiguration).
        /// A missing event is not fatal: the engine reads settings on next start.
        /// </summary>
        public static void SignalEngineReload()
        {
            // Unit tests work on a temporary folder; never make a running engine reload the user's
            // real settings because of them.
            if (KeyboardManagerPaths.IsRedirectedForTests)
            {
                SuppressedEngineReloadsForTests++;
                return;
            }

            try
            {
                using EventWaitHandle handle = EventWaitHandle.OpenExisting(SettingsChangedEventName);
                handle.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Logger.LogInfo("ProfileManager.SignalEngineReload: engine reload event not present (engine not running?)");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"ProfileManager.SignalEngineReload: {ex.Message}");
            }
        }

        private static bool IsValidProfileName(string profile, bool allowReservedDeviceName = false)
        {
            if (string.IsNullOrWhiteSpace(profile))
            {
                return false;
            }

            // Reject reserved names (settings / editor caches / device map / dotted backups)
            // and any name with filesystem-invalid characters.
            if (profile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || IsReservedConfigStem(profile))
            {
                return false;
            }

            // A reserved device name ("NUL", "CON", "COM1", ...) is not a file on every Windows version:
            // "NUL.json" can open the NUL device, so the profile would be registered without a file.
            // Only a new name is refused: a profile that already exists under such a name (possible
            // on Windows versions where it is an ordinary file) can still be copied.
            return allowReservedDeviceName || !IsReservedDeviceName(profile);
        }

        internal static bool IsReservedDeviceName(string name)
        {
            string stem = name.TrimEnd(' ', '.');
            int dot = stem.IndexOf('.', StringComparison.Ordinal);
            if (dot >= 0)
            {
                stem = stem[..dot].TrimEnd(' ');
            }

            if (stem.Length == 3)
            {
                return stem.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
                    stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
                    stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
                    stem.Equals("NUL", StringComparison.OrdinalIgnoreCase);
            }

            return stem.Length == 4 &&
                (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
                (char.IsAsciiDigit(stem[3]) || stem[3] is '¹' or '²' or '³');
        }

        // The ids listed in settings.json's "keyboardConfigurations" (case-insensitive). Throws when
        // settings.json exists but cannot be read.
        private static HashSet<string> ReadRegisteredProfiles()
        {
            var registered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (ReadSettingsRoot()?["properties"]?["keyboardConfigurations"]?["value"] is JsonArray configs)
            {
                foreach (JsonNode? item in configs)
                {
                    if (AsString(item) is string name)
                    {
                        registered.Add(name);
                    }
                }
            }

            return registered;
        }

        // Whether the profile is registered. When that cannot be read, it counts as unregistered,
        // which makes the leftover cleanup keep a moved-aside file rather than remove it.
        private static bool IsRegistered(string profile)
        {
            try
            {
                return ReadRegisteredProfiles().Contains(profile);
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"ProfileManager: could not read the registered profiles: {ex.Message}");
                return false;
            }
        }

        private static JsonNode? ReadSettingsRoot()
        {
            return File.Exists(SettingsJsonPath) ? JsonNode.Parse(File.ReadAllText(SettingsJsonPath)) : null;
        }

        private static JsonObject CreateDefaultSettingsRoot()
        {
            return new JsonObject
            {
                ["properties"] = new JsonObject(),
                ["name"] = "Keyboard Manager",
                ["version"] = "1.0",
            };
        }

        // Writes settings.json through a temporary file that replaces it in one step (as
        // SettingsManager.WriteSettings does for editorSettings.json), so a failed write leaves the old
        // file intact instead of a truncated one. Throws on failure.
        private static void WriteSettingsRoot(JsonNode root)
        {
            Directory.CreateDirectory(SettingsDirectory);
            string temporaryPath = Path.Combine(SettingsDirectory, $"settings.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllText(temporaryPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
                SettingsFileReplacer.Replace(temporaryPath, SettingsJsonPath);
            }
            finally
            {
                TryDeleteFile(temporaryPath);
            }

            // A replace by rename raises no last-write change notification for settings.json, and
            // its watchers (this editor's other windows, the Settings app) only listen for those.
            // A reader that has the file open for a moment can block this too, so it is retried
            // briefly; a lasting failure only delays the other windows until the next change.
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.SetLastWriteTimeUtc(SettingsJsonPath, DateTime.UtcNow);
                    break;
                }
                catch (Exception) when (attempt < 3)
                {
                    Thread.Sleep(50);
                }
                catch (Exception ex)
                {
                    Logger.LogWarning($"ProfileManager: could not update the time stamp of settings.json: {ex.Message}");
                    break;
                }
            }
        }

        // The text of a settings.json value, or null when it is missing or not a string. A hand-edited
        // or damaged file can hold a number, an object or an array where a profile name belongs; such
        // a value names no profile (the engine skips it too) and must not make the whole read fail.
        private static string? AsString(JsonNode? node) =>
            node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

        private static JsonObject EnsureObject(JsonObject parent, string key)
        {
            if (parent[key] is JsonObject existing)
            {
                return existing;
            }

            var created = new JsonObject();
            parent[key] = created;
            return created;
        }

        private static void SetValueProperty(JsonObject properties, string key, string value)
        {
            EnsureObject(properties, key)["value"] = value;
        }

        private static void AddToConfigurationList(JsonObject properties, string profile)
        {
            JsonObject holder = EnsureObject(properties, "keyboardConfigurations");
            if (holder["value"] is not JsonArray array)
            {
                array = new JsonArray();
                holder["value"] = array;
            }

            if (!array.Any(n => string.Equals(AsString(n), profile, StringComparison.OrdinalIgnoreCase)))
            {
                array.Add(profile);
            }
        }

        private static void RemoveFromConfigurationList(JsonObject properties, string profile)
        {
            if (properties["keyboardConfigurations"]?["value"] is not JsonArray array)
            {
                return;
            }

            for (int i = array.Count - 1; i >= 0; i--)
            {
                if (string.Equals(AsString(array[i]), profile, StringComparison.OrdinalIgnoreCase))
                {
                    array.RemoveAt(i);
                }
            }
        }

        // Returns true when the file is gone after the call (deleted, or never existed);
        // false when a delete was attempted but failed (e.g. the file is locked), so callers
        // can abort before unregistering a profile whose config is still on disk.
        private static bool TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return true;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"ProfileManager: failed deleting '{path}': {ex.Message}");
                return false;
            }
        }
    }
}
