// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Telemetry;
using PowerToys.ProtectedStorage;
using WorkspacesCsharpLibrary.Data;
using WorkspacesCsharpLibrary.Utils;
using WorkspacesEditor.Helpers;
using WorkspacesEditor.Messages;
using WorkspacesEditor.Models;
using WorkspacesEditor.Services;
using WorkspacesEditor.Telemetry;
using WorkspacesEditor.Utils;

namespace WorkspacesEditor.ViewModels
{
    public partial class MainViewModel : ObservableObject, IDisposable
    {
        private readonly WorkspacesEditorIO _workspacesEditorIO;
        private readonly Action<WorkspacesSettings> _saveSettings;
        private readonly Func<Project, Project, Task> _persistChange;
        private readonly Func<Task<IEnumerable<string>>> _storedWorkspaceIds;
        private readonly IWorkspaceShortcutService _shortcuts;
        private readonly Action<EditEvent> _writeEditTelemetry;
        private readonly Action<CreateEvent> _writeCreateTelemetry;
        private Project _draft;
        private Project _launchingDraft;
        private Project _snapshotBase;
        private bool _isNewProject;
        private bool _snapshotRequested;
        private bool _reloadAfterEdit;
        private int _editGeneration;
        private bool _shortcutPresenceUnknown;
        private bool _initialShortcutChoice;
        private bool _showingPendingCleanup;
        private long? _nextShortcutCleanup;
        private Project _projectBeforeLaunch;
        private string _projectNameBeingEdited;
        private Microsoft.UI.Xaml.DispatcherTimer _lastUpdatedTimer;
        private WorkspacesSettings _settings;
        private bool _isDisposed;
        private CancellationTokenSource _captureCancellation;

        internal Func<Func<Task>, bool, bool, Task<bool>> ExecuteWithRecoveryAsync { get; set; }

        public OperationFailure LastFailure { get; private set; }

        public ObservableCollection<Project> Workspaces { get; set; } = new ObservableCollection<Project>();

        private List<Project> _workspacesView = new();

        public List<Project> WorkspacesView
        {
            get => _workspacesView;
            private set => SetProperty(ref _workspacesView, value);
        }

        [ObservableProperty]
        public partial bool IsWorkspacesViewEmpty { get; set; }

        [ObservableProperty]
        public partial string EmptyWorkspacesViewMessage { get; set; }

        public void RefreshWorkspacesView()
        {
            IEnumerable<Project> workspaces = GetFilteredWorkspaces();
            bool isEmpty = !(workspaces != null && workspaces.Any());

            if (isEmpty)
            {
                EmptyWorkspacesViewMessage = Workspaces != null && Workspaces.Count > 0
                    ? GetString("NoWorkspacesMatch")
                    : GetString("No_Workspaces_Message");
                IsWorkspacesViewEmpty = !WorkspaceReadFailed;
                WorkspacesView = new List<Project>();
                return;
            }

            IsWorkspacesViewEmpty = false;

            WorkspacesData.OrderBy orderBy = (WorkspacesData.OrderBy)OrderByIndex;
            if (orderBy == WorkspacesData.OrderBy.LastViewed)
            {
                WorkspacesView = workspaces.OrderByDescending(x => x.LastLaunchedTime).ToList();
            }
            else if (orderBy == WorkspacesData.OrderBy.Created)
            {
                WorkspacesView = workspaces.OrderByDescending(x => x.CreationTime).ToList();
            }
            else
            {
                WorkspacesView = workspaces.OrderBy(x => x.Name).ToList();
            }
        }

        private static bool MatchesSearchQuery(Project project, string query)
        {
            if (project == null)
            {
                return false;
            }

            if (project.Name != null && project.Name.Contains(query, StringComparison.InvariantCultureIgnoreCase))
            {
                return true;
            }

            if (project.Applications == null)
            {
                return false;
            }

            return project.Applications.Any(app => app?.AppName != null && app.AppName.Contains(query, StringComparison.InvariantCultureIgnoreCase));
        }

        private IEnumerable<Project> GetFilteredWorkspaces()
        {
            if (Workspaces == null)
            {
                return Enumerable.Empty<Project>();
            }

            if (string.IsNullOrWhiteSpace(SearchTerm))
            {
                return Workspaces;
            }

            return Workspaces.Where(x => MatchesSearchQuery(x, SearchTerm));
        }

        /// <summary>
        /// Returns the workspaces matching the given query (by workspace name or contained app name).
        /// Returns an empty list for an empty query.
        /// </summary>
        public IEnumerable<Project> SearchWorkspaces(string query)
        {
            if (Workspaces == null || string.IsNullOrWhiteSpace(query))
            {
                return Enumerable.Empty<Project>();
            }

            return Workspaces
                .Where(x => MatchesSearchQuery(x, query))
                .OrderBy(x => x.Name)
                .ToList();
        }

        [ObservableProperty]
        public partial int OrderByIndex { get; set; }

        [ObservableProperty]
        public partial string SearchTerm { get; set; }

        partial void OnSearchTermChanged(string value)
        {
            RefreshWorkspacesView();
        }

        partial void OnOrderByIndexChanged(int value)
        {
            if (value < 0 || value > 2)
            {
                return;
            }

            _settings.Properties.SortBy = (WorkspacesProperties.SortByProperty)value;
            _saveSettings(_settings);
            RefreshWorkspacesView();
        }

        internal void RefreshPreviews()
        {
            if (_isDisposed)
            {
                return;
            }

            _draft?.RefreshPreviewImage();
            if (Workspaces != null)
            {
                foreach (Project workspace in Workspaces)
                {
                    workspace.RefreshPreviewImage();
                }
            }
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanLaunchAndEdit))]
        [NotifyPropertyChangedFor(nameof(CanRecaptureCurrentLayout))]
        [NotifyPropertyChangedFor(nameof(CanSaveDraft))]
        [NotifyPropertyChangedFor(nameof(CanDeleteDraft))]
        public partial bool IsLoading { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanLaunchAndEdit))]
        [NotifyPropertyChangedFor(nameof(CanRecaptureCurrentLayout))]
        [NotifyPropertyChangedFor(nameof(CanSaveDraft))]
        [NotifyPropertyChangedFor(nameof(CanDeleteDraft))]
        [NotifyPropertyChangedFor(nameof(CanModifyDraft))]
        public partial bool IsSaving { get; set; }

        public bool CanModifyDraft => !IsSaving;

        [ObservableProperty]
        public partial bool IsSourceCleanupPending { get; set; }

        private bool CanStartEditAction => !_isDisposed && _draft != null && _launchingDraft == null && !_snapshotRequested && !IsLoading && !IsSaving;

        public bool CanSaveDraft => CanStartEditAction && !WorkspaceSaveConflict && _draft.CanBeSaved;

        public bool CanDeleteDraft => CanStartEditAction && !WorkspaceSaveConflict;

        public bool CanLaunchAndEdit => CanStartEditAction && _draft.CanBeSaved;

        public bool CanRecaptureCurrentLayout => CanStartEditAction && _draft.HasUnresolvedMonitors;

        public MainViewModel(WorkspacesEditorIO workspacesEditorIO)
            : this(
                workspacesEditorIO,
                Utils.Settings.ReadSettings(),
                settings => settings.Save(SettingsUtils.Default),
                new WorkspaceShortcutService(),
                null,
                telemetryEvent => PowerToysTelemetry.Log.WriteEvent(telemetryEvent),
                telemetryEvent => PowerToysTelemetry.Log.WriteEvent(telemetryEvent))
        {
        }

        internal MainViewModel(
            WorkspacesEditorIO workspacesEditorIO,
            WorkspacesSettings settings,
            Action<WorkspacesSettings> saveSettings,
            IWorkspaceShortcutService shortcuts,
            Action<List<Project>> serializeWorkspaces,
            Action<EditEvent> writeEditTelemetry)
            : this(workspacesEditorIO, settings, saveSettings, shortcuts, serializeWorkspaces, writeEditTelemetry, telemetryEvent => PowerToysTelemetry.Log.WriteEvent(telemetryEvent))
        {
        }

        internal MainViewModel(
            WorkspacesEditorIO workspacesEditorIO,
            WorkspacesSettings settings,
            Action<WorkspacesSettings> saveSettings,
            IWorkspaceShortcutService shortcuts,
            Action<List<Project>> serializeWorkspaces,
            Action<EditEvent> writeEditTelemetry,
            Action<CreateEvent> writeCreateTelemetry)
        {
            ArgumentNullException.ThrowIfNull(workspacesEditorIO);
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(saveSettings);
            ArgumentNullException.ThrowIfNull(shortcuts);
            ArgumentNullException.ThrowIfNull(writeEditTelemetry);
            ArgumentNullException.ThrowIfNull(writeCreateTelemetry);

            _workspacesEditorIO = workspacesEditorIO;
            _settings = settings;
            _saveSettings = saveSettings;
            _shortcuts = shortcuts;
            _persistChange = serializeWorkspaces == null
                ? workspacesEditorIO.PersistChangeAsync
                : (original, replacement) =>
                {
                    serializeWorkspaces(WorkspacesAfterChange(original, replacement));
                    return Task.CompletedTask;
                };
            _storedWorkspaceIds = serializeWorkspaces == null
                ? workspacesEditorIO.GetStoredWorkspaceIdsAsync
                : () => Task.FromResult(Workspaces.Select(project => project.Id));
            _writeEditTelemetry = writeEditTelemetry;
            _writeCreateTelemetry = writeCreateTelemetry;
            OrderByIndex = (int)_settings.Properties.SortBy;

            StrongReferenceMessenger.Default.Register<SnapshotCapturedMessage>(this, (r, m) => ((MainViewModel)r).OnSnapshotCaptured());
            StrongReferenceMessenger.Default.Register<SnapshotCancelledMessage>(this, (r, m) => _ = ((MainViewModel)r).CancelSnapshot());
        }

        private void OnSnapshotCaptured()
        {
            if (!_isDisposed)
            {
                _ = SnapWorkspaceAsync();
            }
        }

        public async Task InitializeAsync()
        {
            await ReloadWorkspaces();
            if (_isDisposed)
            {
                return;
            }

            await RetryPendingShortcutRemovalsAsync();
            if (_isDisposed)
            {
                return;
            }

            // Create DispatcherTimer here (requires UI thread / DispatcherQueue to exist)
            _lastUpdatedTimer = new Microsoft.UI.Xaml.DispatcherTimer();
            _lastUpdatedTimer.Interval = TimeSpan.FromSeconds(1);
            _lastUpdatedTimer.Tick += LastUpdatedTimerTick;
            _lastUpdatedTimer.Start();
        }

        [ObservableProperty]
        public partial bool SaveFailed { get; set; }

        [ObservableProperty]
        public partial bool WorkspaceReadFailed { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanSaveDraft))]
        [NotifyPropertyChangedFor(nameof(CanDeleteDraft))]
        public partial bool WorkspaceSaveConflict { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasShortcutNotice))]
        public partial string ShortcutNotice { get; set; }

        public bool HasShortcutNotice => !string.IsNullOrEmpty(ShortcutNotice);

        internal void DismissShortcutNotice() => SetShortcutNotice(null);

        partial void OnSaveFailedChanged(bool value)
        {
            if (value)
            {
                DismissShortcutNotice();
            }
        }

        public Task SaveProject(Project projectToSave) => RunMutationAsync(() => TrySaveProjectAsync(projectToSave));

        private async Task<bool> TrySaveProjectAsync(Project projectToSave)
        {
            if (_isDisposed || WorkspaceSaveConflict || projectToSave == null || !ReferenceEquals(_draft, projectToSave) || !projectToSave.CanBeSaved)
            {
                return false;
            }

            Project original = Workspaces.FirstOrDefault(project => SameId(project.Id, projectToSave.Id));
            if (original == null)
            {
                ReportWorkspaceConflict();
                return false;
            }

            string previousName = original.Name;
            EditEvent editEvent = EditEventFactory.Create(original, projectToSave);
            Project saved = PrepareForSave(projectToSave, original);
            bool applyShortcut = ResolveShortcutIntent(original, saved);
            if (!string.Equals(original.Name, saved.Name, StringComparison.Ordinal))
            {
                await RetryPendingShortcutRemovalsAsync();
                if (!TryPrepareShortcutChange(original, deleting: false))
                {
                    return false;
                }
            }

            if (!await TryPersistAsync(original, saved))
            {
                return false;
            }

            original.Name = saved.Name;
            original.IsShortcutNeeded = saved.IsShortcutNeeded;
            original.IsPositionChangedManually = false;
            original.NeedsApplicationIdRepair = false;
            original.UpdateLastLaunchedTime(saved.LastLaunchedTime);
            original.MoveExistingWindows = saved.MoveExistingWindows;
            original.Monitors.Clear();
            original.Monitors.AddRange(saved.Monitors);
            original.Applications = saved.Applications;
            foreach (var app in original.Applications)
            {
                app.Parent = original;
            }

            original.NotifyApplicationsChanged();
            original.InitializePreview();
            if (applyShortcut)
            {
                var shortcut = _shortcuts.ApplyWithResult(original, previousName);
                ReportShortcutOutcome(shortcut);
                if (shortcut.Status == WorkspaceShortcutStatus.Success)
                {
                    _shortcutPresenceUnknown = false;
                    _initialShortcutChoice = saved.IsShortcutNeeded;
                    projectToSave.IsShortcutNeeded = saved.IsShortcutNeeded;
                }
            }
            else
            {
                SetShortcutNotice("ShortcutUpdateFailedAfterSave");
            }

            RefreshWorkspacesView();
            _writeEditTelemetry(editEvent);
            return true;
        }

        public async Task EditProject(Project selectedProject, bool isNewlyCreated = false)
        {
            if (_isDisposed || IsSaving || IsLoading || selectedProject == null)
            {
                return;
            }

            if (!isNewlyCreated && _reloadAfterEdit)
            {
                if (!await ReloadOverviewAsync())
                {
                    return;
                }

                selectedProject = Workspaces.FirstOrDefault(project => SameId(project.Id, selectedProject.Id));
                if (selectedProject == null)
                {
                    return;
                }
            }

            EndEditSession();
            OpenEditor(selectedProject, isNewlyCreated);
        }

        private void OpenEditor(Project selectedProject, bool isNewlyCreated)
        {
            _isNewProject = isNewlyCreated;
            var draft = isNewlyCreated ? selectedProject : new Project(selectedProject);
            if (isNewlyCreated)
            {
                string defaultNamePrefix = GetString("DefaultWorkspaceNamePrefix");
                draft.Name = WorkspaceNameGenerator.Create(defaultNamePrefix, Workspaces.Select(project => project.Name));
            }

            draft.IsPositionChangedManually = false;
            bool? presence = _shortcuts.GetPresence(draft);
            _shortcutPresenceUnknown = !presence.HasValue;
            draft.IsShortcutNeeded = presence ?? draft.IsShortcutNeeded;
            _initialShortcutChoice = draft.IsShortcutNeeded;
            draft.EditorWindowTitle = isNewlyCreated ? GetString("CreateWorkspace") : GetString("EditWorkspace");
            _lastUpdatedTimer?.Stop();
            ShowDraft(draft);
        }

        private void ShowDraft(Project project)
        {
            if (_draft != null)
            {
                _draft.PropertyChanged -= OnDraftPropertyChanged;
            }

            _draft = project;
            _draft.PropertyChanged += OnDraftPropertyChanged;
            NotifyEditActions();
            _draft.InitializePreview();
            StrongReferenceMessenger.Default.Send(new NavigateToEditorMessage(_draft));
        }

        private void OnDraftPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Project.CanBeSaved) or nameof(Project.HasUnresolvedMonitors))
            {
                NotifyEditActions();
            }
        }

        private void NotifyEditActions()
        {
            OnPropertyChanged(nameof(CanSaveDraft));
            OnPropertyChanged(nameof(CanDeleteDraft));
            OnPropertyChanged(nameof(CanLaunchAndEdit));
            OnPropertyChanged(nameof(CanRecaptureCurrentLayout));
        }

        private static bool SameId(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

        private static Project PrepareForSave(Project draft, Project original)
        {
            var saved = new Project(draft, original);
            saved.Applications.RemoveAll(app => !app.IsIncluded);
            saved.CloseExpanders();
            return saved;
        }

        private List<Project> WorkspacesAfterChange(Project original, Project replacement)
        {
            var result = Workspaces.ToList();
            if (original == null)
            {
                result.Add(replacement);
            }
            else if (replacement == null)
            {
                result.Remove(original);
            }
            else
            {
                result[result.IndexOf(original)] = replacement;
            }

            return result;
        }

        private async Task<bool> TryPersistAsync(Project original, Project replacement)
        {
            if (WorkspaceSaveConflict)
            {
                return false;
            }

            if (await TryOperationAsync(() => _persistChange(original, replacement)))
            {
                _workspacesEditorIO.RefreshLaunchHistory(Workspaces);
                SaveFailed = false;
                return true;
            }

            if (LastFailure?.Stage == "RevisionConflict")
            {
                ReportWorkspaceConflict();
            }
            else
            {
                SaveFailed = true;
            }

            return false;
        }

        private void ReportWorkspaceConflict()
        {
            SaveFailed = false;
            DismissShortcutNotice();
            WorkspaceSaveConflict = true;
            _reloadAfterEdit = true;
        }

        public Task AddNewProject(Project project) => RunMutationAsync(() => TryAddNewProjectAsync(project));

        private async Task<bool> TryAddNewProjectAsync(Project project)
        {
            if (_isDisposed || WorkspaceSaveConflict || project == null || !project.CanBeSaved)
            {
                return false;
            }

            if (Workspaces.Any(existing => SameId(existing.Id, project.Id)))
            {
                ReportWorkspaceConflict();
                return false;
            }

            var saved = PrepareForSave(project, project);
            await RetryPendingShortcutRemovalsAsync();
            if (!await TryPersistAsync(null, saved))
            {
                return false;
            }

            saved.InitializePreview();
            Workspaces.Add(saved);
            RefreshWorkspacesView();
            var shortcut = _shortcuts.ApplyWithResult(saved);
            ReportShortcutOutcome(shortcut);

            _writeCreateTelemetry(new CreateEvent
            {
                Successful = true,
                NumScreens = saved.Monitors.Count,
                AppCount = saved.Applications.Count,
                CliCount = saved.Applications.Count(app => !string.IsNullOrEmpty(app.CommandLineArguments)),
                AdminCount = saved.Applications.Count(app => app.IsElevated),
                ShortcutCreated = shortcut.Created,
            });
            return true;
        }

        public Task DeleteProject(Project selectedProject) => RunMutationAsync(() => TryDeleteProjectAsync(selectedProject));

        private async Task<bool> TryDeleteProjectAsync(Project selectedProject)
        {
            if (_isDisposed || WorkspaceSaveConflict || selectedProject == null)
            {
                return false;
            }

            if (!Workspaces.Contains(selectedProject) || !TryPrepareShortcutChange(selectedProject, deleting: true) || !await TryPersistAsync(selectedProject, null))
            {
                return false;
            }

            Workspaces.Remove(selectedProject);
            var shortcut = _shortcuts.RemoveWithResult(selectedProject);
            SetShortcutNotice(shortcut.Status == WorkspaceShortcutStatus.Success ? null : "ShortcutCleanupPendingAfterDelete");
            if (shortcut.Status != WorkspaceShortcutStatus.Success)
            {
                _nextShortcutCleanup = Environment.TickCount64 + 30_000;
            }

            RefreshWorkspacesView();
            PowerToysTelemetry.Log.WriteEvent(new Telemetry.DeleteEvent { Successful = true });
            return true;
        }

        private async Task<bool> RunMutationAsync(Func<Task<bool>> mutation)
        {
            if (_isDisposed || IsSaving || IsLoading || _snapshotRequested || _launchingDraft != null)
            {
                return false;
            }

            IsSaving = true;
            try
            {
                return await mutation();
            }
            finally
            {
                IsSaving = false;
            }
        }

        public async Task SaveOrAddProject(Project projectToSave)
        {
            if (_draft == null || !ReferenceEquals(_draft, projectToSave))
            {
                return;
            }

            int generation = _editGeneration;
            if (await RunMutationAsync(() => _isNewProject ? TryAddNewProjectAsync(projectToSave) : TrySaveProjectAsync(projectToSave)) && IsCurrent(generation))
            {
                await SwitchToMainView();
            }
        }

        public async Task DeleteProjectById(string projectId)
        {
            if (_draft == null || !SameId(_draft.Id, projectId))
            {
                return;
            }

            var existing = Workspaces.FirstOrDefault(project => SameId(project.Id, projectId));
            int generation = _editGeneration;
            if ((_isNewProject && existing == null && !IsSaving) || (existing != null && await RunMutationAsync(() => TryDeleteProjectAsync(existing))))
            {
                if (IsCurrent(generation))
                {
                    await SwitchToMainView();
                }
            }
            else if (existing == null)
            {
                ReportWorkspaceConflict();
            }
        }

        public async Task SwitchToMainView()
        {
            if (_isDisposed || IsSaving)
            {
                return;
            }

            EndEditSession();
            int generation = _editGeneration;
            await ResumeOverviewAsync();
            if (IsCurrent(generation))
            {
                ReturnToOverview();
            }
        }

        private void ReturnToOverview()
        {
            if (!string.IsNullOrEmpty(SearchTerm))
            {
                SearchTerm = string.Empty;
            }

            StrongReferenceMessenger.Default.Send(new GoBackMessage());
            _lastUpdatedTimer?.Start();
        }

        private void EndEditSession()
        {
            bool hadSnapshot = _snapshotRequested;
            ++_editGeneration;
            _captureCancellation?.Cancel();
            if (_draft != null)
            {
                _draft.PropertyChanged -= OnDraftPropertyChanged;
            }

            _draft = null;
            _launchingDraft = null;
            _snapshotBase = null;
            _projectBeforeLaunch = null;
            _snapshotRequested = false;
            _isNewProject = false;
            IsLoading = false;
            SaveFailed = false;
            WorkspaceSaveConflict = false;
            NotifyEditActions();
            if (hadSnapshot)
            {
                StrongReferenceMessenger.Default.Send(new CloseSnapshotWindowMessage());
            }
        }

        private async Task ResumeOverviewAsync()
        {
            if (_draft != null || _snapshotRequested || IsLoading || _isDisposed)
            {
                return;
            }

            if (_reloadAfterEdit || WorkspaceReadFailed)
            {
                await ReloadOverviewAsync();
            }

            await RetryPendingShortcutRemovalsAsync();
        }

        [RelayCommand]
        public Task LaunchProjectAsync(Project project) => LaunchFromOverviewAsync(project, false);

        public Task LaunchProjectAndExitAsync(Project project) => LaunchFromOverviewAsync(project, true);

        private async Task LaunchFromOverviewAsync(Project project, bool exitAfterLaunch)
        {
            int generation = _editGeneration;
            if (_isDisposed || IsSaving || IsLoading || WorkspaceReadFailed || project == null)
            {
                return;
            }

            if (project.HasUnresolvedMonitors)
            {
                await EditProject(project);
                return;
            }

            if (project.NeedsApplicationIdRepair)
            {
                if (!await RunMutationAsync(() => TryPersistAsync(project, project)))
                {
                    return;
                }

                project.NeedsApplicationIdRepair = false;
            }

            var outcome = WorkspacesEditorIO.LaunchOutcome.Failed;
            if (!await TryOperationAsync(
                async () =>
                {
                    outcome = await _workspacesEditorIO.LaunchAsync(project.Id, InvokePoint.EditorButton);
                    if (outcome == WorkspacesEditorIO.LaunchOutcome.Busy)
                    {
                        throw new ProtectedStorageException("LaunchBusy");
                    }

                    if (outcome == WorkspacesEditorIO.LaunchOutcome.Failed)
                    {
                        throw new ProtectedStorageException("LaunchFailed");
                    }
                },
                allowRetry: false,
                isCurrent: () => IsCurrent(generation)) || _isDisposed || outcome == WorkspacesEditorIO.LaunchOutcome.Canceled)
            {
                return;
            }

            if (_draft != null || _snapshotRequested || IsLoading)
            {
                // Reloading replaces the canonical models. Keep the active editor's
                // object references until the user finishes with that draft.
                _reloadAfterEdit = true;
                return;
            }

            await ReloadOverviewAsync();
            if (exitAfterLaunch && IsCurrent(generation))
            {
                Logger.LogInfo($"Launched the Workspace {project.Name}. Exiting.");
                StrongReferenceMessenger.Default.Send(new CloseApplicationMessage());
            }
        }

        private async Task<bool> ReloadOverviewAsync(bool initialize = false, bool discardDraft = false)
        {
            int generation = _editGeneration;
            bool CanApply() => IsCurrent(generation) && !IsSaving && (discardDraft || (_draft == null && !_snapshotRequested));
            bool loaded = await TryOperationAsync(() => _workspacesEditorIO.ParseWorkspacesAsync(this, initialize, CanApply), allowSetup: initialize, isCurrent: () => IsCurrent(generation));
            if (!CanApply())
            {
                _reloadAfterEdit = true;
                return false;
            }

            WorkspaceReadFailed = !loaded;
            if (!WorkspaceReadFailed)
            {
                _reloadAfterEdit = false;
            }

            foreach (Project workspace in Workspaces)
            {
                workspace.InitializePreview();
            }

            RefreshWorkspacesView();
            return !WorkspaceReadFailed;
        }

        [RelayCommand]
        internal async Task ReloadWorkspaces()
        {
            if (_isDisposed || IsSaving || IsLoading)
            {
                return;
            }

            // A retry for a read failure must never erase an active edit. The conflict
            // action explicitly discards changes only after the replacement is available.
            if (_draft != null)
            {
                int editGeneration = _editGeneration;
                bool readable = await TryOperationAsync(_workspacesEditorIO.CanReadWorkspacesAsync, allowSetup: true, isCurrent: () => IsCurrent(editGeneration));
                if (IsCurrent(editGeneration))
                {
                    WorkspaceReadFailed = !readable;
                    _reloadAfterEdit = true;
                }

                return;
            }

            int generation = _editGeneration;
            IsLoading = true;
            try
            {
                if (await ReloadOverviewAsync(initialize: true))
                {
                    WorkspaceSaveConflict = false;
                    SaveFailed = false;
                }
            }
            finally
            {
                if (IsCurrent(generation))
                {
                    IsLoading = false;
                }
            }
        }

        [RelayCommand]
        internal async Task DiscardAndReloadWorkspace()
        {
            if (_isDisposed || IsSaving || !WorkspaceSaveConflict || !await ReloadOverviewAsync(discardDraft: true))
            {
                return;
            }

            string editedId = _draft?.Id;
            EndEditSession();
            var current = editedId == null ? null : Workspaces.FirstOrDefault(project => SameId(project.Id, editedId));
            if (current != null)
            {
                OpenEditor(current, false);
            }
            else if (editedId != null)
            {
                ReturnToOverview();
            }
        }

        public void EnterSnapshotMode(bool isExistingProjectLaunched)
        {
            if (_isDisposed || IsSaving || IsLoading || WorkspaceReadFailed || _snapshotRequested || (isExistingProjectLaunched && _snapshotBase == null))
            {
                return;
            }

            if (!isExistingProjectLaunched)
            {
                EndEditSession();
            }

            _snapshotRequested = true;
            NotifyEditActions();
            StrongReferenceMessenger.Default.Send(new MinimizeWindowMessage());
            StrongReferenceMessenger.Default.Send(new ShowSnapshotWindowMessage());
        }

        internal async Task CancelSnapshot()
        {
            if (_isDisposed || (!_snapshotRequested && _captureCancellation == null))
            {
                return;
            }

            _snapshotRequested = false;
            _snapshotBase = null;
            ++_editGeneration;
            _captureCancellation?.Cancel();
            IsLoading = false;
            NotifyEditActions();

            StrongReferenceMessenger.Default.Send(new CloseSnapshotWindowMessage());
            StrongReferenceMessenger.Default.Send(new RestoreWindowMessage());
            await ResumeOverviewAsync();
        }

        private bool IsCurrent(int generation) => !_isDisposed && generation == _editGeneration;

        [RelayCommand]
        internal async Task SnapWorkspaceAsync()
        {
            if (_isDisposed || !_snapshotRequested)
            {
                return;
            }

            _snapshotRequested = false;
            int generation = _editGeneration;
            Project beforeCapture = _snapshotBase;
            _snapshotBase = null;
            var requestId = Guid.NewGuid();
            using var cancellation = new CancellationTokenSource();
            _captureCancellation = cancellation;
            Guid? previewId = null;
            IsLoading = true;
            StrongReferenceMessenger.Default.Send(new CloseSnapshotWindowMessage());
            StrongReferenceMessenger.Default.Send(new RestoreWindowMessage());
            try
            {
                previewId = await _workspacesEditorIO.CaptureAsync(requestId, beforeCapture != null, cancellation.Token);
                if (!IsCurrent(generation))
                {
                    return;
                }

                Project captured = await _workspacesEditorIO.AcceptCaptureAsync(requestId, previewId.Value);
                if (!IsCurrent(generation))
                {
                    return;
                }

                if (beforeCapture == null)
                {
                    OpenEditor(captured, true);
                }
                else
                {
                    _projectBeforeLaunch = new Project(_draft);
                    captured.UpdateAfterLaunchAndEdit(beforeCapture, _draft);
                    captured.EditorWindowTitle = _draft.EditorWindowTitle;
                    ShowDraft(captured);
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                if (IsCurrent(generation))
                {
                    await TryOperationAsync(() => Task.FromException(ex), allowRetry: false);
                }
            }
            finally
            {
                if (previewId is Guid capturedId)
                {
                    await ReleasePreviewAsync(capturedId);
                }

                if (ReferenceEquals(_captureCancellation, cancellation))
                {
                    _captureCancellation = null;
                }

                if (IsCurrent(generation))
                {
                    IsLoading = false;
                    await ResumeOverviewAsync();
                }
            }
        }

        [RelayCommand]
        internal async Task LaunchAndEditAsync(Project project)
        {
            if (!ReferenceEquals(project, _draft) || !CanLaunchAndEdit)
            {
                return;
            }

            int generation = ++_editGeneration;
            _launchingDraft = project;
            NotifyEditActions();
            Guid? previewId = null;
            try
            {
                Project launchDraft;
                try
                {
                    // This is the layout the launcher actually received. Keep subsequent
                    // edits distinguishable from the positions returned by the snapshot.
                    launchDraft = new Project(project);
                    previewId = await _workspacesEditorIO.CreatePreviewAsync(launchDraft);
                    SaveFailed = false;
                }
                catch (Exception ex)
                {
                    if (IsCurrent(generation))
                    {
                        Logger.LogError("Failed to create the protected workspace preview", ex);
                        SaveFailed = true;
                        await TryOperationAsync(() => Task.FromException(ex), allowRetry: false);
                    }

                    return;
                }

                if (!IsCurrent(generation))
                {
                    return;
                }

                var outcome = WorkspacesEditorIO.LaunchOutcome.Failed;
                if (await TryOperationAsync(
                    async () =>
                    {
                        outcome = await _workspacesEditorIO.LaunchAsync(project.Id, InvokePoint.LaunchAndEdit, previewId);
                        if (outcome == WorkspacesEditorIO.LaunchOutcome.Busy)
                        {
                            throw new ProtectedStorageException("LaunchBusy");
                        }

                        if (outcome == WorkspacesEditorIO.LaunchOutcome.Failed)
                        {
                            throw new ProtectedStorageException("LaunchFailed");
                        }
                    },
                    allowRetry: false,
                    isCurrent: () => IsCurrent(generation)) && IsCurrent(generation) && outcome == WorkspacesEditorIO.LaunchOutcome.Succeeded)
                {
                    _snapshotBase = launchDraft;
                    EnterSnapshotMode(true);
                }
            }
            finally
            {
                if (previewId is Guid launchedId)
                {
                    await ReleasePreviewAsync(launchedId);
                }

                if (ReferenceEquals(_launchingDraft, project))
                {
                    _launchingDraft = null;
                    NotifyEditActions();
                }
            }
        }

        internal void RecaptureCurrentLayout(Project project)
        {
            if (ReferenceEquals(project, _draft) && CanRecaptureCurrentLayout)
            {
                ++_editGeneration;
                _snapshotBase = new Project(project);
                EnterSnapshotMode(true);
            }
        }

        internal void RevertLaunch()
        {
            if (!_isDisposed && !IsSaving && _projectBeforeLaunch != null)
            {
                ++_editGeneration;
                IsLoading = false;
                var beforeLaunch = _projectBeforeLaunch;
                _projectBeforeLaunch = null;
                ShowDraft(beforeLaunch);
            }
        }

        public void SaveProjectName(Project project)
        {
            _projectNameBeingEdited = project.Name;
        }

        public void CancelProjectName(Project project)
        {
            project.Name = _projectNameBeingEdited;
        }

        private async void LastUpdatedTimerTick(object sender, object e)
        {
            if (Workspaces == null)
            {
                return;
            }

            foreach (Project project in Workspaces)
            {
                project.NotifyLastLaunchedChanged();
            }

            if (_nextShortcutCleanup.HasValue && Environment.TickCount64 >= _nextShortcutCleanup.Value && _draft == null && !_snapshotRequested && !IsLoading)
            {
                _nextShortcutCleanup = Environment.TickCount64 + 30_000;
                await RetryPendingShortcutRemovalsAsync();
            }
        }

        private static string GetString(string key)
        {
            return ResourceLoaderInstance.ResourceLoader?.GetString(key) ?? key;
        }

        private bool ResolveShortcutIntent(Project original, Project saved)
        {
            if (!_shortcutPresenceUnknown || saved.IsShortcutNeeded != _initialShortcutChoice)
            {
                return true;
            }

            // An unreadable link is not evidence that the user unchecked the box.
            bool? presence = _shortcuts.GetPresence(original);
            if (presence.HasValue)
            {
                saved.IsShortcutNeeded = presence.Value;
                return true;
            }

            saved.IsShortcutNeeded = original.IsShortcutNeeded;
            return false;
        }

        private bool TryPrepareShortcutChange(Project original, bool deleting)
        {
            if (_shortcuts.TryPrepareChange(original, deleting))
            {
                return true;
            }

            SaveFailed = false;
            SetShortcutNotice("ShortcutTrackingFailedBeforeSave");
            return false;
        }

        private void ReportShortcutOutcome(WorkspaceShortcutResult result)
        {
            SetShortcutNotice(result.Status switch
            {
                WorkspaceShortcutStatus.Success => null,
                WorkspaceShortcutStatus.NameConflict => "ShortcutNameConflictAfterSave",
                _ => "ShortcutUpdateFailedAfterSave",
            });
        }

        private void SetShortcutNotice(string resourceKey)
        {
            _showingPendingCleanup = resourceKey == "ShortcutCleanupPendingAfterDelete";
            ShortcutNotice = resourceKey == null ? null : GetString(resourceKey);
        }

        private async Task RetryPendingShortcutRemovalsAsync()
        {
            var ids = await _storedWorkspaceIds();
            if (_isDisposed)
            {
                return;
            }

            if (ids != null)
            {
                bool pending = _shortcuts.RetryPendingRemovals(ids);
                _nextShortcutCleanup = pending ? Environment.TickCount64 + 30_000 : null;
                if (!pending && _showingPendingCleanup)
                {
                    SetShortcutNotice(null);
                }
            }
            else
            {
                _nextShortcutCleanup = Environment.TickCount64 + 30_000;
            }
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasStorageFailure))]
        public partial string StorageFailureMessage { get; set; }

        public bool HasStorageFailure => !string.IsNullOrEmpty(StorageFailureMessage);

        private async Task<bool> TryOperationAsync(Func<Task> operation, bool allowSetup = false, bool allowRetry = true, Func<bool> isCurrent = null)
        {
            bool succeeded = false;
            async Task ExecuteAsync()
            {
                succeeded = false;
                try
                {
                    await operation();
                    succeeded = true;
                    if (!_isDisposed && (isCurrent == null || isCurrent()))
                    {
                        LastFailure = null;
                        StorageFailureMessage = null;
                    }
                }
                catch (Exception exception)
                {
                    if (_isDisposed || (isCurrent != null && !isCurrent()))
                    {
                        return;
                    }

                    string code = exception is ProtectedStorageException storage ? storage.ErrorCode :
                        exception is WorkspaceConflictException ? "RevisionConflict" : "InvalidPayload";
                    var presentation = WorkspacesFailurePresentation.For(code, allowSetup, allowRetry);
                    LastFailure = new OperationFailure((exception as ProtectedStorageException)?.OperationId ?? Guid.Empty, code, presentation.MessageKey, presentation.RetryKind, (exception as ProtectedStorageException)?.NativeCode);
                    StorageFailureMessage = GetString(presentation.MessageKey);
                    Logger.LogError("Workspaces protected operation failed", exception);
                    throw;
                }
            }

            if (ExecuteWithRecoveryAsync != null && !_isDisposed)
            {
                return await ExecuteWithRecoveryAsync(ExecuteAsync, allowSetup, allowRetry) && succeeded && !_isDisposed;
            }

            try
            {
                await ExecuteAsync();
                return succeeded && !_isDisposed;
            }
            catch
            {
                return false;
            }
        }

        [RelayCommand]
        private async Task RetrySourceCleanupAsync()
        {
            await TryOperationAsync(async () =>
            {
                IsSourceCleanupPending = !await _workspacesEditorIO.RetrySourceCleanupAsync();
            });
        }

        private async Task ReleasePreviewAsync(Guid id)
        {
            try
            {
                await _workspacesEditorIO.ReleasePreviewAsync(id);
            }
            catch (Exception exception)
            {
                // Service-owned previews expire even if shutdown or service recovery prevents release.
                Logger.LogWarning($"Could not release workspace preview: {exception.Message}");
            }
        }

        public void Dispose()
        {
            if (!_isDisposed)
            {
                EndEditSession();
                _lastUpdatedTimer?.Stop();
                StrongReferenceMessenger.Default.UnregisterAll(this);
                _isDisposed = true;
            }

            GC.SuppressFinalize(this);
        }
    }
}
