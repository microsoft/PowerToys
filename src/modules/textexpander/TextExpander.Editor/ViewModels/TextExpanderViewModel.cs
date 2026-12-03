// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;

namespace Microsoft.PowerToys.TextExpander.Editor.ViewModels
{
    public sealed partial class TextExpanderViewModel : Observable, IDisposable
    {
        // About as many characters as fit on one line of the snippets file flyout and of the error bar.
        private const int FilePathDisplayLength = 69;

        private readonly TextExpanderSettingsUtils _settingsUtils;
        private readonly bool _isElevated;
        private readonly Func<string, string> _getResourceString;
        private readonly ITextExpanderStorageEnvironment _storageEnvironment;
        private readonly SnippetLibraryRepository _repository;
        private readonly WatchDispatchGate _snippetWatchGate = new();
        private readonly WatchDispatchGate _settingsWatchGate = new();

        private TextExpanderSettings _settings = new();
        private TextExpanderVariable[] _variables;
        private string _settingsReadError;
        private string _searchText = string.Empty;
        private Func<Action, bool> _dispatch;
        private IDisposable _snippetFileWatch;
        private string _snippetFileWatchPath;
        private IDisposable _settingsWatch;
        private bool _hasReadSettings;
        private volatile bool _settingsReadPending;

        private enum PersistedFolderSettingStatus
        {
            Previous,
            New,
            Other,
            Unreadable,
        }

        private readonly record struct PersistedFolderSetting(
            PersistedFolderSettingStatus Status,
            string SnippetsPath,
            Exception Error);

        public TextExpanderViewModel(
            TextExpanderSettingsUtils settingsUtils,
            bool isElevated,
            Func<string, string> getResourceString = null,
            ITextExpanderStorageEnvironment storageEnvironment = null,
            Action<string> openFile = null)
        {
            _settingsUtils = settingsUtils ?? throw new ArgumentNullException(nameof(settingsUtils));
            _isElevated = isElevated;
            _getResourceString = getResourceString ?? (key => ResourceLoaderInstance.ResourceLoader.GetString(key));
            _storageEnvironment = storageEnvironment ?? new TextExpanderStorageEnvironment();
            _repository = new SnippetLibraryRepository(_storageEnvironment, _getResourceString, openFile);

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
                    return _getResourceString("TextExpander_SnippetFolder_Unavailable");
                }

                string folder = SnippetsFolderPath;
                return string.Format(
                    CultureInfo.CurrentCulture,
                    _getResourceString("TextExpander_SnippetFile_Summary" + _repository.PlaceKey(folder) + "CountUnavailable"),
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
        public string SnippetsPath => _settings.Properties.SnippetsPath ?? string.Empty;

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
        public bool IsSnippetsFileInOneDrive => CanEditSnippets && _repository.IsInOneDrive(SnippetsFolderPath);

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
        public string SnippetsPickerFolder => !CanEditSnippets || _repository.IsDefaultFolder(SnippetsFolderPath) ? null : SnippetsFolderPath;

        /// <summary>Gets the snippets shown in the page, in file order.</summary>
        public TextExpanderRowCollection Snippets { get; } = new TextExpanderRowCollection();

        /// <summary>Gets the rows the search shows, which the list displays.</summary>
        public TextExpanderRowCollection FilteredSnippets { get; } = new TextExpanderRowCollection();

        public int SnippetRevision { get; private set; }

        /// <summary>
        /// Gets or sets how a file watcher's callback reaches the UI thread, returning whether the callback was queued.
        /// The page sets it while it's shown, and clears it when it closes.
        /// </summary>
        public Func<Action, bool> Dispatch
        {
            get => Volatile.Read(ref _dispatch);
            set
            {
                Volatile.Write(ref _dispatch, value);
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
            && (!string.IsNullOrEmpty(_repository.SnippetError) || !string.IsNullOrEmpty(_settingsReadError));

        /// <summary>Gets a value indicating whether a file error or recovery advice needs to be shown.</summary>
        public bool HasSnippetMessage => HasSnippetError || (CanEditSnippets && _repository.SnippetSaveReview != null);

        /// <summary>
        /// Gets a value indicating whether the last read found this PC's own snippets file, read before, missing, and so
        /// left the list as it was until the file is back.
        /// </summary>
        public bool IsWaitingForSnippetsFile => _repository.IsWaitingForSnippetsFile;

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

                string error = _repository.SnippetError ?? _settingsReadError;
                return _repository.SnippetSaveReview == null
                    ? error ?? string.Empty
                    : string.IsNullOrEmpty(error) ? _repository.SnippetSaveReview : _repository.SnippetSaveReview + " " + error;
            }
        }

        /// <summary>
        /// Gets a value indicating whether the error is that the chosen snippets file is missing or can't be reached: moved,
        /// renamed or deleted, or in a folder, on a drive or in OneDrive that isn't available. The page offers Use a
        /// snippets file… then.
        /// </summary>
        public bool IsSnippetsFileUnavailable => HasSnippetError && _repository.UnavailableFolder != null;

        /// <summary>
        /// Gets a value indicating whether the error is that the chosen snippets file isn't where it was, so the error bar
        /// shows its path (<see cref="SnippetsFileDisplayPath"/>).
        /// </summary>
        public bool IsSnippetsFileMissing => IsSnippetsFileUnavailable && _repository.SnippetsFileMissing;

        /// <summary>Gets the error's title: that a save needs review, or that the snippets can't be found, reached or opened.</summary>
        public string SnippetErrorTitle => _repository.SnippetSaveReview != null
            ? _getResourceString("TextExpander_SnippetFile_SaveNeedsReview")
            : !IsSnippetsFileUnavailable
                ? _getResourceString("TextExpander_SnippetError_CantOpen")
                : _repository.SnippetsFileMissing
                    ? _getResourceString("TextExpander_SnippetError_CantFind")
                    : string.Format(
                        CultureInfo.CurrentCulture,
                        _getResourceString("TextExpander_SnippetError_CantReach" + _repository.PlaceKey(_repository.UnavailableFolder)),
                        TextExpanderFolderText.FolderName(_repository.UnavailableFolder));

        /// <summary>Gets a value indicating whether there are no snippets to show.</summary>
        public bool HasNoSnippets => CanEditSnippets && Snippets.Count == 0 && !HasSnippetError;

        /// <summary>Gets the resolved snippet file, shown so the user can find it outside the app.</summary>
        public string SnippetsFilePath => _hasReadSettings ? _repository.LoadedPath ?? ResolveSnippetsFile() : string.Empty;

        /// <summary>
        /// Gets the variables the engine can expand, for the Insert variable menu: only those
        /// <c>Variables.Expand</c> implements, each with a sample of what it gives now.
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
        /// Gets a value indicating whether the file at <paramref name="path"/> has a snippet, so moving the snippets onto it
        /// first asks whether to use its snippets or replace them. One with an empty list, one that isn't a snippets file,
        /// or one that can't be read is replaced without asking, after it's backed up. The file in use isn't asked about,
        /// since moving the snippets onto it does nothing.
        /// </summary>
        public bool FileHasSnippets(string path) => _repository.FileHasSnippets(path);

        /// <summary>
        /// Writes the snippets to <paramref name="path"/>, chosen in the Save dialog, and uses that file from now on; the
        /// file they were in is left as it was. A file already at <paramref name="path"/> is backed up beside itself before
        /// it's replaced. For one with snippets (<see cref="FileHasSnippets"/>), <paramref name="choice"/> is the user's
        /// answer: <see cref="TextExpanderFileConflictChoice.UseFile"/> uses its snippets instead and writes nothing,
        /// as <see cref="UseSnippetsFile(string)"/> does. The file in use is left as it is, with no status to show.
        /// </summary>
        /// <returns>null, with <paramref name="status"/> to show, when the snippets moved; otherwise why they didn't.</returns>
        public string MoveSnippetsTo(string path, TextExpanderFileConflictChoice choice, out string status)
        {
            status = null;
            if (_repository.IsLoadedFile(path))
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

            if (_repository.File == null || _repository.LoadedBytes == null)
            {
                return SnippetError;
            }

            string error = _repository.MoveSnippetsTo(
                SnippetsPath,
                path,
                UseSnippetsPath,
                reload: () => LoadSnippets(clearSaveReview: true),
                out bool backedUp);
            if (error != null)
            {
                return error;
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
        /// A file that isn't a snippets file (<see cref="LooksLikeSnippets"/>) is refused.
        /// </summary>
        public UseSnippetsResult UseSnippetsFile(string path)
        {
            if (!CanEditSnippets)
            {
                return new UseSnippetsResult(UseSnippetsOutcome.Failed, null, ElevatedSnippetAccessDeniedMessage());
            }

            if (!_hasReadSettings)
            {
                return new UseSnippetsResult(UseSnippetsOutcome.Failed, null, SnippetError);
            }

            if (!_repository.ValidateUsableSnippetsFile(path, out string target, out UseSnippetsOutcome outcome, out string validationError))
            {
                return new UseSnippetsResult(outcome, null, validationError);
            }

            string error = UseSnippetsPath(target);
            if (error != null)
            {
                return new UseSnippetsResult(UseSnippetsOutcome.Failed, null, error);
            }

            string status = HasSnippetError ? null : DescribeSnippetsFile("TextExpander_SnippetFile_Using");
            return new UseSnippetsResult(UseSnippetsOutcome.Success, status, null);
        }

        /// <summary>
        /// Uses the snippets file at <paramref name="path"/>, chosen in the Open dialog, from now on, and writes nothing.
        /// A file that isn't a snippets file (<see cref="LooksLikeSnippets"/>) is refused.
        /// </summary>
        /// <returns>null, with <paramref name="status"/> to show, when the file is in use; otherwise why it isn't.</returns>
        public string UseSnippetsFile(string path, out string status)
        {
            UseSnippetsResult result = UseSnippetsFile(path);
            status = result.Status;
            return result.Error;
        }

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

            return _repository.OpenSnippetsFile(SnippetsFilePath);
        }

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

            string problem = ValidateSnippet(id, trigger);
            if (problem != null)
            {
                return problem;
            }

            return _repository.SaveSnippet(
                SnippetsPath,
                id,
                trigger,
                replacement,
                CaseSensitive,
                reload: () => LoadSnippets(clearSaveReview: true),
                onSaved: SyncRows,
                onErrorStateChanged: RaiseSnippetListChanged,
                out savedId);
        }

        public string ValidateSnippet(int? id, string trigger)
        {
            if (!CanEditSnippets)
            {
                return ElevatedSnippetAccessDeniedMessage();
            }

            return SnippetTriggerValidator.ValidateSnippet(_repository.File, id, trigger, CaseSensitive, _getResourceString, SnippetError);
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

            if (_repository.File == null)
            {
                return SnippetError;
            }

            return _repository.DeleteSnippet(
                SnippetsPath,
                snippet.Id,
                reload: () => LoadSnippets(clearSaveReview: true),
                onSaved: SyncRows,
                onErrorStateChanged: RaiseSnippetListChanged);
        }

        /// <summary>
        /// Suggests a trigger for a copy of the snippet with <paramref name="id"/>, which the editor opens with;
        /// null while elevated or when the snippet is gone. See <see cref="SuggestCopyTrigger"/>.
        /// </summary>
        public string SuggestDuplicateTrigger(int id)
            => !CanEditSnippets ? null : SnippetTriggerValidator.SuggestDuplicateTrigger(_repository.File, id, RequireWordBoundary, CaseSensitive);

        public void WatchSettings()
        {
            string path = _settingsUtils.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            _settingsWatch?.Dispose();
            long generation = _settingsWatchGate.Reset();
            _settingsWatch = _storageEnvironment.WatchForFiles(
                Path.GetDirectoryName(path),
                new[] { Path.GetFileName(path) },
                () => _settingsWatchGate.Queue(
                    Volatile.Read(ref _dispatch),
                    generation,
                    () =>
                    {
                        if (_settingsWatch != null && generation == _settingsWatchGate.CurrentGeneration)
                        {
                            RefreshSettings();
                        }
                    }),
                needsRetry: () => _settingsReadPending);

            // Settings may have changed since construction, before the watcher could observe them.
            RefreshSettings();
        }

        public void RefreshSettings() => RefreshSettings(reloadSnippets: false);

        public void Dispose()
        {
            Dispatch = null;
            _settingsWatch?.Dispose();
            _settingsWatch = null;
            _settingsWatchGate.Reset();
            GC.SuppressFinalize(this);
        }

        internal static bool LooksLikeSnippets(byte[] bytes)
            => SnippetLibraryRepository.LooksLikeSnippets(bytes);

        internal static string SuggestCopyTrigger(string trigger, IEnumerable<string> triggers, bool wordMode, bool caseSensitive = true)
            => SnippetTriggerValidator.SuggestCopyTrigger(trigger, triggers, wordMode, caseSensitive);

        internal static void OpenFile(string path, Action<ProcessStartInfo> start, Func<string, bool> hasDefaultApp)
            => SnippetLibraryRepository.OpenFile(path, start, hasDefaultApp);

        internal void SnippetFilesMayHaveChanged()
            => SnippetFilesMayHaveChanged(_snippetWatchGate.CurrentGeneration);

        private string ResolveSnippetsFile()
            => _repository.ResolveSnippetsFileInfo(CanEditSnippets, SnippetsPath).FilePath;

        private void LoadSnippets(bool clearSaveReview)
        {
            if (!_hasReadSettings)
            {
                return;
            }

            if (!_repository.Load(CanEditSnippets, SnippetsPath, clearSaveReview))
            {
                return;
            }

            if (_repository.SnippetReadPending)
            {
                (_snippetFileWatch as IFileWatchRetryHandle)?.RequestRetry();
            }

            var rows = new List<TextExpanderSnippetViewModel>();
            if (_repository.File != null)
            {
                foreach (SnippetFile.Entry entry in _repository.File.Snippets)
                {
                    rows.Add(new TextExpanderSnippetViewModel(entry.Id, entry.Trigger, entry.Replacement));
                }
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

            var rows = new List<TextExpanderSnippetViewModel>(_repository.File.Snippets.Count);
            foreach (SnippetFile.Entry entry in _repository.File.Snippets)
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
            string file = null;
            if (Volatile.Read(ref _dispatch) != null && CanEditSnippets && _hasReadSettings)
            {
                try
                {
                    file = ResolveSnippetsFile();
                }
                catch (Exception ex) when (SnippetLibraryRepository.IsFileError(ex))
                {
                    file = null;
                }
            }

            if (file != null && _snippetFileWatch != null && string.Equals(file, _snippetFileWatchPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _snippetFileWatch?.Dispose();
            _snippetFileWatch = null;
            _snippetFileWatchPath = file;
            long generation = _snippetWatchGate.Reset();
            string folder = string.IsNullOrEmpty(file) ? null : Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(folder))
            {
                _snippetFileWatch = _storageEnvironment.WatchForFiles(
                    folder,
                    new[] { Path.GetFileName(file) },
                    () => _snippetWatchGate.Queue(
                        Volatile.Read(ref _dispatch),
                        generation,
                        () => SnippetFilesMayHaveChanged(generation)),
                    needsRetry: () => _repository.SnippetReadPending);
            }
        }

        private void SnippetFilesMayHaveChanged(long generation)
        {
            if (_snippetFileWatch == null || generation != _snippetWatchGate.CurrentGeneration)
            {
                return;
            }

            // Automatic reloads keep a save's recovery advice. Explicit reloads, database changes and successful
            // saves clear it; a sync service writing again immediately after a conflict must not hide the warning.
            if (_repository.CheckForExternalChanges(CanEditSnippets, SnippetsPath, HasSnippetError))
            {
                LoadSnippets(clearSaveReview: false);
            }
            else if (_repository.SnippetReadPending)
            {
                (_snippetFileWatch as IFileWatchRetryHandle)?.RequestRetry();
            }
        }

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

        private string ElevatedSnippetAccessDeniedMessage() => _getResourceString("TextExpander_ElevatedSnippetAccessDenied");

        private PersistedFolderSetting InspectPersistedFolderSetting(
            string previousSnippetsPath,
            string newSnippetsPath)
        {
            try
            {
                TextExpanderSettings persisted = _settingsUtils.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(
                    TextExpanderSettings.ModuleName);
                string persistedPath = persisted?.Properties?.SnippetsPath ?? string.Empty;
                if (string.Equals(persistedPath, newSnippetsPath, StringComparison.OrdinalIgnoreCase))
                {
                    return new PersistedFolderSetting(
                        PersistedFolderSettingStatus.New,
                        persistedPath,
                        Error: null);
                }

                if (string.Equals(persistedPath, previousSnippetsPath, StringComparison.OrdinalIgnoreCase))
                {
                    return new PersistedFolderSetting(
                        PersistedFolderSettingStatus.Previous,
                        persistedPath,
                        Error: null);
                }

                return new PersistedFolderSetting(
                    PersistedFolderSettingStatus.Other,
                    persistedPath,
                    Error: null);
            }
            catch (Exception ex) when (SnippetLibraryRepository.IsFileError(ex) || ex is InvalidOperationException or JsonException)
            {
                Logger.LogWarning($"Could not verify the persisted Text Expander snippet folder after a settings save failure: {ex.Message}");
                return new PersistedFolderSetting(
                    PersistedFolderSettingStatus.Unreadable,
                    SnippetsPath: string.Empty,
                    Error: ex);
            }
        }

        private string FormatSettingsPublicationRecovery(string resourceKey)
        {
            string settingsPath = _settingsUtils.GetSettingsFilePath(TextExpanderSettings.ModuleName);
            return string.Format(
                CultureInfo.CurrentCulture,
                _getResourceString(resourceKey),
                settingsPath);
        }

        private void AdoptPersistedFolderSetting(string snippetsPath)
        {
            _settings.Properties.SnippetsPath = snippetsPath ?? string.Empty;
            OnPropertyChanged(nameof(SnippetsPath));
            OnPropertyChanged(nameof(SnippetsFolderPath));
            LoadSnippets();
        }

        /// <summary>Formats a status from the resources starting <paramref name="keyPrefix"/>: how many snippets are in use, and where.</summary>
        private string DescribeSnippetsFile(string keyPrefix)
        {
            string folder = SnippetsFolderPath;
            int count = Snippets.Count;
            string key = keyPrefix + _repository.PlaceKey(folder);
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
        /// Saves <paramref name="path"/> as the snippets file setting, then loads it. The setting goes first: the engine
        /// follows it, so the editor never shows a file the engine isn't using.
        /// </summary>
        /// <returns>null when the setting was saved; otherwise what happened to it.</returns>
        private string UseSnippetsPath(string path)
        {
            string previous = SnippetsPath;
            string configuredPath = SnippetPathResolution.EncodePickedPath(path);
            if (string.Equals(path, _repository.LoadedPath, StringComparison.OrdinalIgnoreCase)
                && (configuredPath == path || string.Equals(configuredPath, previous, StringComparison.OrdinalIgnoreCase)))
            {
                LoadSnippets();
                return null;
            }

            // A picker selection can name the file already in use through a manual path template. Save the literal
            // selection even then, so a change to an environment variable won't change what the picker chose.
            try
            {
                _settingsUtils.UpdateSnippetsPath(configuredPath);
            }
            catch (Exception ex)
            {
                Logger.LogError("Error saving the Text Expander snippets file setting.", ex);
                PersistedFolderSetting persisted = InspectPersistedFolderSetting(previous, configuredPath);
                if (persisted.Status == PersistedFolderSettingStatus.New)
                {
                    AdoptPersistedFolderSetting(configuredPath);
                    return FormatSettingsPublicationRecovery("TextExpander_SnippetFolder_SettingsCommittedAfterError");
                }

                if (persisted.Status == PersistedFolderSettingStatus.Previous)
                {
                    return _getResourceString("TextExpander_SnippetFolder_SettingsSaveFailed");
                }

                if (persisted.Status == PersistedFolderSettingStatus.Other)
                {
                    AdoptPersistedFolderSetting(persisted.SnippetsPath);
                }

                return FormatSettingsPublicationRecovery("TextExpander_SnippetFolder_SettingsStateUncertain");
            }

            AdoptPersistedFolderSetting(configuredPath);
            return null;
        }

        /// <summary>
        /// Describes every row: what it does, and whether it can ever expand. That depends on the
        /// other triggers and on Wait for space or punctuation, so it is worked out for the
        /// whole list.
        /// </summary>
        private void DescribeSnippets()
        {
            var triggers = new TextExpanderTriggerSet(caseSensitive: CaseSensitive);
            var lastRow = new Dictionary<string, int>(CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            for (int row = 0; row < Snippets.Count; row++)
            {
                triggers.Add(Snippets[row].Trigger);
                lastRow[Snippets[row].Trigger] = row;
            }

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

        private void RefreshSettings(bool reloadSnippets)
        {
            TextExpanderSettings latest;
            try
            {
                // A failed read must never replace a file with defaults.
                latest = _settingsUtils.GetSettingsOrDefaultReadOnly<TextExpanderSettings>(TextExpanderSettings.ModuleName);
            }
            catch (Exception ex) when (IsSettingsReadError(ex))
            {
                // Releasing a sharing lock does not necessarily change the file stamp. A file that was read but
                // could not be parsed waits for a new file event or an explicit retry.
                _settingsReadPending = ex is IOException or InvalidOperationException { InnerException: IOException };
                if (_settingsReadPending)
                {
                    (_settingsWatch as IFileWatchRetryHandle)?.RequestRetry();
                }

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

            string previousPath = _settings.Properties.SnippetsPath ?? string.Empty;
            string latestPath = latest.Properties.SnippetsPath ?? string.Empty;
            bool folderChanged = !string.Equals(latestPath, previousPath, StringComparison.Ordinal);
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

            if (folderChanged)
            {
                OnPropertyChanged(nameof(SnippetsPath));
            }

            if (caseSensitivityChanged)
            {
                OnPropertyChanged(nameof(CaseSensitive));
            }

            if (wordBoundaryChanged)
            {
                OnPropertyChanged(nameof(RequireWordBoundary));
            }
        }

        private static bool IsSettingsReadError(Exception error)
            => SnippetLibraryRepository.IsFileError(error) || error is JsonException or InvalidOperationException;

        private sealed class WatchDispatchGate
        {
            private long _generation;
            private int _queued;

            public long CurrentGeneration => Volatile.Read(ref _generation);

            public long Reset()
            {
                long generation = Interlocked.Increment(ref _generation);
                Volatile.Write(ref _queued, 0);
                return generation;
            }

            public void Queue(Func<Action, bool> dispatch, long generation, Action action)
            {
                if (dispatch == null
                    || generation != Volatile.Read(ref _generation)
                    || Interlocked.Exchange(ref _queued, 1) != 0)
                {
                    return;
                }

                bool queued = false;
                try
                {
                    queued = dispatch(() =>
                    {
                        if (generation != Volatile.Read(ref _generation))
                        {
                            return;
                        }

                        // Clear before running so a file change arriving during the read queues a follow-up check.
                        Volatile.Write(ref _queued, 0);
                        action();
                    });
                }
                finally
                {
                    if (!queued && generation == Volatile.Read(ref _generation))
                    {
                        Volatile.Write(ref _queued, 0);
                    }
                }
            }
        }
    }
}
