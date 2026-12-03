// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security;
using ManagedCommon;
using Microsoft.PowerToys.TextExpander.Editor.ViewModels;
using Microsoft.PowerToys.TextExpander.Storage;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    /// <summary>
    /// Loads, atomically publishes, backs up, moves, and verifies the active Text Expander snippets file
    /// through <see cref="ITextExpanderStorageEnvironment"/>.
    /// </summary>
    internal sealed class SnippetLibraryRepository
    {
        // The Windows error when no app is set to open a file's type.
        private const int ErrorNoAssociation = 1155;

        // Transient Windows file read errors where releasing the lock may not change the file's size or write time.
        private const int ErrorSharingViolation = 32;
        private const int ErrorLockViolation = 33;
        private const int Win32Facility = unchecked((int)0x80070000);
        private const int FacilityMask = unchecked((int)0xFFFF0000);

        private readonly ITextExpanderStorageEnvironment _storageEnvironment;
        private readonly Func<string, string> _getResourceString;
        private readonly Action<string> _openFile;

        private SnippetFile _file;
        private string _snippetError;
        private string _snippetSaveReview;
        private string _unavailableFolder;
        private bool _snippetsFileMissing;
        private string _loadedPath;
        private byte[] _loadedBytes;

        // Whether a save writes the loaded file back exactly, so its verified backup can be removed. Worked out at the
        // first save after a load, not at every save, since SavesAsIs reads and writes the whole file.
        private bool? _loadedSavesAsIs;
        private volatile bool _snippetReadPending;

        public SnippetLibraryRepository(
            ITextExpanderStorageEnvironment storageEnvironment,
            Func<string, string> getResourceString,
            Action<string> openFile = null)
        {
            _storageEnvironment = storageEnvironment ?? throw new ArgumentNullException(nameof(storageEnvironment));
            _getResourceString = getResourceString ?? throw new ArgumentNullException(nameof(getResourceString));
            _openFile = openFile ?? OpenFileWithDefaultApplication;
        }

        public SnippetFile File => _file;

        public string LoadedPath => _loadedPath;

        public byte[] LoadedBytes => _loadedBytes;

        public string SnippetError => _snippetError;

        public string SnippetSaveReview => _snippetSaveReview;

        public string UnavailableFolder => _unavailableFolder;

        public bool SnippetsFileMissing => _snippetsFileMissing;

        public bool IsWaitingForSnippetsFile { get; private set; }

        public bool SnippetReadPending => _snippetReadPending;

        /// <summary>
        /// Gets a value indicating whether <paramref name="bytes"/> are a snippets file: JSON with a "snippets" list, which
        /// may be empty. Anything else, such as notes, isn't.
        /// </summary>
        public static bool LooksLikeSnippets(byte[] bytes)
        {
            try
            {
                SnippetFile.Read(bytes);
                return true;
            }
            catch (SnippetFileFormatException)
            {
                return false;
            }
        }

        public static bool IsFileError(Exception ex)
            => ex is IOException or UnauthorizedAccessException or SecurityException
                or ArgumentException or NotSupportedException or PathTooLongException
                or Win32Exception;

        /// <summary>
        /// Opens <paramref name="path"/> through <paramref name="start"/> in the app Windows uses for .json files, or in
        /// Notepad when no app is set for them (<paramref name="hasDefaultApp"/>, given the extension): Windows would ask
        /// which app to use instead. Any other file opens in Notepad, since opening a script or a shortcut in the app for
        /// its type would run it.
        /// </summary>
        public static void OpenFile(string path, Action<ProcessStartInfo> start, Func<string, bool> hasDefaultApp)
        {
            if (string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase) && hasDefaultApp(".json"))
            {
                try
                {
                    start(new ProcessStartInfo(path) { UseShellExecute = true });
                    return;
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorNoAssociation)
                {
                    // The app for .json files went away since it was looked up, so Notepad opens it.
                }
            }

            var notepad = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe")) { UseShellExecute = false };
            notepad.ArgumentList.Add(path);
            start(notepad);
        }

        public SnippetPathResolution ResolveSnippetsFileInfo(bool canEditSnippets, string configuredSnippetsPath)
        {
            if (!canEditSnippets)
            {
                return new SnippetPathResolution(string.Empty, IsDefault: false);
            }

            try
            {
                if (SnippetPathResolution.FromConfiguredPath(configuredSnippetsPath, _storageEnvironment.ExpandEnvironmentVariables) is { } configured)
                {
                    return configured;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException
                                          or PathTooLongException or IOException
                                          or UnauthorizedAccessException or SecurityException)
            {
                // Fall through to the default; a typo in a path must not leave the page blank.
            }

            return SnippetPathResolution.Default(_storageEnvironment.DefaultSnippetsFolder);
        }

        /// <summary>Gets a value indicating whether <paramref name="folder"/> is the engine's own folder, the one that's on this PC only.</summary>
        public bool IsDefaultFolder(string folder)
            => string.Equals(
                Path.TrimEndingDirectorySeparator(folder ?? string.Empty),
                Path.TrimEndingDirectorySeparator(_storageEnvironment.DefaultSnippetsFolder),
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Gets a value indicating whether <paramref name="folder"/> is a chosen folder inside OneDrive. Only the path is
        /// compared with the folders OneDrive's environment variables name; no account is looked at.
        /// </summary>
        public bool IsInOneDrive(string folder)
            => !IsDefaultFolder(folder) && TextExpanderFolderText.IsInOneDrive(folder, _storageEnvironment.ExpandEnvironmentVariables);

        /// <summary>Gets the part of a resource name that says where <paramref name="folder"/> is: Default (this PC), OneDrive or Custom.</summary>
        public string PlaceKey(string folder)
            => IsDefaultFolder(folder) ? "Default" : IsInOneDrive(folder) ? "OneDrive" : "Custom";

        /// <summary>Gets a value indicating whether <paramref name="path"/> is the snippets file the list was read from.</summary>
        public bool IsLoadedFile(string path)
        {
            try
            {
                return _loadedPath != null && string.Equals(Path.GetFullPath(path), _loadedPath, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                return false;
            }
        }

        /// <summary>
        /// Gets a value indicating whether the file at <paramref name="path"/> has a snippet, so moving the snippets onto it
        /// first asks whether to use its snippets or replace them.
        /// </summary>
        public bool FileHasSnippets(string path)
        {
            try
            {
                return !IsLoadedFile(path) && SnippetFile.Read(_storageEnvironment.ReadAllBytes(Path.GetFullPath(path))).Snippets.Count > 0;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                return false;
            }
        }

        /// <summary>
        /// Reads the active snippets file. Returns <see langword="false"/> when this PC's default file is temporarily
        /// missing after already being read, leaving the current list undisturbed.
        /// </summary>
        public bool Load(bool canEditSnippets, string configuredSnippetsPath, bool clearSaveReview)
        {
            _snippetReadPending = false;
            IsWaitingForSnippetsFile = IsReadDefaultFileMissing(canEditSnippets, configuredSnippetsPath);
            if (IsWaitingForSnippetsFile)
            {
                // The rows, the snippets they came from and the bytes read stay, so the watcher reads the file again when
                // it's back, and a save writes it. An open snippet dialog isn't disturbed.
                return false;
            }

            _loadedSavesAsIs = null;
            if (clearSaveReview)
            {
                _snippetSaveReview = null;
            }

            if (!canEditSnippets)
            {
                _file = null;
                _loadedPath = null;
                _loadedBytes = null;
                _snippetError = null;
                _unavailableFolder = null;
                _snippetsFileMissing = false;
                return true;
            }

            _snippetError = null;
            SnippetPathResolution resolution = default;

            try
            {
                resolution = ResolveSnippetsFileInfo(canEditSnippets, configuredSnippetsPath);
                string path = resolution.FilePath;
                bool starting = !string.Equals(_loadedPath, path, StringComparison.OrdinalIgnoreCase);
                if (starting)
                {
                    _snippetSaveReview = null;
                }

                // Until it loads, the file being tried is the one the label, path and any error describe.
                _loadedPath = path;

                // A chosen file is read where it is and never created there: one that's gone is reported, rather than
                // coming back holding the starter for a sync service to copy to the user's other PCs. Only the default
                // location is created, with the starter, and only when the page starts on it; read again, a missing file
                // leaves the list as it is (see IsReadDefaultFileMissing).
                if (resolution.IsDefault)
                {
                    _storageEnvironment.CreateDirectory(Path.GetDirectoryName(path));
                    if (starting)
                    {
                        TextExpanderStarter.TryCreateFile(path);
                    }
                }

                // The bytes are kept to detect changes before and during a save.
                _loadedBytes = ReadCurrentSnippetBytes(path);
                _file = SnippetFile.Read(_loadedBytes);
                _unavailableFolder = null;
                _snippetsFileMissing = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                          or SecurityException or ArgumentException
                                          or NotSupportedException or PathTooLongException)
            {
                // Say why rather than showing an empty list, which would read as "no snippets" and invite the user to
                // recreate everything on top of a file that still exists. A file that isn't a snippets file stays
                // unloaded, so it's never saved over.
                _file = null;
                _loadedBytes = null;
                ShowFileError(ex, resolution);
            }

            return true;
        }

        /// <summary>
        /// Checks whether the active snippets file changed on disk since it was last read.
        /// Returns <see langword="true"/> when the caller should reload the library.
        /// </summary>
        public bool CheckForExternalChanges(bool canEditSnippets, string configuredSnippetsPath, bool hasSnippetError)
        {
            try
            {
                SnippetPathResolution resolution = ResolveSnippetsFileInfo(canEditSnippets, configuredSnippetsPath);
                string preferred = resolution.FilePath;
                if (!_storageEnvironment.FileExists(preferred))
                {
                    return _loadedBytes != null
                        || !string.Equals(preferred, _loadedPath, StringComparison.OrdinalIgnoreCase)
                        || !hasSnippetError
                        || _snippetReadPending;
                }

                if (!string.Equals(preferred, _loadedPath, StringComparison.OrdinalIgnoreCase)
                    || _loadedBytes == null)
                {
                    return true;
                }

                byte[] current = ReadCurrentSnippetBytes(preferred);
                if (!current.AsSpan().SequenceEqual(_loadedBytes))
                {
                    return true;
                }

                // Back as it was, as after a save that deleted the file and renamed the same text into place.
                IsWaitingForSnippetsFile = false;
                return false;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                // An editor may still hold the file during a non-atomic save. The watcher retries the pending
                // byte read even if closing that writer doesn't change the file's size or write time again.
                return false;
            }
        }

        public string SaveSnippet(
            string configuredSnippetsPath,
            int? id,
            string trigger,
            string replacement,
            bool caseSensitive,
            Action reload,
            Action onSaved,
            Action onErrorStateChanged,
            out int savedId)
        {
            savedId = -1;
            SnippetFile previousFile = _file;
            _file = previousFile.Clone();
            SnippetFile.Entry saved;
            try
            {
                saved = _file.Upsert(id, trigger, replacement, caseSensitive);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // Checked above, so what's left is a snippet that's no longer in the file.
                _file = previousFile;
                return _getResourceString("TextExpander_EditorFileChanged");
            }

            string error = WriteEditedFile(previousFile, configuredSnippetsPath, reload, onSaved, onErrorStateChanged);
            if (error == null)
            {
                savedId = saved.Id;
            }

            return error;
        }

        public string DeleteSnippet(
            string configuredSnippetsPath,
            int id,
            Action reload,
            Action onSaved,
            Action onErrorStateChanged)
        {
            SnippetFile previousFile = _file;
            _file = previousFile.Clone();
            if (!_file.Remove(id))
            {
                // Nothing went, so the page mustn't say it was deleted.
                _file = previousFile;
                return _getResourceString("TextExpander_FileChangedBeforeSave");
            }

            return WriteEditedFile(previousFile, configuredSnippetsPath, reload, onSaved, onErrorStateChanged);
        }

        public string MoveSnippetsTo(
            string configuredSnippetsPath,
            string path,
            Func<string, string> switchSettingsPath,
            Action reload,
            out bool backedUp)
        {
            backedUp = false;
            try
            {
                // What moves is what the list shows, so a change that arrived since it was read is loaded instead.
                byte[] bytes = _loadedBytes;
                SnippetPathResolution currentResolution = ResolveSnippetsFileInfo(canEditSnippets: true, configuredSnippetsPath);
                if (!_storageEnvironment.FileExists(_loadedPath))
                {
                    if (!currentResolution.IsDefault)
                    {
                        reload();
                        return !string.IsNullOrEmpty(_snippetError)
                            ? _snippetError
                            : _getResourceString("TextExpander_FileChangedBeforeSave");
                    }
                }
                else if (!_storageEnvironment.ReadAllBytes(_loadedPath).AsSpan().SequenceEqual(bytes))
                {
                    reload();
                    return _getResourceString("TextExpander_FileChangedBeforeSave");
                }

                string target = Path.GetFullPath(path);
                string backup = PublishSnippetsFile(target, bytes);
                backedUp = backup != null;
                string error = switchSettingsPath(target);
                if (error != null)
                {
                    return backup != null
                        ? string.Format(
                            CultureInfo.CurrentCulture,
                            _getResourceString("TextExpander_SnippetFile_MovedBackedUpButSettingsFailed"),
                            target,
                            backup,
                            error)
                        : string.Format(
                            CultureInfo.CurrentCulture,
                            _getResourceString("TextExpander_SnippetFile_MovedButSettingsFailed"),
                            target,
                            error);
                }

                return null;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Logger.LogError("Error moving the Text Expander snippets.", ex);
                return ex.Message;
            }
        }

        public bool ValidateUsableSnippetsFile(string path, out string target, out UseSnippetsOutcome outcome, out string error)
        {
            target = null;
            try
            {
                target = Path.GetFullPath(path);
                if (!LooksLikeSnippets(_storageEnvironment.ReadAllBytes(target)))
                {
                    outcome = UseSnippetsOutcome.NotSnippetsFile;
                    error = string.Format(CultureInfo.CurrentCulture, _getResourceString("TextExpander_SnippetFile_NotSnippets"), Path.GetFileName(target));
                    return false;
                }

                outcome = UseSnippetsOutcome.Success;
                error = null;
                return true;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Logger.LogError("Error opening a Text Expander snippets file.", ex);
                outcome = UseSnippetsOutcome.Failed;
                error = ex.Message;
                return false;
            }
        }

        public string OpenSnippetsFile(string path)
        {
            try
            {
                if (!_storageEnvironment.FileExists(path))
                {
                    return _getResourceString("TextExpander_SnippetFile_OpenMissing");
                }

                _openFile(path);
                return null;
            }
            catch (Exception ex) when (IsFileError(ex) || ex is InvalidOperationException)
            {
                Logger.LogError($"Could not open the Text Expander snippet file '{path}'.", ex);
            }

            return _getResourceString("TextExpander_SnippetFile_OpenFailed");
        }

        /// <summary>
        /// Writes <paramref name="bytes"/> to <paramref name="target"/> in one step, through a temporary file beside it, so
        /// nothing reads it half-written. A file already there is backed up beside itself as it's replaced.
        /// </summary>
        /// <returns>The replaced file's backup path, or null when a new file was created.</returns>
        private string PublishSnippetsFile(string target, byte[] bytes)
        {
            string temp = target + ".tmp-" + Guid.NewGuid().ToString("N");
            _storageEnvironment.WriteNewFile(temp, bytes);

            string backup = null;
            bool triedReplace = false;
            try
            {
                if (_storageEnvironment.FileExists(target))
                {
                    backup = BackupPath(target);
                    triedReplace = true;
                    _storageEnvironment.ReplaceFile(temp, target, backup);
                    return backup;
                }

                _storageEnvironment.MoveFile(temp, target);
                return null;
            }
            catch
            {
                if (_storageEnvironment.FileExists(target))
                {
                    // Only remove the GUID temporary file when the target file still exists.
                    TryDeleteArtifact(temp, "Could not delete the Text Expander temporary file");
                }
                else if (triedReplace)
                {
                    // A replace that fails part way can leave nothing at the target, so the temporary file may be the
                    // only copy of the edited snippets: move it into place, or keep it where it is if that fails too.
                    try
                    {
                        _storageEnvironment.MoveFile(temp, target);
                        return backup != null && _storageEnvironment.FileExists(backup) ? backup : null;
                    }
                    catch (Exception ex) when (IsFileError(ex))
                    {
                        Logger.LogWarning($"Kept the Text Expander snippets in '{temp}': {ex.Message}");
                    }
                }
                else
                {
                    TryDeleteArtifact(temp, "Could not delete the Text Expander temporary file");
                }

                throw;
            }
        }

        private string WriteEditedFile(
            SnippetFile previousFile,
            string configuredSnippetsPath,
            Action reload,
            Action onSaved,
            Action onErrorStateChanged)
        {
            SnippetFile editedFile = _file;
            string error = WriteFile(configuredSnippetsPath, reload, onSaved, onErrorStateChanged);
            if (error != null && ReferenceEquals(_file, editedFile))
            {
                // A failed write must not reserve a new trigger or lose a deleted row in memory.
                // Keep a freshly reloaded file when WriteFile detected an external edit instead.
                _file = previousFile;
            }

            return error;
        }

        private string WriteFile(
            string configuredSnippetsPath,
            Action reload,
            Action onSaved,
            Action onErrorStateChanged)
        {
            SnippetPathResolution resolution = default;
            try
            {
                resolution = ResolveSnippetsFileInfo(canEditSnippets: true, configuredSnippetsPath);
                string path = _loadedPath ?? resolution.FilePath;
                if (!string.Equals(resolution.FilePath, path, StringComparison.OrdinalIgnoreCase))
                {
                    reload();
                    return _getResourceString("TextExpander_FileChangedBeforeSave");
                }

                // A chosen file that's gone isn't written again, since it may have been moved or renamed on another PC.
                // Reloading says so.
                if (!resolution.IsDefault && !_storageEnvironment.FileExists(path))
                {
                    reload();
                    return !string.IsNullOrEmpty(_snippetError) ? _snippetError : _getResourceString("TextExpander_FileChangedBeforeSave");
                }

                if (resolution.IsDefault)
                {
                    _storageEnvironment.CreateDirectory(Path.GetDirectoryName(path));
                }

                // Refuse to clobber a file we did not load as snippets. A configured path can aim
                // the editor at an existing arbitrary file, so the next save must not overwrite it.
                if (_loadedBytes == null && _storageEnvironment.FileExists(path) && _storageEnvironment.GetFileLength(path) > 0)
                {
                    reload();
                    return _getResourceString("TextExpander_FileAppeared");
                }

                // Someone else changed the file since it was loaded. Rewriting our snapshot would
                // silently throw their edit away, so stop and reload instead.
                if (_loadedBytes != null && _storageEnvironment.FileExists(path))
                {
                    byte[] current = _storageEnvironment.ReadAllBytes(path);
                    if (!current.AsSpan().SequenceEqual(_loadedBytes))
                    {
                        reload();
                        return _getResourceString("TextExpander_FileChangedBeforeSave");
                    }
                }

                // A newer PowerToys may keep what this version would lose, so its file isn't saved over.
                if (_file.Version > SnippetFile.FormatVersion)
                {
                    return _getResourceString("TextExpander_SnippetFile_NewerVersion");
                }

                byte[] payload = _file.ToBytes();

                // Every replace keeps the version it actually displaced: another writer can arrive after the check
                // above. Only a verified copy of the loaded bytes can be discarded after a canonical save.
                _loadedSavesAsIs ??= SavesAsIs(_loadedBytes);
                string backup = PublishSnippetsFile(path, payload);
                if (backup != null)
                {
                    bool matchesLoaded;
                    try
                    {
                        matchesLoaded = _storageEnvironment.ReadAllBytes(backup).AsSpan().SequenceEqual(_loadedBytes);
                    }
                    catch (Exception ex) when (IsFileError(ex))
                    {
                        Logger.LogWarning($"Could not verify the replaced Text Expander snippets in '{backup}': {ex.Message}");
                        return ReportSnippetSaveConflict(path, payload, backup, "TextExpander_SnippetFile_SaveUnverified", reload, onErrorStateChanged);
                    }

                    if (!matchesLoaded)
                    {
                        return ReportSnippetSaveConflict(path, payload, backup, "TextExpander_SnippetFile_SaveConflict", reload, onErrorStateChanged);
                    }

                    // Saving drops comments and a layout of the file's own, so the first save still keeps those.
                    if (_loadedSavesAsIs.Value)
                    {
                        TryDeleteArtifact(backup, "Kept the Text Expander snippets backup");
                    }
                }

                // Remember the published bytes so the watcher ignores our own save and reloads any later external edit.
                _loadedPath = path;
                _loadedBytes = payload;
                _loadedSavesAsIs = true;
                _snippetError = null;
                _snippetSaveReview = null;
                IsWaitingForSnippetsFile = false;
                onSaved();
                return null;
            }
            catch (SnippetFileWriteException ex)
            {
                // Its snippets still load and expand, and nothing was written; the text has to be fixed by hand.
                Logger.LogError("Text Expander can't save the snippets file as it is.", ex);
                return _getResourceString("TextExpander_SnippetFile_CantSaveText");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                          or SecurityException or ArgumentException
                                          or NotSupportedException or PathTooLongException)
            {
                string error = ShowFileError(ex, resolution);
                onErrorStateChanged();
                return error;
            }
        }

        private string ReportSnippetSaveConflict(
            string path,
            byte[] payload,
            string backup,
            string resourceKey,
            Action reload,
            Action onErrorStateChanged)
        {
            // A third writer may already have replaced our published bytes. Keep our version separately, and never
            // roll the backup onto the active path: that would discard that writer's changes in another race.
            string recovery = path + ".recovery-" + Guid.NewGuid().ToString("N");
            string recoveryPaths = backup;
            string recoveryError = null;
            try
            {
                _storageEnvironment.WriteNewFile(recovery, payload);
                recoveryPaths += "; " + recovery;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Logger.LogWarning($"Could not keep the edited Text Expander snippets in '{recovery}': {ex.Message}");
                recoveryError = string.Format(
                    CultureInfo.CurrentCulture,
                    _getResourceString("TextExpander_SnippetFile_SaveRecoveryFailed"),
                    recovery,
                    ex.Message);
            }

            reload();
            string error = string.Format(CultureInfo.CurrentCulture, _getResourceString(resourceKey), path, recoveryPaths);
            if (recoveryError != null)
            {
                error += " " + recoveryError;
            }

            // Reloading can invalidate the open editor or make its new trigger a duplicate. Keep the recovery advice
            // in the page's error bar too, so that dialog validation cannot replace the only conflict notification.
            _snippetSaveReview = error;
            onErrorStateChanged();
            return error;
        }

        /// <summary>
        /// Gets a value indicating whether this PC's own snippets file, which the page already read, is missing now. An
        /// editor that saves by deleting the file and renaming a new copy into place leaves it missing for a moment. The
        /// list stays as it is until the file is back: a starter written then would make that rename fail, and the save
        /// would be lost. A file deleted for good comes back when a snippet is saved, or as the starter when the editor or
        /// PowerToys starts again.
        /// </summary>
        private bool IsReadDefaultFileMissing(bool canEditSnippets, string configuredSnippetsPath)
        {
            if (!canEditSnippets || _loadedPath == null)
            {
                return false;
            }

            try
            {
                SnippetPathResolution resolution = ResolveSnippetsFileInfo(canEditSnippets, configuredSnippetsPath);
                return resolution.IsDefault
                    && string.Equals(resolution.FilePath, _loadedPath, StringComparison.OrdinalIgnoreCase)
                    && !_storageEnvironment.FileExists(resolution.FilePath);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                return false;
            }
        }

        private byte[] ReadCurrentSnippetBytes(string path)
        {
            try
            {
                byte[] bytes = _storageEnvironment.ReadAllBytes(path);
                _snippetReadPending = false;
                return bytes;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                // Only transient sharing/lock/truncation failures need blind retries on an unchanged stamp.
                // Missing or unreachable files are detected by the file watcher when they arrive.
                _snippetReadPending = IsTransientFileReadError(ex);
                throw;
            }
        }

        private static bool IsTransientFileReadError(Exception ex)
        {
            if (ex is EndOfStreamException)
            {
                return true;
            }

            if (ex is not IOException || (ex.HResult & FacilityMask) != Win32Facility)
            {
                return false;
            }

            return (ex.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation;
        }

        /// <summary>
        /// Gets a value indicating whether saving <paramref name="bytes"/> unchanged writes them back exactly, so they have no
        /// comments or layout of their own for a save to lose. An empty file (null) has nothing to lose; one with text that
        /// can't be written back, left in a snippet the save removes, has.
        /// </summary>
        private static bool SavesAsIs(byte[] bytes)
        {
            try
            {
                return bytes == null || SnippetFile.Read(bytes).ToBytes().AsSpan().SequenceEqual(bytes);
            }
            catch (Exception ex) when (ex is SnippetFileFormatException or SnippetFileWriteException)
            {
                return false;
            }
        }

        private static string BackupPath(string path)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            return $"{path}.backup-{stamp}-{Guid.NewGuid():N}";
        }

        private static void OpenFileWithDefaultApplication(string path)
            => OpenFile(path, info => Process.Start(info)?.Dispose(), TextExpanderFileAssociation.HasDefaultApp);

        private string ShowFileError(Exception error, SnippetPathResolution resolution)
        {
            string folder = Path.GetDirectoryName(resolution.FilePath ?? string.Empty) ?? string.Empty;
            bool chosenFile = !resolution.IsDefault && folder.Length > 0;
            _snippetsFileMissing = chosenFile
                && (error is FileNotFoundException || (error is UnauthorizedAccessException && _storageEnvironment.DirectoryExists(resolution.FilePath)));
            bool unreachable = chosenFile && !IsDefaultFolder(folder) && TextExpanderFolderText.IsUnreachable(error);
            _unavailableFolder = _snippetsFileMissing || unreachable ? folder : null;
            _snippetError = _snippetsFileMissing ? _getResourceString("TextExpander_SnippetError_CantFindHelp")
                : unreachable ? _getResourceString("TextExpander_SnippetError_CantReach" + PlaceKey(folder) + "Help")
                : error is SnippetFileFormatException { LineNumber: long line } ? string.Format(CultureInfo.CurrentCulture, _getResourceString("TextExpander_SnippetError_NotJson"), line)
                : error is SnippetFileFormatException ? _getResourceString("TextExpander_SnippetError_NoList")
                : error.Message;
            return _snippetError;
        }

        private void TryDeleteArtifact(string path, string failurePrefix)
        {
            try
            {
                if (_storageEnvironment.FileExists(path))
                {
                    _storageEnvironment.DeleteFile(path);
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Logger.LogWarning($"{failurePrefix} '{path}': {ex.Message}");
            }
        }
    }
}
