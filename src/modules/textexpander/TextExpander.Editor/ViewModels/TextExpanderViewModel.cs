// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Utilities;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Storage;

namespace Microsoft.PowerToys.TextExpander.Editor.ViewModels
{
    public sealed partial class TextExpanderViewModel : Observable, IDisposable
    {
        // About as many characters as fit on one line of the snippets file flyout and of the error bar.
        private const int FilePathDisplayLength = 69;

        // The Windows error when no app is set to open a file's type.
        private const int ErrorNoAssociation = 1155;

        // Transient Windows file read errors where releasing the lock may not change the file's size or write time.
        private const int ErrorSharingViolation = 32;
        private const int ErrorLockViolation = 33;
        private const int Win32Facility = unchecked((int)0x80070000);
        private const int FacilityMask = unchecked((int)0xFFFF0000);

        private readonly TextExpanderSettingsUtils _settingsUtils;
        private readonly bool _isElevated;
        private readonly Func<string, string> _getResourceString;
        private readonly string _defaultSnippetsFolder;
        private readonly Func<string, string> _expandEnvironmentVariables;
        private readonly Action<string> _openFile;
        private readonly Action<string, byte[]> _writeNewFile;
        private readonly Action<string, string> _moveFile;
        private readonly Action<string, string, string> _replaceFile;
        private readonly CoalescedFileWatch _snippetFileWatch;
        private readonly CoalescedFileWatch _settingsWatch;

        private TextExpanderSettings _settings = new();
        private TextExpanderVariable[] _variables;
        private SnippetFile _file;
        private string _snippetError;
        private string _settingsReadError;
        private string _snippetSaveReview;
        private string _unavailableFolder;
        private bool _snippetsFileMissing;
        private string _loadedPath;
        private byte[] _loadedBytes;

        // Whether a save writes the loaded file back exactly, so its verified backup can be removed. Worked out at the
        // first save after a load, not at every save, since SavesAsIs reads and writes the whole file.
        private bool? _loadedSavesAsIs;
        private string _searchText = string.Empty;
        private Action<Action> _dispatch;
        private volatile bool _snippetReadPending;
        private bool _hasReadSettings;
        private volatile bool _settingsReadPending;

        public TextExpanderViewModel(TextExpanderSettingsUtils settingsUtils, bool isElevated)
            : this(settingsUtils, isElevated, getResourceString: null)
        {
        }

        internal TextExpanderViewModel(
            TextExpanderSettingsUtils settingsUtils,
            bool isElevated,
            Func<string, string> getResourceString,
            string defaultSnippetsFolder = null,
            Func<string, string> expandEnvironmentVariables = null,
            Func<string, string, Action, Func<bool>, IDisposable> watchFile = null,
            Action<string> openFile = null,
            Action<string, byte[]> writeNewFile = null,
            Action<string, string> moveFile = null,
            Action<string, string, string> replaceFile = null)
        {
            _settingsUtils = settingsUtils ?? throw new ArgumentNullException(nameof(settingsUtils));
            _isElevated = isElevated;
            _getResourceString = getResourceString ?? (key => ResourceLoaderInstance.ResourceLoader.GetString(key));
            _defaultSnippetsFolder = defaultSnippetsFolder ?? Path.Combine(
                Helper.LocalApplicationDataFolder(),
                "Microsoft",
                "PowerToys",
                TextExpanderSettings.ModuleName);
            _expandEnvironmentVariables = expandEnvironmentVariables ?? Environment.ExpandEnvironmentVariables;
            Func<string, string, Action, Func<bool>, IDisposable> watch = watchFile
                ?? ((folder, fileName, changed, needsRetry) => new TextExpanderFileWatcher(folder, fileName, changed, needsRetry));
            _openFile = openFile ?? OpenFileWithDefaultApplication;
            _writeNewFile = writeNewFile ?? WriteNewFile;
            _moveFile = moveFile ?? ((source, destination) => File.Move(source, destination, overwrite: false));
            _replaceFile = replaceFile ?? ((source, destination, backup) => File.Replace(source, destination, backup, ignoreMetadataErrors: true));
            _snippetFileWatch = new CoalescedFileWatch(watch, () => _dispatch, SnippetFilesMayHaveChanged, () => _snippetReadPending);
            _settingsWatch = new CoalescedFileWatch(watch, () => _dispatch, RefreshSettings, () => _settingsReadPending);

            RefreshSettings();
        }

        /// <summary>
        /// Gets where the snippets file is kept, without the count, for the button that opens the snippets file menu: on
        /// this PC (the default location), in OneDrive, or in the folder the file is in, by that folder's name.
        /// </summary>
        public string SnippetFolderLabel
        {
            get
            {
                if (!CanEditSnippets)
                {
                    return _getResourceString("TextExpander_SnippetFile_SummaryElevated");
                }

                if (!_hasReadSettings)
                {
                    return _getResourceString("TextExpander_SnippetCountUnavailable");
                }

                string folder = SnippetsFolderPath;
                return string.Format(
                    CultureInfo.CurrentCulture,
                    _getResourceString("TextExpander_SnippetFile_Summary" + PlaceKey(folder) + "CountUnavailable"),
                    TextExpanderFolderText.FolderName(folder));
            }
        }

        public bool IsElevated => _isElevated;

        public bool CanEditSnippets => !_isElevated;

        /// <summary>Gets a value indicating whether uppercase and lowercase trigger letters are distinct. Settings owns this option.</summary>
        public bool CaseSensitive => _settings.Properties.CaseSensitive;

        /// <summary>
        /// Gets a value indicating whether a trigger waits for a word terminator before firing.
        /// Settings owns this option: on by default, and an explicitly saved false value remains false.
        /// </summary>
        public bool RequireWordBoundary => _settings.Properties.RequireWordBoundary;

        /// <summary>
        /// Gets the snippets file the user chose. Empty uses the file in this PC's own folder, the default location.
        /// </summary>
        public string SnippetsPath => _settings.Properties.SnippetsPath;

        public string SnippetsFolderPath => CanEditSnippets ? Path.GetDirectoryName(SnippetsFilePath) ?? string.Empty : string.Empty;

        /// <summary>
        /// Gets <see cref="SnippetsFilePath"/> on one line, with folders in the middle replaced by "…". The full path stays in
        /// <see cref="SnippetsFilePath"/> for its tooltip and for copying.
        /// </summary>
        public string SnippetsFileDisplayPath => TextExpanderFolderText.TrimMiddle(SnippetsFilePath, FilePathDisplayLength);

        /// <summary>
        /// Gets a value indicating whether the snippets file is inside OneDrive, which picks the sync advice: what to do on
        /// the other PCs when it is, and two numbered steps to get there when it isn't.
        /// </summary>
        public bool IsSnippetsFileInOneDrive => CanEditSnippets && IsInOneDrive(SnippetsFolderPath);

        /// <summary>Gets the sync advice's heading, shown bold.</summary>
        public string SyncHeading => _getResourceString(IsSnippetsFileInOneDrive
            ? "TextExpander_SnippetFile_SyncHeadingOneDrive"
            : "TextExpander_SnippetFile_SyncHeading");

        /// <summary>
        /// Gets the sync advice under <see cref="SyncHeading"/>: two steps, shown as a numbered list, or for a file inside
        /// OneDrive one sentence. Each names a button, which is shown bold.
        /// </summary>
        public IReadOnlyList<TextExpanderSyncStep> SyncSteps => IsSnippetsFileInOneDrive
            ? new[] { SyncStep("TextExpander_SnippetFile_SyncStepOneDrive", "TextExpander_SnippetFile_Use/Content") }
            : new[]
            {
                SyncStep("TextExpander_SnippetFile_SyncStepMove", "TextExpander_SnippetFile_Move/Content"),
                SyncStep("TextExpander_SnippetFile_SyncStepUse", "TextExpander_SnippetFile_Use/Content"),
            };

        /// <summary>
        /// Gets the folder the Save and Open dialogs open in: the snippets file's folder, or null to open in Documents while
        /// the snippets are in this PC's own folder, which is hidden.
        /// </summary>
        public string SnippetsPickerFolder => !CanEditSnippets || IsDefaultFolder(SnippetsFolderPath) ? null : SnippetsFolderPath;

        /// <summary>
        /// Gets a value indicating whether the file at <paramref name="path"/> has a snippet, so moving the snippets onto it
        /// first asks whether to use its snippets or replace them. One with an empty list, one that isn't a snippets file,
        /// or one that can't be read is replaced without asking, after it's backed up. The file in use isn't asked about,
        /// since moving the snippets onto it does nothing.
        /// </summary>
        public bool FileHasSnippets(string path)
        {
            try
            {
                return !IsLoadedFile(path) && SnippetFile.Read(SnippetFile.ReadAllBytesShared(Path.GetFullPath(path))).Snippets.Count > 0;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                return false;
            }
        }

        /// <summary>
        /// Writes the snippets to <paramref name="path"/>, chosen in the Save dialog, and uses that file from now on; the
        /// file they were in is left as it was. A file already at <paramref name="path"/> is backed up beside itself before
        /// it's replaced. For one with snippets (<see cref="FileHasSnippets"/>), <paramref name="choice"/> is the user's
        /// answer: <see cref="TextExpanderFileConflictChoice.UseFile"/> uses its snippets instead and writes nothing,
        /// as <see cref="UseSnippetsFile"/> does. The file in use is left as it is, with no status to show.
        /// </summary>
        /// <returns>null, with <paramref name="status"/> to show, when the snippets moved; otherwise why they didn't.</returns>
        public string MoveSnippetsTo(string path, TextExpanderFileConflictChoice choice, out string status)
        {
            status = null;
            if (IsLoadedFile(path))
            {
                return null;
            }

            if (choice == TextExpanderFileConflictChoice.UseFile)
            {
                return UseSnippetsFile(path, out status);
            }

            if (!CanEditSnippets)
            {
                return ElevatedSnippetAccessDeniedMessage();
            }

            if (_file == null || _loadedBytes == null)
            {
                return SnippetError;
            }

            bool backedUp;
            try
            {
                // What moves is what the list shows, so a change that arrived since it was read is loaded instead.
                byte[] bytes = _loadedBytes;
                byte[] current = SnippetFile.ReadAllBytesShared(_loadedPath);
                if (!current.AsSpan().SequenceEqual(bytes))
                {
                    LoadSnippets(clearSaveReview: true, preloadedPath: _loadedPath, preloadedBytes: current);
                    return _getResourceString("TextExpander_FileChangedBeforeSave");
                }

                string target = Path.GetFullPath(path);
                backedUp = PublishSnippetsFile(target, bytes) != null;
                string error = UseSnippetsPath(target, preloadedBytes: bytes, preloadedFile: _file);
                if (error != null)
                {
                    return error;
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Logger.LogError("Error moving the Text Expander snippets.", ex);
                return ex.Message;
            }

            status = DescribeSnippetsFile("TextExpander_SnippetFile_Saved");
            if (backedUp)
            {
                status += " " + _getResourceString("TextExpander_SnippetFile_ReplacedBackedUp");
            }

            return null;
        }

        /// <summary>
        /// Uses the snippets file at <paramref name="path"/>, chosen in the Open dialog, from now on, and writes nothing.
        /// A file that isn't a valid snippets JSON file is refused.
        /// </summary>
        /// <returns>null, with <paramref name="status"/> to show, when the file is in use; otherwise why it isn't.</returns>
        public string UseSnippetsFile(string path, out string status)
        {
            status = null;
            if (!CanEditSnippets)
            {
                return ElevatedSnippetAccessDeniedMessage();
            }

            if (!_hasReadSettings)
            {
                return SnippetError;
            }

            try
            {
                string target = Path.GetFullPath(path);
                byte[] bytes = SnippetFile.ReadAllBytesShared(target);
                SnippetFile file;
                try
                {
                    file = SnippetFile.Read(bytes);
                }
                catch (SnippetFileFormatException)
                {
                    return string.Format(CultureInfo.CurrentCulture, _getResourceString("TextExpander_SnippetFile_NotSnippets"), Path.GetFileName(target));
                }

                string error = UseSnippetsPath(target, preloadedBytes: bytes, preloadedFile: file);
                if (error != null)
                {
                    return error;
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Logger.LogError("Error opening a Text Expander snippets file.", ex);
                return ex.Message;
            }

            status = HasSnippetError ? null : DescribeSnippetsFile("TextExpander_SnippetFile_Using");
            return null;
        }

        /// <summary>Gets the snippets shown in the page, in file order.</summary>
        public TextExpanderRowCollection Snippets { get; } = new TextExpanderRowCollection();

        /// <summary>Gets the rows the search shows, which the list displays.</summary>
        public TextExpanderRowCollection FilteredSnippets { get; } = new TextExpanderRowCollection();

        public int SnippetRevision { get; private set; }

        /// <summary>
        /// Gets or sets how a file watcher's callback reaches the UI thread. The page sets it while
        /// it's shown, and clears it when it closes.
        /// </summary>
        public Action<Action> Dispatch
        {
            get => _dispatch;
            set
            {
                _dispatch = value;
                WatchSnippetFolder();
            }
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                value ??= string.Empty;
                if (_searchText != value)
                {
                    _searchText = value;
                    OnPropertyChanged(nameof(SearchText));
                    RefreshSnippetFilter();
                }
            }
        }

        public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

        public bool HasNoMatchingSnippets => CanEditSnippets && !HasSnippetError && Snippets.Count > 0 && FilteredSnippets.Count == 0;

        /// <summary>Gets a value indicating whether the snippet file could not be read or written, or settings could not be read.</summary>
        public bool HasSnippetError => CanEditSnippets
            && (!string.IsNullOrEmpty(_snippetError) || !string.IsNullOrEmpty(_settingsReadError));

        /// <summary>Gets a value indicating whether a file error or recovery advice needs to be shown.</summary>
        public bool HasSnippetMessage => HasSnippetError || (CanEditSnippets && _snippetSaveReview != null);

        /// <summary>
        /// Gets a value indicating whether the last read found this PC's own snippets file, read before, missing, and so
        /// left the list as it was until the file is back (see <see cref="IsReadDefaultFileMissing"/>).
        /// </summary>
        public bool IsWaitingForSnippetsFile { get; private set; }

        /// <summary>Gets a value indicating whether a snippet can be added: editing is allowed and the file could be read.</summary>
        public bool CanAddSnippets => CanEditSnippets && !HasSnippetError;

        /// <summary>Gets file errors and any advice about saved recovery copies.</summary>
        public string SnippetError
        {
            get
            {
                if (_isElevated)
                {
                    return ElevatedSnippetAccessDeniedMessage();
                }

                string error = _snippetError ?? _settingsReadError;
                return _snippetSaveReview == null
                    ? error ?? string.Empty
                    : string.IsNullOrEmpty(error) ? _snippetSaveReview : _snippetSaveReview + " " + error;
            }
        }

        /// <summary>
        /// Gets a value indicating whether the error is that the chosen snippets file is missing or can't be reached: moved,
        /// renamed or deleted, or in a folder, on a drive or in OneDrive that isn't available. The page offers Use a
        /// snippets file… then.
        /// </summary>
        public bool IsSnippetsFileUnavailable => HasSnippetError && _unavailableFolder != null;

        /// <summary>
        /// Gets a value indicating whether the error is that the chosen snippets file isn't where it was, so the error bar
        /// shows its path (<see cref="SnippetsFileDisplayPath"/>).
        /// </summary>
        public bool IsSnippetsFileMissing => IsSnippetsFileUnavailable && _snippetsFileMissing;

        /// <summary>Gets the error's title: that a save needs review, or that the snippets can't be found, reached or opened.</summary>
        public string SnippetErrorTitle => _snippetSaveReview != null
            ? _getResourceString("TextExpander_SnippetFile_SaveNeedsReview")
            : !IsSnippetsFileUnavailable
                ? _getResourceString("TextExpander_SnippetError_CantOpen")
                : _snippetsFileMissing
                    ? _getResourceString("TextExpander_SnippetError_CantFind")
                    : string.Format(
                        CultureInfo.CurrentCulture,
                        _getResourceString("TextExpander_SnippetError_CantReach" + PlaceKey(_unavailableFolder)),
                        TextExpanderFolderText.FolderName(_unavailableFolder));

        /// <summary>Gets a value indicating whether there are no snippets to show.</summary>
        public bool HasNoSnippets => CanEditSnippets && Snippets.Count == 0 && !HasSnippetError;

        /// <summary>Gets the resolved snippet file, shown so the user can find it outside the app.</summary>
        public string SnippetsFilePath => _hasReadSettings ? _loadedPath ?? ResolveSnippetsFile() : string.Empty;

        /// <summary>Opens the snippets file in the app Windows uses for JSON files, or in Notepad when no app is set for them.</summary>
        /// <returns>A localized error message, or null when the file was opened.</returns>
        public string OpenSnippetsFile()
        {
            if (!CanEditSnippets)
            {
                return ElevatedSnippetAccessDeniedMessage();
            }

            if (!_hasReadSettings)
            {
                return SnippetError;
            }

            string path = SnippetsFilePath;
            try
            {
                if (!File.Exists(path))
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
        /// Gets the variables the engine can expand, for the Insert variable menu: only those
        /// <c>Variables.ExpandWithPromptRequests</c> implements, each with a sample of what it gives now.
        /// </summary>
        public IReadOnlyList<TextExpanderVariable> Variables => _variables ??=
        [
            new TextExpanderVariable(_getResourceString("TextExpander_Variable_Cursor"), "$|$", hasSample: false),
            new TextExpanderVariable(_getResourceString("TextExpander_Variable_Date"), "{{date}}", hasSample: true),
            new TextExpanderVariable(_getResourceString("TextExpander_Variable_Time"), "{{time}}", hasSample: true),
            new TextExpanderVariable(_getResourceString("TextExpander_Variable_DateTime"), "{{datetime}}", hasSample: true),
            new TextExpanderVariable(_getResourceString("TextExpander_Variable_IsoDate"), "{{isodate}}", hasSample: true),
            new TextExpanderVariable(_getResourceString("TextExpander_Variable_CustomDate"), "{{date:dddd}}", hasSample: true),
            new TextExpanderVariable(_getResourceString("TextExpander_Variable_Clipboard"), "{{clipboard}}", hasSample: false),
            new TextExpanderVariable(_getResourceString("TextExpander_Variable_Prompt"), "{{prompt:Label}}", hasSample: false),
        ];

        /// <summary>
        /// Gets <paramref name="variable"/>'s Insert variable menu text, with what it gives at <paramref name="now"/>.
        /// The page asks each time the menu opens, so the sample is never stale.
        /// </summary>
        public string VariableMenuText(TextExpanderVariable variable, DateTime now)
        {
            ArgumentNullException.ThrowIfNull(variable);
            return variable.HasSample
                ? string.Format(CultureInfo.CurrentCulture, _getResourceString("TextExpander_VariableWithSample"), variable.Name, variable.SampleAt(now))
                : variable.Name;
        }

        /// <summary>
        /// Resolves the snippet file the engine is using, with the rule both share
        /// (<see cref="SnippetPathResolution.FromConfiguredPath"/>); an unset or unusable value means this
        /// module's settings folder, the engine's host default.
        /// </summary>
        private string ResolveSnippetsFile()
            => ResolveSnippetsFileInfo().FilePath;

        private SnippetPathResolution ResolveSnippetsFileInfo()
        {
            if (!CanEditSnippets)
            {
                return new SnippetPathResolution(string.Empty, IsDefault: false);
            }

            return SnippetPathResolution.FromConfiguredPath(_settings.Properties.SnippetsPath, _expandEnvironmentVariables)
                ?? SnippetPathResolution.Default(_defaultSnippetsFolder);
        }

        /// <summary>Reads the snippet file into <see cref="Snippets"/>.</summary>
        public void LoadSnippets() => LoadSnippets(clearSaveReview: true);

        /// <summary>Retries settings and the snippet file when the editor reports a read failure.</summary>
        public void ReloadSnippets()
        {
            if (_settingsReadError is null)
            {
                LoadSnippets();
            }
            else
            {
                RefreshSettings(reloadSnippets: true);
            }
        }

        private void LoadSnippets(bool clearSaveReview, string preloadedPath = null, byte[] preloadedBytes = null, SnippetFile preloadedFile = null)
        {
            if (!_hasReadSettings)
            {
                return;
            }

            if (!CanEditSnippets)
            {
                _snippetReadPending = false;
                IsWaitingForSnippetsFile = false;
                _loadedSavesAsIs = null;
                _snippetSaveReview = null;
                _file = null;
                _loadedPath = null;
                _loadedBytes = null;
                _snippetError = null;
                PublishLoadedRows(Array.Empty<TextExpanderSnippetViewModel>());
                return;
            }

            _snippetReadPending = false;
            IsWaitingForSnippetsFile = preloadedBytes == null && IsReadDefaultFileMissing();
            if (IsWaitingForSnippetsFile)
            {
                // The rows, the snippets they came from and the bytes read stay, so the watcher reads the file again when
                // it's back, and a save writes it. An open snippet dialog isn't disturbed.
                return;
            }

            _loadedSavesAsIs = null;
            if (clearSaveReview)
            {
                _snippetSaveReview = null;
            }

            _snippetError = null;
            var rows = new List<TextExpanderSnippetViewModel>();
            SnippetPathResolution resolution = default;

            try
            {
                resolution = ResolveSnippetsFileInfo();
                string path = resolution.FilePath;
                bool starting = !string.Equals(_loadedPath, path, StringComparison.OrdinalIgnoreCase);
                if (starting)
                {
                    _snippetSaveReview = null;
                }

                // Until it loads, the file being tried is the one the label, path and any error describe.
                _loadedPath = path;

                bool usePreloaded = preloadedBytes != null && string.Equals(preloadedPath, path, StringComparison.OrdinalIgnoreCase);

                // A chosen file is read where it is and never created there: one that's gone is reported, rather than
                // coming back holding the starter for a sync service to copy to the user's other PCs. Only the default
                // location is created, with the starter, and only when the page starts on it; read again, a missing file
                // leaves the list as it is (see IsReadDefaultFileMissing).
                if (!usePreloaded && resolution.IsDefault)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    if (starting)
                    {
                        TextExpanderStarter.TryCreateFile(path);
                    }
                }

                // The bytes are kept to detect changes before and during a save.
                _loadedBytes = usePreloaded ? preloadedBytes : ReadCurrentSnippetBytes(path);
                _file = usePreloaded && preloadedFile != null ? preloadedFile : SnippetFile.Read(_loadedBytes);
                _unavailableFolder = null;
                _snippetsFileMissing = false;

                foreach (SnippetFile.Entry entry in _file.Snippets)
                {
                    rows.Add(new TextExpanderSnippetViewModel(entry.Id, entry.Trigger, entry.Replacement));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                          or System.Security.SecurityException or ArgumentException
                                          or NotSupportedException or PathTooLongException)
            {
                // Say why rather than showing an empty list, which would read as "no snippets" and invite the user to
                // recreate everything on top of a file that still exists. A file that isn't a snippets file stays
                // unloaded, so it's never saved over.
                _file = null;
                _loadedBytes = null;
                ShowFileError(ex, resolution);
                rows.Clear();
            }

            PublishLoadedRows(rows);
        }

        private void PublishLoadedRows(IEnumerable<TextExpanderSnippetViewModel> rows)
        {
            SnippetRevision++;
            Snippets.ReplaceAll(rows);
            RaiseSnippetListChanged();

            // An open draft validates against the newly loaded library as soon as it sees the revision.
            OnPropertyChanged(nameof(SnippetRevision));
            WatchSnippetFolder();
        }

        /// <summary>
        /// Gets a value indicating whether this PC's own snippets file, which the page already read, is missing now. An
        /// editor that saves by deleting the file and renaming a new copy into place leaves it missing for a moment. The
        /// list stays as it is until the file is back: a starter written then would make that rename fail, and the save
        /// would be lost. A file deleted for good comes back when a snippet is saved, or as the starter when the editor or
        /// PowerToys starts again.
        /// </summary>
        private bool IsReadDefaultFileMissing()
        {
            if (_loadedPath == null)
            {
                return false;
            }

            SnippetPathResolution resolution = ResolveSnippetsFileInfo();
            return resolution.IsDefault
                && string.Equals(resolution.FilePath, _loadedPath, StringComparison.OrdinalIgnoreCase)
                && !File.Exists(resolution.FilePath);
        }

        /// <summary>
        /// Brings the rows in line with the snippets in memory after a save, without reading the
        /// file again. A row whose snippet didn't change is kept as it is, so one save changes one
        /// row of the list.
        /// </summary>
        private void SyncRows()
        {
            SnippetRevision++;
            var current = new Dictionary<int, TextExpanderSnippetViewModel>(Snippets.Count);
            foreach (TextExpanderSnippetViewModel row in Snippets)
            {
                current[row.Id] = row;
            }

            var rows = new List<TextExpanderSnippetViewModel>(_file.Snippets.Count);
            foreach (SnippetFile.Entry entry in _file.Snippets)
            {
                rows.Add(current.TryGetValue(entry.Id, out TextExpanderSnippetViewModel row)
                        && string.Equals(row.Trigger, entry.Trigger, StringComparison.Ordinal)
                        && string.Equals(row.Replacement, entry.Replacement, StringComparison.Ordinal)
                    ? row
                    : new TextExpanderSnippetViewModel(entry.Id, entry.Trigger, entry.Replacement));
            }

            Snippets.SyncTo(rows);
            RaiseSnippetListChanged();
            WatchSnippetFolder();
        }

        /// <summary>Watches the snippets file while the page is shown.</summary>
        private void WatchSnippetFolder()
        {
            string file = _dispatch != null && CanEditSnippets && _hasReadSettings
                ? ResolveSnippetsFileInfo().FilePath
                : null;
            _snippetFileWatch.Watch(file);
        }

        private void SnippetFilesMayHaveChanged()
        {
            // Automatic reloads keep a save's recovery advice. Explicit reloads, database changes and successful
            // saves clear it; a sync service writing again immediately after a conflict must not hide the warning.
            SnippetPathResolution resolution = ResolveSnippetsFileInfo();
            string preferred = resolution.FilePath;
            if (!File.Exists(preferred))
            {
                if (_loadedBytes != null
                    || !string.Equals(preferred, _loadedPath, StringComparison.OrdinalIgnoreCase)
                    || !HasSnippetError
                    || _snippetReadPending)
                {
                    LoadSnippets(clearSaveReview: false);
                }

                return;
            }

            if (!string.Equals(preferred, _loadedPath, StringComparison.OrdinalIgnoreCase)
                || _loadedBytes == null)
            {
                LoadSnippets(clearSaveReview: false);
                return;
            }

            byte[] current;
            try
            {
                current = ReadCurrentSnippetBytes(preferred);
            }
            catch (Exception ex) when (IsTransientFileReadError(ex))
            {
                // An editor may still hold the file during a non-atomic save. The existing poller retries the pending
                // byte read even if closing that writer doesn't change the file's size or write time again.
                return;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                LoadSnippets(clearSaveReview: false);
                return;
            }

            if (!current.AsSpan().SequenceEqual(_loadedBytes))
            {
                LoadSnippets(clearSaveReview: false, preloadedPath: preferred, preloadedBytes: current);
            }
            else
            {
                // Back as it was, as after a save that deleted the file and renamed the same text into place.
                IsWaitingForSnippetsFile = false;
            }
        }

        /// <summary>
        /// Adds or updates a snippet and writes the file. Pass null as <paramref name="id"/> to
        /// add. Returns null on success, or the reason it was refused.
        /// </summary>
        public string SaveSnippet(int? id, string trigger, string replacement) => SaveSnippet(id, trigger, replacement, out _);

        /// <summary>
        /// Adds or updates a snippet and writes the file, as above. On success <paramref name="savedId"/> is the snippet's
        /// ID, a new one for a new snippet, which its row in the list has; otherwise it's -1.
        /// </summary>
        public string SaveSnippet(int? id, string trigger, string replacement, out int savedId)
        {
            savedId = -1;
            if (!CanEditSnippets)
            {
                return ElevatedSnippetAccessDeniedMessage();
            }

            trigger ??= string.Empty;
            replacement ??= string.Empty;

            if (_file == null)
            {
                return SnippetFile.IsValidTrigger(trigger, out SnippetProblem problem)
                    ? SnippetError
                    : DescribeProblem(problem);
            }

            SnippetFile previousFile = _file;
            SnippetFile candidate = previousFile.Clone();
            SnippetFile.UpsertResult result = candidate.TryUpsert(id, trigger, replacement, CaseSensitive);
            if (!result.Succeeded)
            {
                if (result.Problem != SnippetProblem.None)
                {
                    return DescribeProblem(result.Problem);
                }

                if (result.NotFound)
                {
                    return _getResourceString("TextExpander_EditorFileChanged");
                }

                return string.Format(
                    CultureInfo.CurrentCulture,
                    _getResourceString("TextExpander_DuplicateTrigger"),
                    result.Duplicate.Trigger);
            }

            _file = candidate;
            string error = WriteEditedFile(previousFile);
            if (error == null)
            {
                savedId = result.SavedId;
            }

            return error;
        }

        public string ValidateSnippet(int? id, string trigger)
            => ValidateSnippetDetail(id, trigger).Message;

        internal (string Message, bool IsTriggerProblem) ValidateSnippetDetail(int? id, string trigger)
        {
            if (!CanEditSnippets)
            {
                return (ElevatedSnippetAccessDeniedMessage(), false);
            }

            if (!SnippetFile.IsValidTrigger(trigger, out SnippetProblem problem))
            {
                return (DescribeProblem(problem), true);
            }

            if (_file == null)
            {
                return (SnippetError, false);
            }

            SnippetFile.Entry clash = _file.FindDuplicate(trigger, ignoringId: id, CaseSensitive);
            if (clash != null)
            {
                return (
                    string.Format(
                        CultureInfo.CurrentCulture,
                        _getResourceString("TextExpander_DuplicateTrigger"),
                        clash.Trigger),
                    true);
            }

            return (null, false);
        }

        private string DescribeProblem(SnippetProblem problem) => _getResourceString(problem switch
        {
            SnippetProblem.EmptyTrigger => "TextExpander_Problem_EmptyTrigger",
            SnippetProblem.TriggerHasLineBreak => "TextExpander_Problem_TriggerHasLineBreak",
            SnippetProblem.TriggerHasOuterSpace => "TextExpander_Problem_TriggerHasOuterSpace",
            SnippetProblem.TriggerHasControlCharacter => "TextExpander_Problem_TriggerHasControlCharacter",
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        });

        private void RefreshSnippetFilter()
        {
            string query = SearchText.Trim();
            var matches = new List<TextExpanderSnippetViewModel>(query.Length == 0 ? Snippets.Count : 0);
            foreach (TextExpanderSnippetViewModel snippet in Snippets)
            {
                if (query.Length == 0
                    || snippet.Trigger.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || snippet.Summary.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(snippet);
                }
            }

            // One notification for the whole change, or one per row when only a row changed.
            FilteredSnippets.SyncTo(matches);

            OnPropertyChanged(nameof(HasSearchText));
            OnPropertyChanged(nameof(HasNoMatchingSnippets));
        }

        /// <summary>
        /// Gets why the row <paramref name="snippet"/> can't be edited, duplicated or deleted, or null. A reload makes new
        /// rows and numbers the snippets again, so a row from before it may have a different snippet's ID now.
        /// </summary>
        public string ValidateRow(TextExpanderSnippetViewModel snippet)
        {
            if (!CanEditSnippets)
            {
                return ElevatedSnippetAccessDeniedMessage();
            }

            return snippet != null && Snippets.Contains(snippet) ? null : _getResourceString("TextExpander_FileChangedBeforeSave");
        }

        /// <summary>Deletes the row <paramref name="snippet"/>'s snippet and writes the file. See <see cref="ValidateRow"/>.</summary>
        public string DeleteSnippet(TextExpanderSnippetViewModel snippet)
        {
            string problem = ValidateRow(snippet);
            if (problem != null)
            {
                return problem;
            }

            if (_file == null)
            {
                return SnippetError;
            }

            SnippetFile previousFile = _file;
            _file = previousFile.Clone();
            if (!_file.Remove(snippet.Id))
            {
                // Nothing went, so the page mustn't say it was deleted.
                _file = previousFile;
                return _getResourceString("TextExpander_FileChangedBeforeSave");
            }

            return WriteEditedFile(previousFile);
        }

        /// <summary>
        /// Suggests a trigger for a copy of the snippet with <paramref name="id"/>, which the editor opens with;
        /// null while elevated or when the snippet is gone. See <see cref="SuggestCopyTrigger"/>.
        /// </summary>
        public string SuggestDuplicateTrigger(int id)
        {
            if (!CanEditSnippets || _file == null)
            {
                return null;
            }

            SnippetFile.Entry source = _file.Snippets.FirstOrDefault(s => s.Id == id);
            return source == null ? null : SuggestCopyTrigger(source.Trigger, _file.Snippets.Select(s => s.Trigger), RequireWordBoundary, CaseSensitive);
        }

        /// <summary>
        /// Gets a numbered copy of <paramref name="trigger"/> that isn't taken and, by the engine's rules in the
        /// current mode, can fire without blocking a longer trigger. The number goes after any leading symbols
        /// (<c>!mysig</c> gives <c>!2mysig</c>, not <c>!mysig2</c>, which typing <c>!mysig</c> would fire first).
        /// Empty when no number up to 999 works.
        /// </summary>
        internal static string SuggestCopyTrigger(string trigger, IEnumerable<string> triggers, bool wordMode, bool caseSensitive = true)
        {
            StringComparison comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var takenSet = new HashSet<string>(triggers, caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            TriggerIndex takenIndex = TriggerIndex.Build(takenSet, caseSensitive);

            int insertAt = 0;
            while (insertAt < trigger.Length && !char.IsLetterOrDigit(trigger[insertAt]))
            {
                insertAt++;
            }

            if (insertAt == trigger.Length)
            {
                // Only symbols, so a number after them would extend the trigger itself.
                insertAt = 0;
            }

            // A copy made here before already has its number in that place.
            int digits = 0;
            while (insertAt + digits < trigger.Length && char.IsAsciiDigit(trigger[insertAt + digits]))
            {
                digits++;
            }

            int first = 2;
            if (digits is > 0 and <= 3 && trigger[insertAt] != '0')
            {
                first = int.Parse(trigger.AsSpan(insertAt, digits), CultureInfo.InvariantCulture) + 1;
            }
            else
            {
                digits = 0;
            }

            string prefix = trigger[..insertAt];
            string rest = trigger[(insertAt + digits)..];

            // Every copy contains the part after the number, so only these can contain a copy.
            List<string> containingRest = takenSet.Where(other => other.Contains(rest, comparison)).ToList();

            // From the next number to 999, then from 2.
            for (int i = 0; i < 998; i++)
            {
                string number = (2 + ((first - 2 + i) % 998)).ToString(CultureInfo.InvariantCulture);
                string candidate = prefix + number + rest;
                if (takenSet.Contains(candidate))
                {
                    continue;
                }

                if (TextExpanderTriggerReach.FindBlocker(candidate, takenIndex, wordMode, out int blockedAt) is not null)
                {
                    if (blockedAt >= prefix.Length + number.Length)
                    {
                        // Another trigger fires inside the part every copy shares.
                        return string.Empty;
                    }

                    continue;
                }

                if (!BlocksAnother(candidate, containingRest, takenIndex, wordMode, comparison))
                {
                    return candidate;
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Gets a value indicating whether adding <paramref name="candidate"/> to <paramref name="taken"/> would make it
        /// fire while one of <paramref name="longer"/> is being typed.
        /// </summary>
        private static bool BlocksAnother(string candidate, List<string> longer, TriggerIndex taken, bool wordMode, StringComparison comparison)
        {
            // An index of the candidate alone, matched alongside the taken ones, so theirs isn't rebuilt for each candidate.
            TriggerIndex added = TriggerIndex.Build(new[] { candidate }, comparison == StringComparison.Ordinal);
            foreach (string other in longer)
            {
                if (other.Length > candidate.Length
                    && other.Contains(candidate, comparison)
                    && TextExpanderTriggerReach.FindBlocker(other, taken, wordMode, out _, added) is { } blocker
                    && string.Equals(blocker.Trigger, candidate, comparison))
                {
                    return true;
                }
            }

            return false;
        }

        private string WriteEditedFile(SnippetFile previousFile)
        {
            SnippetFile editedFile = _file;
            string error = WriteFile();
            if (error != null && ReferenceEquals(_file, editedFile))
            {
                // A failed write must not reserve a new trigger or lose a deleted row in memory.
                // Keep a freshly reloaded file when WriteFile detected an external edit instead.
                _file = previousFile;
            }

            return error;
        }

        private string WriteFile()
        {
            SnippetPathResolution resolution = default;
            try
            {
                resolution = ResolveSnippetsFileInfo();
                string path = _loadedPath ?? resolution.FilePath;
                if (!string.Equals(resolution.FilePath, path, StringComparison.OrdinalIgnoreCase))
                {
                    LoadSnippets();
                    return _getResourceString("TextExpander_FileChangedBeforeSave");
                }

                // A chosen file that's gone isn't written again, since it may have been moved or renamed on another PC.
                // Reloading says so.
                if (!resolution.IsDefault && !File.Exists(path))
                {
                    LoadSnippets();
                    return HasSnippetError ? SnippetError : _getResourceString("TextExpander_FileChangedBeforeSave");
                }

                if (resolution.IsDefault)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                }

                // Someone else changed the file since it was loaded. Rewriting our snapshot would
                // silently throw their edit away, so stop and reload instead.
                if (File.Exists(path))
                {
                    byte[] current = SnippetFile.ReadAllBytesShared(path);
                    if (!current.AsSpan().SequenceEqual(_loadedBytes))
                    {
                        LoadSnippets(clearSaveReview: true, preloadedPath: path, preloadedBytes: current);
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
                        matchesLoaded = SnippetFile.ReadAllBytesShared(backup).AsSpan().SequenceEqual(_loadedBytes);
                    }
                    catch (Exception ex) when (IsFileError(ex))
                    {
                        Logger.LogWarning($"Could not verify the replaced Text Expander snippets in '{backup}': {ex.Message}");
                        return ReportSnippetSaveConflict(path, payload, backup, "TextExpander_SnippetFile_SaveUnverified");
                    }

                    if (!matchesLoaded)
                    {
                        return ReportSnippetSaveConflict(path, payload, backup, "TextExpander_SnippetFile_SaveConflict");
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
                SyncRows();
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                          or System.Security.SecurityException or ArgumentException
                                          or NotSupportedException or PathTooLongException)
            {
                string error = ShowFileError(ex, resolution);
                RaiseSnippetListChanged();
                return error;
            }
        }

        private string ReportSnippetSaveConflict(string path, byte[] payload, string backup, string resourceKey)
        {
            // A third writer may already have replaced our published bytes. Keep our version separately, and never
            // roll the backup onto the active path: that would discard that writer's changes in another race.
            string recovery = path + ".recovery-" + Guid.NewGuid().ToString("N");
            string recoveryPaths = backup;
            string recoveryError = null;
            try
            {
                _writeNewFile(recovery, payload);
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

            LoadSnippets();
            string error = string.Format(CultureInfo.CurrentCulture, _getResourceString(resourceKey), path, recoveryPaths);
            if (recoveryError != null)
            {
                error += " " + recoveryError;
            }

            // Reloading can invalidate the open editor or make its new trigger a duplicate. Keep the recovery advice
            // in the page's error bar too, so that dialog validation cannot replace the only conflict notification.
            _snippetSaveReview = error;
            RaiseSnippetListChanged();
            return error;
        }

        private byte[] ReadCurrentSnippetBytes(string path)
        {
            try
            {
                byte[] bytes = SnippetFile.ReadAllBytesShared(path);
                _snippetReadPending = false;
                return bytes;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                // Only transient sharing/lock/truncation failures need blind retries on an unchanged stamp.
                // Missing or unreachable files are detected by TextExpanderFileWatcher when they arrive.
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
        /// comments or layout of their own for a save to lose.
        /// </summary>
        private static bool SavesAsIs(byte[] bytes)
        {
            try
            {
                return SnippetFile.Read(bytes).ToBytes().AsSpan().SequenceEqual(bytes);
            }
            catch (SnippetFileFormatException)
            {
                return false;
            }
        }

        /// <summary>Gets a value indicating whether <paramref name="path"/> is the snippets file the list was read from.</summary>
        private bool IsLoadedFile(string path)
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

        private string ElevatedSnippetAccessDeniedMessage() => _getResourceString("TextExpander_ElevatedSnippetAccessDenied");

        private static void WriteNewFile(string path, byte[] bytes)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(flushToDisk: true);
        }

        private static string BackupPath(string path)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            return $"{path}.backup-{stamp}-{Guid.NewGuid():N}";
        }

        private static bool IsFileError(Exception ex)
            => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
                or ArgumentException or NotSupportedException or PathTooLongException
                or System.ComponentModel.Win32Exception;

        private static void OpenFileWithDefaultApplication(string path)
            => OpenFile(path, info => Process.Start(info)?.Dispose(), TextExpanderFileAssociation.HasDefaultApp);

        /// <summary>
        /// Opens <paramref name="path"/> through <paramref name="start"/> in the app Windows uses for .json files, or in
        /// Notepad when no app is set for them (<paramref name="hasDefaultApp"/>, given the extension): Windows would ask
        /// which app to use instead. Any other file opens in Notepad, since opening a script or a shortcut in the app for
        /// its type would run it.
        /// </summary>
        internal static void OpenFile(string path, Action<ProcessStartInfo> start, Func<string, bool> hasDefaultApp)
        {
            if (string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase) && hasDefaultApp(".json"))
            {
                try
                {
                    start(new ProcessStartInfo(path) { UseShellExecute = true });
                    return;
                }
                catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == ErrorNoAssociation)
                {
                    // The app for .json files went away since it was looked up, so Notepad opens it.
                }
            }

            var notepad = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe")) { UseShellExecute = false };
            notepad.ArgumentList.Add(path);
            start(notepad);
        }

        /// <summary>Gets a value indicating whether <paramref name="folder"/> is the engine's own folder, the one that's on this PC only.</summary>
        private bool IsDefaultFolder(string folder)
            => string.Equals(
                Path.TrimEndingDirectorySeparator(folder ?? string.Empty),
                Path.TrimEndingDirectorySeparator(_defaultSnippetsFolder),
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Gets a value indicating whether <paramref name="folder"/> is a chosen folder inside OneDrive. Only the path is
        /// compared with the folders OneDrive's environment variables name; no account is looked at.
        /// </summary>
        private bool IsInOneDrive(string folder)
            => !IsDefaultFolder(folder) && TextExpanderFolderText.IsInOneDrive(folder, _expandEnvironmentVariables);

        /// <summary>Gets the part of a resource name that says where <paramref name="folder"/> is: Default (this PC), OneDrive or Custom.</summary>
        private string PlaceKey(string folder)
            => IsDefaultFolder(folder) ? "Default" : IsInOneDrive(folder) ? "OneDrive" : "Custom";

        /// <summary>
        /// Shows why the snippets file in <paramref name="resolution"/> couldn't be read or written, and returns that message.
        /// A chosen file that's missing, or whose folder can't be reached, gets guidance instead of the system's message, and
        /// the page offers Use a snippets file… with it. A folder where the file should be (earlier builds saved one) counts
        /// as missing. One that isn't a snippets file says where its mistake is. This PC's own folder keeps the system's
        /// message.
        /// </summary>
        private string ShowFileError(Exception error, SnippetPathResolution resolution)
        {
            string folder = Path.GetDirectoryName(resolution.FilePath ?? string.Empty) ?? string.Empty;
            bool chosenFile = !resolution.IsDefault && folder.Length > 0;
            _snippetsFileMissing = chosenFile
                && (error is FileNotFoundException || (error is UnauthorizedAccessException && Directory.Exists(resolution.FilePath)));
            bool unreachable = chosenFile && !IsDefaultFolder(folder) && TextExpanderFolderText.IsUnreachable(error);
            _unavailableFolder = _snippetsFileMissing || unreachable ? folder : null;
            _snippetError = _snippetsFileMissing ? _getResourceString("TextExpander_SnippetError_CantFindHelp")
                : unreachable ? _getResourceString("TextExpander_SnippetError_CantReach" + PlaceKey(folder) + "Help")
                : error is SnippetFileFormatException { LineNumber: long line } ? string.Format(CultureInfo.CurrentCulture, _getResourceString("TextExpander_SnippetError_NotJson"), line)
                : error is SnippetFileFormatException ? _getResourceString("TextExpander_SnippetError_NoList")
                : error.Message;
            return _snippetError;
        }

        /// <summary>Formats a status from the resources starting <paramref name="keyPrefix"/>: how many snippets are in use, and where.</summary>
        private string DescribeSnippetsFile(string keyPrefix)
        {
            string folder = SnippetsFolderPath;
            int count = Snippets.Count;
            string key = keyPrefix + PlaceKey(folder);
            return string.Format(CultureInfo.CurrentCulture, _getResourceString(count == 1 ? key + "_One" : key), count, TextExpanderFolderText.FolderName(folder));
        }

        /// <summary>Splits the sentence <paramref name="key"/> around its {0}, where the button named by <paramref name="buttonKey"/> goes.</summary>
        private TextExpanderSyncStep SyncStep(string key, string buttonKey)
        {
            string sentence = _getResourceString(key);
            int button = sentence.IndexOf("{0}", StringComparison.Ordinal);
            return button < 0
                ? new TextExpanderSyncStep(sentence, string.Empty, string.Empty)
                : new TextExpanderSyncStep(sentence[..button], _getResourceString(buttonKey), sentence[(button + 3)..]);
        }

        /// <summary>
        /// Writes <paramref name="bytes"/> to <paramref name="target"/> in one step, through a temporary file beside it, so
        /// nothing reads it half-written. A file already there is backed up beside itself as it's replaced.
        /// </summary>
        /// <returns>The replaced file's backup path, or null when a new file was created.</returns>
        private string PublishSnippetsFile(string target, byte[] bytes)
        {
            string temp = target + ".tmp-" + Guid.NewGuid().ToString("N");
            _writeNewFile(temp, bytes);
            try
            {
                if (File.Exists(target))
                {
                    string backup = BackupPath(target);
                    _replaceFile(temp, target, backup);
                    return backup;
                }

                _moveFile(temp, target);
                return null;
            }
            catch
            {
                if (File.Exists(target))
                {
                    // Only remove the GUID temporary file when the target file still exists.
                    TryDeleteArtifact(temp, "Could not delete the Text Expander temporary file");
                }
                else
                {
                    // A replace that fails part way can leave nothing at the target, so the temporary file may be the
                    // only copy of the edited snippets: it goes into place, or stays where it is.
                    try
                    {
                        _moveFile(temp, target);
                    }
                    catch (Exception ex) when (IsFileError(ex))
                    {
                        Logger.LogWarning($"Kept the Text Expander snippets in '{temp}': {ex.Message}");
                    }
                }

                throw;
            }
        }

        /// <summary>
        /// Saves <paramref name="path"/> as the snippets file setting, then loads it. The setting goes first: the engine
        /// follows it, so the editor never shows a file the engine isn't using.
        /// </summary>
        /// <returns>null when the setting was saved; otherwise what happened to it.</returns>
        private string UseSnippetsPath(string path, byte[] preloadedBytes = null, SnippetFile preloadedFile = null)
        {
            if (string.Equals(path, _loadedPath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(path, _settings.Properties.SnippetsPath, StringComparison.OrdinalIgnoreCase))
            {
                LoadSnippets(clearSaveReview: true, preloadedPath: path, preloadedBytes: preloadedBytes, preloadedFile: preloadedFile);
                return null;
            }

            try
            {
                _settingsUtils.UpdateSnippetsPath(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            {
                Logger.LogError("Error saving the Text Expander snippets file setting.", ex);
                return _getResourceString("TextExpander_SnippetFolder_SettingsSaveFailed");
            }

            _settings.Properties.SnippetsPath = path ?? string.Empty;
            OnPropertyChanged(nameof(SnippetsPath));
            OnPropertyChanged(nameof(SnippetsFolderPath));
            LoadSnippets(clearSaveReview: true, preloadedPath: path, preloadedBytes: preloadedBytes, preloadedFile: preloadedFile);
            return null;
        }

        /// <summary>
        /// Describes every row: what it does, and whether it can ever expand. That depends on the
        /// other triggers and on Wait for space or punctuation, so it is worked out for the
        /// whole list.
        /// </summary>
        private void DescribeSnippets()
        {
            var lastRow = new Dictionary<string, int>(CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            for (int row = 0; row < Snippets.Count; row++)
            {
                lastRow[Snippets[row].Trigger] = row;
            }

            TriggerIndex triggers = TriggerIndex.Build(lastRow.Keys, CaseSensitive);
            DateTime now = DateTime.Now;
            bool wordMode = RequireWordBoundary;
            for (int row = 0; row < Snippets.Count; row++)
            {
                TextExpanderSnippetViewModel snippet = Snippets[row];

                // The engine keeps the last of two rows with the same trigger.
                bool hasLaterDuplicate = lastRow[snippet.Trigger] > row;
                snippet.Description = TextExpanderRowDescriber.Describe(snippet.Trigger, snippet.Replacement, hasLaterDuplicate, triggers, wordMode, now, _getResourceString);
            }
        }

        private void ApplyCaseSensitivityToRows()
        {
            foreach (TextExpanderSnippetViewModel snippet in Snippets)
            {
                snippet.CaseSensitive = CaseSensitive;
                snippet.CaseVariantAutomationName = snippet.ShowsCaseVariants
                    ? string.Format(
                        CultureInfo.CurrentCulture,
                        _getResourceString("TextExpander_Row_CaseInsensitiveAutomation"),
                        snippet.Trigger.ToLowerInvariant(),
                        snippet.Trigger.ToUpperInvariant())
                    : string.Empty;
            }
        }

        private void RaiseSnippetListChanged()
        {
            ApplyCaseSensitivityToRows();
            DescribeSnippets();
            RefreshSnippetFilter();
            OnPropertyChanged(nameof(HasNoSnippets));
            OnPropertyChanged(nameof(HasSnippetError));
            OnPropertyChanged(nameof(HasSnippetMessage));
            OnPropertyChanged(nameof(CanAddSnippets));
            OnPropertyChanged(nameof(SnippetError));
            OnPropertyChanged(nameof(SnippetErrorTitle));
            OnPropertyChanged(nameof(IsSnippetsFileUnavailable));
            OnPropertyChanged(nameof(IsSnippetsFileMissing));
            OnPropertyChanged(nameof(SnippetsFilePath));
            OnPropertyChanged(nameof(SnippetsFolderPath));
            OnPropertyChanged(nameof(SnippetsFileDisplayPath));
            OnPropertyChanged(nameof(SnippetsPickerFolder));
            OnPropertyChanged(nameof(IsSnippetsFileInOneDrive));
            OnPropertyChanged(nameof(SyncHeading));
            OnPropertyChanged(nameof(SyncSteps));
            OnPropertyChanged(nameof(SnippetFolderLabel));
        }

        private static void TryDeleteArtifact(string path, string failurePrefix)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                Logger.LogWarning($"{failurePrefix} '{path}': {ex.Message}");
            }
        }

        public void WatchSettings()
        {
            _settingsWatch.Watch(_settingsUtils.GetSettingsFilePath(TextExpanderSettings.ModuleName), restartIfSamePath: true);

            // Settings may have changed since construction, before the watcher could observe them.
            RefreshSettings();
        }

        public void RefreshSettings() => RefreshSettings(reloadSnippets: false);

        private void RefreshSettings(bool reloadSnippets)
        {
            TextExpanderSettings latest;
            try
            {
                // A failed read must never replace a file with defaults.
                latest = _settingsUtils.GetSettingsOrDefaultReadOnly();
            }
            catch (Exception ex) when (IsSettingsReadError(ex))
            {
                // Releasing a sharing lock does not necessarily change the file stamp. A file that was read but
                // could not be parsed waits for a new file event or an explicit retry.
                _settingsReadPending = ex is IOException;
                bool errorChanged = !string.Equals(_settingsReadError, ex.Message, StringComparison.Ordinal);
                if (errorChanged)
                {
                    Logger.LogError("Could not reload Text Expander editor settings.", ex);
                    _settingsReadError = ex.Message;
                }

                if (reloadSnippets && _hasReadSettings)
                {
                    LoadSnippets();
                }
                else if (errorChanged)
                {
                    RaiseSnippetListChanged();
                }

                return;
            }

            bool firstRead = !_hasReadSettings;
            bool recoveredSettingsRead = _settingsReadError != null;
            _settingsReadError = null;
            _settingsReadPending = false;

            bool folderChanged = !string.Equals(latest.Properties.SnippetsPath, _settings.Properties.SnippetsPath, StringComparison.Ordinal);
            bool caseSensitivityChanged = latest.Properties.CaseSensitive != _settings.Properties.CaseSensitive;
            bool wordBoundaryChanged = latest.Properties.RequireWordBoundary != _settings.Properties.RequireWordBoundary;

            if (!firstRead && !reloadSnippets && !folderChanged && !caseSensitivityChanged && !wordBoundaryChanged)
            {
                _settings = latest;
                if (recoveredSettingsRead)
                {
                    RaiseSnippetListChanged();
                }

                return;
            }

            _settings = latest;
            _hasReadSettings = true;
            if (firstRead || folderChanged || reloadSnippets)
            {
                LoadSnippets();
            }
            else if (recoveredSettingsRead || caseSensitivityChanged || wordBoundaryChanged)
            {
                RaiseSnippetListChanged();
            }

            if (caseSensitivityChanged)
            {
                OnPropertyChanged(nameof(CaseSensitive));
            }

            if (wordBoundaryChanged)
            {
                OnPropertyChanged(nameof(RequireWordBoundary));
            }

            OnPropertyChanged(string.Empty);
        }

        private static bool IsSettingsReadError(Exception error)
            => IsFileError(error) || error is System.Text.Json.JsonException or InvalidOperationException;

        public void Dispose()
        {
            _dispatch = null;
            _snippetFileWatch.Dispose();
            _settingsWatch.Dispose();
        }

        private sealed class CoalescedFileWatch : IDisposable
        {
            private readonly Func<string, string, Action, Func<bool>, IDisposable> _watchFile;
            private readonly Func<Action<Action>> _getDispatch;
            private readonly Action _onChanged;
            private readonly Func<bool> _needsRetry;
            private IDisposable _watch;
            private string _path;
            private long _generation;
            private int _checkQueued;

            public CoalescedFileWatch(
                Func<string, string, Action, Func<bool>, IDisposable> watchFile,
                Func<Action<Action>> getDispatch,
                Action onChanged,
                Func<bool> needsRetry)
            {
                _watchFile = watchFile;
                _getDispatch = getDispatch;
                _onChanged = onChanged;
                _needsRetry = needsRetry;
            }

            public void Watch(string filePath, bool restartIfSamePath = false)
            {
                if (!restartIfSamePath
                    && filePath != null
                    && _watch != null
                    && string.Equals(filePath, _path, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                Stop();
                _path = filePath;
                string folder = string.IsNullOrEmpty(filePath) ? null : Path.GetDirectoryName(filePath);
                if (string.IsNullOrEmpty(folder))
                {
                    return;
                }

                long generation = _generation;
                _watch = _watchFile(
                    folder,
                    Path.GetFileName(filePath),
                    () =>
                    {
                        // One check on the UI thread covers every change reported before it runs, since it reads the file then.
                        if (_getDispatch() is { } dispatch && Interlocked.Exchange(ref _checkQueued, 1) == 0)
                        {
                            dispatch(() =>
                            {
                                try
                                {
                                    if (_watch != null && generation == Volatile.Read(ref _generation))
                                    {
                                        _onChanged();
                                    }
                                }
                                finally
                                {
                                    if (generation == Volatile.Read(ref _generation))
                                    {
                                        Volatile.Write(ref _checkQueued, 0);
                                    }
                                }
                            });
                        }
                    },
                    _needsRetry);
            }

            public void Stop()
            {
                _watch?.Dispose();
                _watch = null;
                _path = null;
                Interlocked.Increment(ref _generation);
                Volatile.Write(ref _checkQueued, 0);
            }

            public void Dispose() => Stop();
        }
    }
}
