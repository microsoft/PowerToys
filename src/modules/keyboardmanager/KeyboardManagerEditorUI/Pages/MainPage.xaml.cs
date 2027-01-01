// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using KeyboardManagerEditorUI.Controls;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Interop;
using KeyboardManagerEditorUI.Settings;
using KeyboardManagerEditorUI.Telemetry;
using ManagedCommon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using static KeyboardManagerEditorUI.Interop.ShortcutKeyMapping;

namespace KeyboardManagerEditorUI.Pages
{
    /// <summary>
    /// A consolidated page that displays all mappings from Remappings, Text, Programs, and URLs pages.
    /// </summary>
#pragma warning disable SA1124 // Do not use regions
    public sealed partial class MainPage : Page, IDisposable, INotifyPropertyChanged
    {
        /// <summary>VK_DISABLED sentinel: target key code that tells the engine to suppress the key.</summary>
        private const int VkDisabled = 0x100;

        /// <summary>String form of <see cref="VkDisabled"/> used in shortcut key mapping serialization.</summary>
        private const string VkDisabledString = "256";

        private readonly ModalDialogCoordinator _dialogCoordinator = new();
        private DispatcherTimer? _serviceCheckTimer;
        private FileReplacementWatcher? _settingsWatcher;

        // Live reloads of the active profile that failed in a row (a file was locked or half-written).
        // Each failure schedules another try: quickly at first, then less often, for as long as the
        // editor is open (see ScheduleActiveProfileReloadRetry).
        private int _activeProfileReloadRetries;
        private DispatcherTimer? _activeProfileDebounce;
        private DispatcherTimer? _activeProfileSlowRetry;
        private KeyboardMappingService? _mappingService;
        private bool _disposed;
        private bool _isEditMode;
        private EditingItem? _editingItem;

        // The profile the add/edit remapping dialog was opened for. The dialog saves into this profile
        // only: if another profile becomes active while it is open, the save is refused. Null while
        // the dialog is closed.
        private MappingDialogTarget? _dialogTarget;
        private string _mappingState = "Empty";
        private bool _isServiceRunning = true;
        private bool _isUpdatingToggle;
        private bool _suppressProfileSelection;
        private RawInputWatcher? _autoSwitchWatcher;
        private ObservableCollection<KeyboardAssignmentRow>? _keyboardRows;
        private ProfileChoiceList? _autoSwitchChoices;
        private string _typedStatusText = string.Empty;

        // Set while an external change is detected but the rows are not yet rebuilt. A failed reconcile may
        // already have loaded the new metadata, so the on-disk comparison alone would not retry it.
        private bool _isReloadPending;

        // Pending remap-count telemetry captured on committed edits and flushed on deactivation, reload, or close.
        private bool _dirtyKeyRemaps;
        private bool _dirtyShortcutRemaps;
        private EditorSettings? _pendingTelemetrySettings;
        private string? _pendingTelemetryProfile;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string MappingState
        {
            get => _mappingState;
            private set
            {
                if (_mappingState != value)
                {
                    _mappingState = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MappingState)));
                }
            }
        }

        public bool IsServiceRunning
        {
            get => _isServiceRunning;
            private set
            {
                if (_isServiceRunning != value)
                {
                    _isServiceRunning = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsServiceRunning)));
                    UpdateServiceBannerVisibility();
                }
            }
        }

        // Bound collections hold the CURRENTLY VISIBLE (filtered) rows. The full set lives in the
        // backing lists below; ApplyFilter() rebuilds the bound collections from them.
        public ObservableCollection<Remapping> RemappingList { get; } = new();

        public ObservableCollection<Remapping> DisabledList { get; } = new();

        public ObservableCollection<TextMapping> TextMappings { get; } = new();

        public ObservableCollection<ProgramShortcut> ProgramShortcuts { get; } = new();

        public ObservableCollection<URLShortcut> UrlShortcuts { get; } = new();

        // Backing (unfiltered) source lists. The bound collections above are views onto these.
        private readonly List<Remapping> _allRemappings = new();
        private readonly List<Remapping> _allDisabled = new();
        private readonly List<TextMapping> _allTextMappings = new();
        private readonly List<ProgramShortcut> _allProgramShortcuts = new();
        private readonly List<URLShortcut> _allUrlShortcuts = new();

        // Virtual-key codes for each modifier family (both generic and left/right specific).
        private static readonly int[] _ctrlVkCodes = { 0x11, 0xA2, 0xA3 };
        private static readonly int[] _altVkCodes = { 0x12, 0xA4, 0xA5 };
        private static readonly int[] _shiftVkCodes = { 0x10, 0xA0, 0xA1 };
        private static readonly int[] _winVkCodes = { 0x5B, 0x5C };

        // Sentinel stored in _appFilter for the "Global only" option (item index 1 in the combo).
        // Uses a control character so it can never collide with a real app name.
        private const string GlobalOnlyToken = "global-only";

        // Ephemeral (never persisted) filter state.
        private string _searchText = string.Empty;
        private string _normalizedSearchText = string.Empty;
        private bool _filterWin;
        private bool _filterCtrl;
        private bool _filterAlt;
        private bool _filterShift;
        private string? _appFilter; // null = all apps, GlobalOnlyToken = global only, else a specific app name.
        private bool _suppressFilterEvents;

        // Cached composite formats for the (localized) bulk-delete strings, parsed lazily on first use.
        private CompositeFormat? _deleteSelectedFormat;
        private CompositeFormat? _bulkDeleteConfirmationFormat;

        // Options shown in the app-filter combo box: [All apps], [Global only], then each distinct app name.
        public ObservableCollection<string> AppFilterOptions { get; } = new();

        private bool _hasAnyData;
        private bool _isSelectionMode;
        private int _selectedCount;
        private MappingSortOrder _sortOrder = SettingsManager.EditorSettings.SortOrder;

        public MappingSortOrder SortOrder
        {
            get => _sortOrder;
            private set
            {
                if (_sortOrder != value)
                {
                    _sortOrder = value;
                    RaisePropertyChanged(nameof(SortOrder));
                    RaisePropertyChanged(nameof(IsSortDefault));
                    RaisePropertyChanged(nameof(IsSortAlphabeticalAscending));
                    RaisePropertyChanged(nameof(IsSortAlphabeticalDescending));
                }
            }
        }

        public bool IsSortDefault => _sortOrder == MappingSortOrder.Default;

        public bool IsSortAlphabeticalAscending => _sortOrder == MappingSortOrder.AlphabeticalAscending;

        public bool IsSortAlphabeticalDescending => _sortOrder == MappingSortOrder.AlphabeticalDescending;

        public string SearchText
        {
            get => _searchText;
            set
            {
                string newValue = value ?? string.Empty;
                if (_searchText != newValue)
                {
                    _searchText = newValue;
                    _normalizedSearchText = newValue.Trim();
                    RaisePropertyChanged(nameof(SearchText));

                    if (!_suppressFilterEvents)
                    {
                        ApplyFilter();
                    }
                }
            }
        }

        // True when there is at least one remapping loaded (regardless of the active filter).
        public bool HasAnyData
        {
            get => _hasAnyData;
            private set
            {
                if (_hasAnyData != value)
                {
                    _hasAnyData = value;
                    RaisePropertyChanged(nameof(HasAnyData));
                }
            }
        }

        // True while the user is multi-selecting rows for bulk deletion.
        public bool IsSelectionMode
        {
            get => _isSelectionMode;
            private set
            {
                if (_isSelectionMode != value)
                {
                    _isSelectionMode = value;
                    RaisePropertyChanged(nameof(IsSelectionMode));
                    RaisePropertyChanged(nameof(IsNotSelectionMode));
                    RaisePropertyChanged(nameof(ListSelectionMode));
                    RaisePropertyChanged(nameof(SelectModeLabel));
                    RaisePropertyChanged(nameof(SelectModeTooltip));
                }
            }
        }

        public bool IsNotSelectionMode => !_isSelectionMode;

        public ListViewSelectionMode ListSelectionMode => _isSelectionMode ? ListViewSelectionMode.Multiple : ListViewSelectionMode.None;

        // Label/tooltip for the selection-mode toggle. While in selection mode the toggle itself is
        // the way out ("Cancel"), so the affordance to leave is always visible.
        public string SelectModeLabel => ResourceHelper.GetString(_isSelectionMode ? "SelectModeToggle_Cancel" : "SelectModeToggle_Select");

        public string SelectModeTooltip => ResourceHelper.GetString(_isSelectionMode ? "SelectModeToggle_CancelTooltip" : "SelectModeToggle_SelectTooltip");

        // Number of rows selected across all sections while in selection mode.
        public int SelectedCount
        {
            get => _selectedCount;
            private set
            {
                if (_selectedCount != value)
                {
                    _selectedCount = value;
                    RaisePropertyChanged(nameof(SelectedCount));
                    RaisePropertyChanged(nameof(HasSelection));
                    RaisePropertyChanged(nameof(DeleteSelectedLabel));
                }
            }
        }

        public bool HasSelection => _selectedCount > 0;

        public string DeleteSelectedLabel
        {
            get
            {
                _deleteSelectedFormat ??= CompositeFormat.Parse(ResourceHelper.GetString("BulkDelete_SelectedFormat"));
                return string.Format(CultureInfo.CurrentCulture, _deleteSelectedFormat, _selectedCount);
            }
        }

        private void RaisePropertyChanged(string propertyName) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        [DllImport("PowerToys.KeyboardManagerEditorLibraryWrapper.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private static extern void GetKeyDisplayName(int keyCode, [Out] StringBuilder keyName, int maxLength);

        private sealed class EditingItem
        {
            public enum ItemType
            {
                Remapping,
                TextMapping,
                ProgramShortcut,
                UrlShortcut,
            }

            public ItemType Type { get; set; }

            public object Item { get; set; } = null!;

            public List<string> OriginalTriggerKeys { get; set; } = new();

            public string? AppName { get; set; }

            public bool IsAllApps { get; set; } = true;
        }

        public MainPage()
        {
            this.InitializeComponent();
            try
            {
                _mappingService = new KeyboardMappingService();
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to initialize mapping service: " + ex.Message);
                KeyboardManagerTelemetryHelper.TryWriteEvent(new KeyboardManagerErrorEvent("MainPage.MainPage", ex));
                IsServiceRunning = false;
                return;
            }

            if (_mappingService != null)
            {
                LoadAllMappings();
                LoadProfiles();
                StartActiveProfileWatcher();

                // The editor settings were reconciled at startup against a service of their own
                // (App). If the active profile changed between that and the service created above,
                // the two are for different profiles: load once more, as one unit.
                if (SettingsManager.IsNativeServiceAvailable &&
                    !string.Equals(SettingsManager.ReconciledProfile, _mappingService.ConfigurationName, StringComparison.OrdinalIgnoreCase))
                {
                    TryShowActiveProfile();
                }
            }
            else
            {
                MappingState = "Error";
            }

            Unloaded += All_Unloaded;

            RefreshServiceStatus();

            // Set up periodic checks every 3 seconds
            _serviceCheckTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3),
            };
            _serviceCheckTimer.Tick += (s, e) => RefreshServiceStatus();
            _serviceCheckTimer.Start();
        }

        private void All_Unloaded(object sender, RoutedEventArgs e) => Dispose();

        internal void FlushPendingRemapCountTelemetry()
        {
            bool logKeyCounts = _dirtyKeyRemaps;
            bool logShortcutCounts = _dirtyShortcutRemaps;
            EditorSettings? settingsSnapshot = _pendingTelemetrySettings;
            string? profileSnapshot = _pendingTelemetryProfile;

            _dirtyKeyRemaps = false;
            _dirtyShortcutRemaps = false;
            _pendingTelemetrySettings = null;
            _pendingTelemetryProfile = null;

            KeyboardManagerTelemetryHelper.LogRemapCounts(settingsSnapshot, profileSnapshot, logKeyCounts, logShortcutCounts);
        }

        private void MarkRemapCountTelemetryDirty(ShortcutKeyMapping mapping)
        {
            if (KeyboardManagerTelemetryHelper.IsSingleKeyMapping(mapping))
            {
                _dirtyKeyRemaps = true;
            }
            else
            {
                _dirtyShortcutRemaps = true;
            }

            // Count for the profile the editor is showing. SettingsManager's own service is the one
            // from startup, so its profile is stale once the profile has been switched.
            (_pendingTelemetrySettings, _) = SettingsManager.CaptureTelemetrySnapshot();
            _pendingTelemetryProfile = _mappingService?.ConfigurationName;
        }

        internal void RefreshServiceStatus()
        {
            if (_disposed || _mappingService == null)
            {
                return;
            }

            IsServiceRunning = ServiceStatusHelper.IsKeyboardManagerServiceRunning();
        }

        private void UpdateServiceBannerVisibility()
        {
            ServiceDownBanner.Visibility = IsServiceRunning ? Visibility.Collapsed : Visibility.Visible;
            MainContentControl.IsEnabled = IsServiceRunning;
        }

        #region Profile Management

        private void LoadProfiles()
        {
            _suppressProfileSelection = true;
            try
            {
                // The picker shows the profile whose rows are loaded, which is the active one except
                // while a reload is still being retried (see TryShowActiveProfile).
                IReadOnlyList<string> profiles = ProfileManager.GetProfiles();
                string loaded = _mappingService?.ConfigurationName ?? ProfileManager.GetActiveProfile();
                string? match = profiles.FirstOrDefault(p => string.Equals(p, loaded, StringComparison.OrdinalIgnoreCase));

                if (ProfileSelector.ItemsSource is not IReadOnlyList<string> shown || !shown.SequenceEqual(profiles))
                {
                    ProfileSelector.ItemsSource = profiles;
                }

                ProfileSelector.SelectedItem = match ?? (profiles.Count > 0 ? profiles[0] : null);
                UpdateDeleteProfileButtonState();
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to load profiles: " + ex.Message);
            }
            finally
            {
                _suppressProfileSelection = false;
            }
        }

        private void UpdateDeleteProfileButtonState()
        {
            // Track the profile shown in the picker, not the live active profile: auto-switch can
            // change the active profile in the background, and Delete acts on the selected one.
            DeleteProfileBtn.IsEnabled =
                ProfileSelector.SelectedItem is string selected &&
                !string.Equals(selected, "default", StringComparison.OrdinalIgnoreCase);
        }

        private void ProfileSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressProfileSelection || _mappingService == null)
            {
                return;
            }

            if (ProfileSelector.SelectedItem is not string profile)
            {
                return;
            }

            UpdateDeleteProfileButtonState();

            // Compare with the profile whose rows are loaded, not with the one active on disk: the
            // two differ when the engine has just switched and the editor has not followed yet.
            string? activeOnDisk = ProfileManager.TryGetActiveProfile(out string active) ? active : null;
            switch (ProfileReloadDecision.OnPickerSelection(_mappingService.ConfigurationName, profile, activeOnDisk))
            {
                case ProfileReloadAction.SwitchTo:
                    SwitchToActiveProfile(profile);
                    break;
                case ProfileReloadAction.ShowActive:
                    if (!TryShowActiveProfile())
                    {
                        QueuePickerReset();
                    }

                    break;
            }
        }

        // Puts the picker back on the loaded profile. Deferred so the picker is not reset from inside
        // its own SelectionChanged handler.
        private void QueuePickerReset()
        {
            if (!DispatcherQueue.TryEnqueue(LoadProfiles))
            {
                // Only happens while the window is shutting down.
                Logger.LogWarning("Could not queue the profile picker reset.");
            }
        }

        private void SwitchToActiveProfile(string profile)
        {
            try
            {
                if (ProfileManager.SetActiveProfile(profile))
                {
                    // The switch is saved and the engine was told. If the editor cannot load the
                    // profile right now (a file is locked or half-written), it keeps showing the one
                    // it has loaded, puts the picker back on it, and tries again shortly; the
                    // "couldn't be activated" message below would be wrong here.
                    if (!TryShowActiveProfile())
                    {
                        QueuePickerReset();
                    }

                    return;
                }

                Logger.LogWarning($"Failed to switch to profile '{profile}'");
            }
            catch (Exception ex)
            {
                Logger.LogError("Error switching profile: " + ex.Message);
            }

            // The switch did not happen, so the picker must not keep showing the requested profile:
            // every later edit goes to the profile that is actually active. Move the picker back to
            // it and tell the user which profile could not be activated. Deferred so the picker is
            // not reset from inside its own SelectionChanged handler.
            bool queued = DispatcherQueue.TryEnqueue(() =>
            {
                LoadProfiles();
                _ = ShowProfileErrorAsync(
                    ResourceHelper.GetString("ProfileSwitchFailed_Title"),
                    string.Format(
                        CultureInfo.CurrentCulture,
                        CompositeFormat.Parse(ResourceHelper.GetString("ProfileSwitchFailed_Format")),
                        profile,
                        ProfileManager.GetActiveProfile()));
            });
            if (!queued)
            {
                // Only happens while the window is shutting down.
                Logger.LogWarning($"Could not queue the picker reset after the failed switch to '{profile}'.");
            }
        }

        // Shows a profile operation failure. Only one ContentDialog can be open at a time; if another
        // one is already showing, the message is logged instead of throwing.
        private async System.Threading.Tasks.Task ShowProfileErrorAsync(string title, string message)
        {
            ProfileErrorDialog.Title = title;
            ProfileErrorDialogText.Text = message;
            try
            {
                await ProfileErrorDialog.ShowAsync();
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Could not show profile error '{message}': {ex.Message}");
            }
        }

        // Points the page at the now-active profile, all at once or not at all. The new profile's
        // native configuration and the editor settings reconciled against it are loaded first
        // (SettingsManager.TryLoadActiveProfile); only when that succeeded are the mapping service,
        // the picker and the rows changed, together. When it failed (a file is locked or
        // half-written, e.g. during a Settings restore) the page keeps its last good state: the old
        // service stays in use, nothing on disk is rebuilt, and another try is scheduled.
        private bool TryShowActiveProfile(bool waitForLock = true)
        {
            if (_mappingService == null || _disposed)
            {
                return false;
            }

            try
            {
                KeyboardMappingService? loaded = SettingsManager.TryLoadActiveProfile(waitForLock);
                if (loaded == null)
                {
                    ScheduleActiveProfileReloadRetry();
                    return false;
                }

                // Send the counts of the profile shown until now before the page moves on, as
                // ReloadIfChangedOnDisk does.
                FlushPendingRemapCountTelemetry();

                KeyboardMappingService previous = _mappingService;
                _mappingService = loaded;
                previous.Dispose();

                _activeProfileReloadRetries = 0;
                _activeProfileSlowRetry?.Stop();
                _isReloadPending = false;
                LoadProfiles();
                LoadAllMappings();
                RevalidateOpenRemappingDialog();
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to show the active profile: " + ex.Message);
                KeyboardManagerTelemetryHelper.TryWriteEvent(
                    new KeyboardManagerErrorEvent("MainPage.TryShowActiveProfile", ex));
                ScheduleActiveProfileReloadRetry();
                return false;
            }
        }

        // Tries the live reload again: at the 200 ms debounce interval for about five seconds, then
        // after 2 s, doubling up to 30 s, until it succeeds or the editor closes. It never gives up:
        // once the file is readable again the page must catch up by itself, without waiting for the
        // user to switch windows (a click on a window that is already in front does not activate it).
        // A window activation (ReloadIfChangedOnDisk) and a new change on disk still try at once.
        private void ScheduleActiveProfileReloadRetry()
        {
            if (_activeProfileDebounce == null || _activeProfileSlowRetry == null || _disposed)
            {
                return;
            }

            const int FastRetries = 25;
            if (_activeProfileReloadRetries >= FastRetries)
            {
                if (_activeProfileReloadRetries == FastRetries)
                {
                    Logger.LogWarning("The active profile could not be loaded after several tries; still trying, less often.");
                    _activeProfileReloadRetries++;
                    _activeProfileSlowRetry.Interval = TimeSpan.FromSeconds(2);
                }
                else if (_activeProfileSlowRetry.IsEnabled)
                {
                    // Not the slow timer's own try (its tick stops it first): a change on disk or a
                    // window activation tried in between. The wait already running stays as it is.
                    return;
                }
                else if (_activeProfileSlowRetry.Interval < TimeSpan.FromSeconds(30))
                {
                    TimeSpan doubled = _activeProfileSlowRetry.Interval * 2;
                    _activeProfileSlowRetry.Interval = doubled < TimeSpan.FromSeconds(30) ? doubled : TimeSpan.FromSeconds(30);
                }

                _isReloadPending = true;
                _activeProfileSlowRetry.Stop();
                _activeProfileSlowRetry.Start();
                return;
            }

            _activeProfileReloadRetries++;
            _activeProfileDebounce.Stop();
            _activeProfileDebounce.Start();
        }

        // The engine rewrites settings.json's activeConfiguration when it auto-switches profiles (or
        // the cycle hotkey fires). Watch that file so the editor's profile picker + mapping view
        // follow the engine instead of showing a stale profile.
        private void StartActiveProfileWatcher()
        {
            try
            {
                string dir = ProfileManager.SettingsDirectory;
                if (!Directory.Exists(dir))
                {
                    return;
                }

                // The handlers stop their own timer through a local: Dispose clears the fields.
                var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                _activeProfileDebounce = debounce;
                debounce.Tick += (s, e) =>
                {
                    debounce.Stop();
                    RefreshActiveProfileFromDisk();
                };

                var slowRetry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                _activeProfileSlowRetry = slowRetry;
                slowRetry.Tick += (s, e) =>
                {
                    slowRetry.Stop();
                    RefreshActiveProfileFromDisk();
                };

                // settings.json is saved by replacing it (temporary file + rename), which a watcher
                // on LastWrite/Size alone does not see; FileReplacementWatcher also listens for renames.
                _settingsWatcher = new FileReplacementWatcher(dir, "settings.json", OnSettingsFileChanged);
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Failed to start active-profile watcher: " + ex.Message);
            }
        }

        // Raised on a thread-pool thread, often several times per write; hop to the UI thread and
        // debounce so the reload happens at most once per settle.
        private void OnSettingsFileChanged()
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                _activeProfileDebounce?.Stop();
                _activeProfileDebounce?.Start();
            });
        }

        // If the profile active on disk is not the one this page has loaded (the engine auto-switched
        // under us, or an earlier load failed), load it and move the picker and the rows with it.
        // The loaded profile decides, not the picker.
        private void RefreshActiveProfileFromDisk()
        {
            if (_mappingService == null || _disposed)
            {
                return;
            }

            // An unreadable settings.json says nothing about the active profile (it is not "default").
            // This runs from the two timers, possibly many times in a row: a settings.json that cannot
            // be read is logged for the first failure of a row only, and the editor's lock is tried
            // without waiting (a lock that is taken is not logged per try; the row is, once), so that a lock which
            // another editor process keeps holding does not freeze this window at every try.
            if (!ProfileManager.TryGetActiveProfile(out string active, logFailure: _activeProfileReloadRetries == 0))
            {
                ScheduleActiveProfileReloadRetry();
                return;
            }

            // The editor settings must be the ones reconciled for that profile too: after a failed
            // load at startup the service can already be the active profile's while they are not.
            bool settingsMatch = !SettingsManager.IsNativeServiceAvailable ||
                string.Equals(SettingsManager.ReconciledProfile, active, StringComparison.OrdinalIgnoreCase);
            if (settingsMatch && ProfileReloadDecision.OnDiskChange(_mappingService.ConfigurationName, active) == ProfileReloadAction.None)
            {
                _activeProfileReloadRetries = 0;
                _activeProfileSlowRetry?.Stop();

                // Loaded and active agree; make sure the picker does too (and lists new profiles).
                LoadProfiles();
                return;
            }

            TryShowActiveProfile(waitForLock: false);
        }

        private async void NewProfileBtn_Click(object sender, RoutedEventArgs e)
        {
            // Capture the profile to copy now and name it in the dialog: the active profile can change
            // while the dialog is open (cycle hotkey, device auto-switch), and the copy must be of the
            // profile the user saw.
            string copySource = _mappingService?.ConfigurationName ?? ProfileManager.GetActiveProfile();
            NewProfileNameBox.Text = string.Empty;
            NewProfileNameError.IsOpen = false;
            NewProfileDialog.IsPrimaryButtonEnabled = false;
            CopyCurrentProfileCheckBox.IsChecked = false;
            CopyCurrentProfileCheckBox.Content = string.Format(
                CultureInfo.CurrentCulture,
                CompositeFormat.Parse(ResourceHelper.GetString("CopyCurrentProfileCheckBox_Format")),
                copySource);

            if (await NewProfileDialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            string name = NewProfileNameBox.Text.Trim();
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            if (ProfileManager.CreateProfile(name, CopyCurrentProfileCheckBox.IsChecked == true ? copySource : null))
            {
                LoadProfiles();

                // Selecting the new profile triggers the switch through SelectionChanged.
                ProfileSelector.SelectedItem = name;
            }
            else
            {
                Logger.LogWarning($"Could not create profile '{name}' (see the ProfileManager entries above for the reason)");
                await ShowProfileErrorAsync(
                    ResourceHelper.GetString("ProfileCreateFailed_Title"),
                    string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(ResourceHelper.GetString("ProfileCreateFailed_Format")), name));
            }
        }

        // Create needs a name. A message about the previous name no longer applies once it is edited.
        private void NewProfileNameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            NewProfileDialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(NewProfileNameBox.Text);
            NewProfileNameError.IsOpen = false;
        }

        // A name that can't be used keeps the dialog open, with the typed name still in the box and a
        // message that says what is wrong, instead of closing it and reporting a failed create.
        private void NewProfileDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            string name = NewProfileNameBox.Text.Trim();
            string? message = ProfileManager.CheckNewProfileName(name) switch
            {
                ProfileManager.ProfileNameCheck.NotAllowed => ResourceHelper.GetString("NewProfileNameError_NotAllowed"),
                ProfileManager.ProfileNameCheck.AlreadyExists => string.Format(
                    CultureInfo.CurrentCulture,
                    CompositeFormat.Parse(ResourceHelper.GetString("NewProfileNameError_AlreadyExists_Format")),
                    name),
                _ => null,
            };
            if (message == null)
            {
                return;
            }

            args.Cancel = true;

            // Closed first, so that a second refusal in a row opens it again and is announced too.
            NewProfileNameError.IsOpen = false;
            NewProfileNameError.Message = message;
            NewProfileNameError.IsOpen = true;
            NewProfileNameBox.Focus(FocusState.Programmatic);
        }

        private async void DeleteProfileBtn_Click(object sender, RoutedEventArgs e)
        {
            // Delete exactly what the user has selected in the picker — NOT ProfileManager
            // .GetActiveProfile(). Auto-switch can change the active profile in the background while
            // this editor is open, so the live active profile may differ from the one shown here;
            // using it deleted an unintended profile. Name the target in the prompt so any remaining
            // mismatch is visible before the user confirms.
            if (ProfileSelector.SelectedItem is not string selected ||
                string.Equals(selected, "default", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            DeleteProfileDialogName.Text = selected;

            if (await DeleteProfileDialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            ProfileManager.ProfileDeleteResult result = ProfileManager.DeleteProfileWithResult(selected);
            if (result == ProfileManager.ProfileDeleteResult.Deleted)
            {
                // DeleteProfile only falls back to "default" when the deleted profile was the active
                // one; load whatever is active now and refresh the picker.
                TryShowActiveProfile();
                LoadProfiles();
                return;
            }

            // Not deleted. Usually the profile and its mappings were kept as they were; if its file
            // could not be moved back under its name, say that the profile may be missing instead. Name the
            // profile and bring the picker back in line with what is on disk.
            string format = result == ProfileManager.ProfileDeleteResult.NotFullyRestored
                ? "ProfileDeleteNotFullyRestored_Format"
                : "ProfileDeleteFailed_Format";
            LoadProfiles();
            await ShowProfileErrorAsync(
                ResourceHelper.GetString("ProfileDeleteFailed_Title"),
                string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(ResourceHelper.GetString(format)), selected));
        }

        private async void AutoSwitchBtn_Click(object sender, RoutedEventArgs e)
        {
            _typedStatusText = ResourceHelper.GetString("AutoSwitchKeyboardIdentified_HelpText");

            // Available choices per keyboard: the unassigned sentinel (null id) + existing profiles by
            // id. The sentinel is identified by its null id, not its label, so a profile that happens
            // to be named like the "(not assigned)" text is still selectable and saveable.
            var choices = new ProfileChoiceList(ProfileManager.GetProfiles(), ResourceHelper.GetString("AutoSwitch_NotAssigned"));
            _autoSwitchChoices = choices;

            // Start from previously-saved assignments only; live typing identifies/adds the rest.
            // (Enumeration is not used: it surfaces virtual/synthetic keyboards the user never types
            // on, and can miss the device seen at typing time on some machines.)
            _keyboardRows = new ObservableCollection<KeyboardAssignmentRow>();
            foreach (DeviceAssignment saved in DeviceProfileManager.GetSavedAssignments())
            {
                _keyboardRows.Add(new KeyboardAssignmentRow
                {
                    DevicePath = saved.Device,
                    SavedName = saved.Name ?? string.Empty,
                    DisplayName = FormatKeyboardName(saved.Name, saved.Device),
                    Profiles = choices.Choices,
                    TypedStatusText = _typedStatusText,

                    // A row always selects one of the choices: a keyboard without a profile, or
                    // with a profile that no longer exists, shows the unassigned choice.
                    SelectedProfile = choices.Find(saved.Profile),
                });
            }

            KeyboardAssignmentsList.ItemsSource = _keyboardRows;
            AutoSwitchToggle.IsOn = DeviceProfileManager.GetAutoSwitchEnabled();

            // What the dialog shows now. On save only the user's changes from it are applied to the
            // file as it is then, so a dialog left open cannot undo another editor's newer save.
            var baseline = new DeviceProfileManager.DeviceAssignmentsBaseline(AutoSwitchToggle.IsOn, SnapshotKeyboardRows(_keyboardRows));

            // Watch live keystrokes so the user can identify a keyboard by typing on it (and so a
            // keyboard that only shows up at typing time — not in enumeration — still gets a row).
            _autoSwitchWatcher = new RawInputWatcher(OnKeyboardTyped);
            _autoSwitchWatcher.Start();

            ContentDialogResult result;
            try
            {
                result = await AutoSwitchDialog.ShowAsync();
            }
            finally
            {
                // Dispose, not only Stop: the watcher also owns a wait handle. The field is already
                // null when the page was disposed while the dialog was open.
                _autoSwitchWatcher?.Dispose();
                _autoSwitchWatcher = null;
            }

            if (result != ContentDialogResult.Primary)
            {
                return;
            }

            DeviceProfileManager.DeviceAssignmentsSaveResult saveResult =
                DeviceProfileManager.SaveChanges(baseline, AutoSwitchToggle.IsOn, SnapshotKeyboardRows(_keyboardRows), out IReadOnlyList<string> droppedProfiles);
            if (saveResult == DeviceProfileManager.DeviceAssignmentsSaveResult.SavedWithDroppedAssignments)
            {
                // The user picked these profiles in this dialog, but another window deleted them
                // meanwhile. Say so instead of leaving the user believing the keyboards are assigned.
                string names = string.Join(", ", droppedProfiles.Select(p => $"\"{p}\""));
                await ShowProfileErrorAsync(
                    ResourceHelper.GetString("AutoSwitchSaveDropped_Title"),
                    string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(ResourceHelper.GetString("AutoSwitchSaveDropped_Format")), names));
            }
            else if (saveResult != DeviceProfileManager.DeviceAssignmentsSaveResult.Saved)
            {
                string messageKey = saveResult switch
                {
                    DeviceProfileManager.DeviceAssignmentsSaveResult.Busy => "AutoSwitchSaveFailed_Busy",
                    DeviceProfileManager.DeviceAssignmentsSaveResult.Unreadable => "AutoSwitchSaveFailed_Unreadable",
                    _ => "AutoSwitchSaveFailed_Message",
                };
                await ShowProfileErrorAsync(ResourceHelper.GetString("AutoSwitchSaveFailed_Title"), ResourceHelper.GetString(messageKey));
            }
        }

        // One entry per keyboard row; an empty profile stands for "not assigned". The name is the
        // keyboard's own one, not the label shown for a keyboard without a name: that label is in the
        // user's language and is built again each time the dialog opens.
        private static List<DeviceAssignment> SnapshotKeyboardRows(IEnumerable<KeyboardAssignmentRow> rows) =>
            rows.Select(r => new DeviceAssignment { Device = r.DevicePath, Profile = r.SelectedProfileId ?? string.Empty, Name = r.SavedName }).ToList();

        // The name shown for a keyboard: its own name, or a label built from its device path.
        private static string FormatKeyboardName(string? name, string devicePath) =>
            KeyboardDisplayName.Format(
                name,
                devicePath,
                ResourceHelper.GetString("AutoSwitchKeyboardName_VendorProduct_Format"),
                ResourceHelper.GetString("AutoSwitchKeyboardName_Device_Format"));

        // Runs on the Raw Input watcher thread; marshal to the UI thread before touching rows.
        private void OnKeyboardTyped(DetectedKeyboard keyboard)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_keyboardRows == null || _autoSwitchChoices == null)
                {
                    return;
                }

                KeyboardAssignmentRow? match = null;
                bool wasAlreadyMarked = false;
                foreach (KeyboardAssignmentRow row in _keyboardRows)
                {
                    bool isMatch = string.Equals(row.DevicePath, keyboard.DevicePath, StringComparison.OrdinalIgnoreCase);
                    if (isMatch)
                    {
                        match = row;
                        wasAlreadyMarked = row.IsTyping;
                        if (!string.IsNullOrEmpty(keyboard.ProductName))
                        {
                            // The keyboard reports its own name now: use it instead of a label or
                            // an older saved name.
                            row.SavedName = keyboard.ProductName;
                            row.DisplayName = keyboard.ProductName;
                        }
                    }

                    row.IsTyping = isMatch;
                }

                if (match == null)
                {
                    string displayName = FormatKeyboardName(keyboard.ProductName, keyboard.DevicePath);
                    _keyboardRows.Add(new KeyboardAssignmentRow
                    {
                        DevicePath = keyboard.DevicePath,
                        SavedName = keyboard.ProductName,
                        DisplayName = displayName,
                        Profiles = _autoSwitchChoices.Choices,
                        SelectedProfile = _autoSwitchChoices.NotAssigned,
                        TypedStatusText = _typedStatusText,
                        IsTyping = true,
                    });
                    AnnounceIdentifiedKeyboard("AutoSwitchKeyboardAdded_Format", displayName);
                }
                else if (!wasAlreadyMarked)
                {
                    AnnounceIdentifiedKeyboard("AutoSwitchKeyboardIdentified_Format", match.DisplayName);
                }
            });
        }

        // Tells a screen reader which keyboard's row the key press marked: the mark itself is a glyph,
        // and a new row appears without the focus moving. Called only when the marked row changes, so
        // a key that is held down (it repeats) is announced once.
        private void AnnounceIdentifiedKeyboard(string formatKey, string keyboardName)
        {
            AutomationPeer? peer = FrameworkElementAutomationPeer.FromElement(AutoSwitchIdentifyHint)
                ?? FrameworkElementAutomationPeer.CreatePeerForElement(AutoSwitchIdentifyHint);
            peer?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted,
                AutomationNotificationProcessing.ImportantMostRecent,
                string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(ResourceHelper.GetString(formatKey)), keyboardName),
                "KeyboardManagerAutoSwitchKeyboardIdentified");
        }

        #endregion

        #region Dialog Show Methods

        private Task<ContentDialogResult?> TryShowDialogAsync(
            ContentDialog? dialog,
            string dialogName,
            Action? prepareDialog = null,
            Action? onClosed = null)
        {
            if (dialog is null)
            {
                return Task.FromResult<ContentDialogResult?>(null);
            }

            return _dialogCoordinator.TryShowAsync(
                dialogName: dialogName,
                canShow: !_disposed && IsLoaded && XamlRoot is not null,
                showDialogAsync: () =>
                {
                    dialog.XamlRoot ??= XamlRoot;
                    return dialog.ShowAsync().AsTask();
                },
                prepareDialog: prepareDialog,
                onClosed: onClosed,
                logError: (message, ex) => Logger.LogError(message, ex));
        }

        private async void NewRemappingBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!IsServiceRunning)
            {
                return;
            }

            await ShowRemappingDialogAsync(() =>
            {
                _isEditMode = false;
                _editingItem = null;
                UnifiedMappingControl.Reset();
                RemappingDialog.Title = ResourceHelper.GetString("RemappingDialog/Title");
            });
        }

        private async void RemappingsList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (!IsServiceRunning || e.ClickedItem is not Remapping remapping)
            {
                return;
            }

            await ShowRemappingDialogAsync(() =>
            {
                _isEditMode = true;
                _editingItem = new EditingItem
                {
                    Type = EditingItem.ItemType.Remapping,
                    Item = remapping,
                    OriginalTriggerKeys = remapping.Shortcut.ToList(),
                    AppName = remapping.AppName,
                    IsAllApps = remapping.IsAllApps,
                };

                UnifiedMappingControl.Reset();
                UnifiedMappingControl.SetTriggerKeys(remapping.Shortcut.ToList());
                UnifiedMappingControl.SetActionType(UnifiedMappingControl.ActionType.KeyOrShortcut);
                UnifiedMappingControl.SetActionKeys(remapping.RemappedKeys.ToList());
                UnifiedMappingControl.SetAppSpecific(!remapping.IsAllApps, remapping.AppName);
                UnifiedMappingControl.SetCondition(remapping.Condition);
                RemappingDialog.Title = ResourceHelper.GetString("RemappingDialog_TitleEdit");
            });
        }

        private async void DisabledList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (!IsServiceRunning || e.ClickedItem is not Remapping disabledMapping)
            {
                return;
            }

            await ShowRemappingDialogAsync(() =>
            {
                _isEditMode = true;
                _editingItem = new EditingItem
                {
                    Type = EditingItem.ItemType.Remapping,
                    Item = disabledMapping,
                    OriginalTriggerKeys = disabledMapping.Shortcut.ToList(),
                    AppName = disabledMapping.AppName,
                    IsAllApps = disabledMapping.IsAllApps,
                };

                UnifiedMappingControl.Reset();
                UnifiedMappingControl.SetTriggerKeys(disabledMapping.Shortcut.ToList());
                UnifiedMappingControl.SetActionType(UnifiedMappingControl.ActionType.Disable);
                UnifiedMappingControl.SetAppSpecific(!disabledMapping.IsAllApps, disabledMapping.AppName);
                UnifiedMappingControl.SetCondition(disabledMapping.Condition);
                RemappingDialog.Title = ResourceHelper.GetString("RemappingDialog_TitleEdit");
            });
        }

        private async void TextMappingsList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (!IsServiceRunning || e.ClickedItem is not TextMapping textMapping)
            {
                return;
            }

            await ShowRemappingDialogAsync(() =>
            {
                _isEditMode = true;
                _editingItem = new EditingItem
                {
                    Type = EditingItem.ItemType.TextMapping,
                    Item = textMapping,
                    OriginalTriggerKeys = textMapping.Shortcut.ToList(),
                    AppName = textMapping.AppName,
                    IsAllApps = textMapping.IsAllApps,
                };

                UnifiedMappingControl.Reset();
                UnifiedMappingControl.SetTriggerKeys(textMapping.Shortcut.ToList());
                UnifiedMappingControl.SetActionType(UnifiedMappingControl.ActionType.Text);
                UnifiedMappingControl.SetTextContent(textMapping.Text);
                UnifiedMappingControl.SetAppSpecific(!textMapping.IsAllApps, textMapping.AppName);
                RemappingDialog.Title = ResourceHelper.GetString("RemappingDialog_TitleEdit");
            });
        }

        private async void ProgramShortcutsList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (!IsServiceRunning || e.ClickedItem is not ProgramShortcut programShortcut)
            {
                return;
            }

            await ShowRemappingDialogAsync(() =>
            {
                _isEditMode = true;
                _editingItem = new EditingItem
                {
                    Type = EditingItem.ItemType.ProgramShortcut,
                    Item = programShortcut,
                    OriginalTriggerKeys = programShortcut.Shortcut.ToList(),
                    AppName = programShortcut.AppName,
                    IsAllApps = programShortcut.IsAllApps,
                };

                UnifiedMappingControl.Reset();
                UnifiedMappingControl.SetTriggerKeys(programShortcut.Shortcut.ToList());
                UnifiedMappingControl.SetActionType(UnifiedMappingControl.ActionType.OpenApp);
                UnifiedMappingControl.SetProgramPath(programShortcut.AppToRun);
                UnifiedMappingControl.SetProgramArgs(programShortcut.Args);

                if (!string.IsNullOrEmpty(programShortcut.Id) &&
                    SettingsManager.EditorSettings.ShortcutSettingsDictionary.TryGetValue(programShortcut.Id, out var settings))
                {
                    var mapping = settings.Shortcut;
                    UnifiedMappingControl.SetStartInDirectory(mapping.StartInDirectory);
                    UnifiedMappingControl.SetElevationLevel(mapping.Elevation);
                    UnifiedMappingControl.SetVisibility(mapping.Visibility);
                    UnifiedMappingControl.SetIfRunningAction(mapping.IfRunningAction);
                }

                UnifiedMappingControl.SetAppSpecific(!programShortcut.IsAllApps, programShortcut.AppName);
                RemappingDialog.Title = ResourceHelper.GetString("RemappingDialog_TitleEdit");
            });
        }

        private async void UrlShortcutsList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (!IsServiceRunning || e.ClickedItem is not URLShortcut urlShortcut)
            {
                return;
            }

            await ShowRemappingDialogAsync(() =>
            {
                _isEditMode = true;
                _editingItem = new EditingItem
                {
                    Type = EditingItem.ItemType.UrlShortcut,
                    Item = urlShortcut,
                    OriginalTriggerKeys = urlShortcut.Shortcut.ToList(),
                    AppName = urlShortcut.AppName,
                    IsAllApps = urlShortcut.IsAllApps,
                };

                UnifiedMappingControl.Reset();
                UnifiedMappingControl.SetTriggerKeys(urlShortcut.Shortcut.ToList());
                UnifiedMappingControl.SetActionType(UnifiedMappingControl.ActionType.OpenUrl);
                UnifiedMappingControl.SetUrl(urlShortcut.URL);
                UnifiedMappingControl.SetAppSpecific(!urlShortcut.IsAllApps, urlShortcut.AppName);
                RemappingDialog.Title = ResourceHelper.GetString("RemappingDialog_TitleEdit");
            });
        }

        private Task ShowRemappingDialogAsync(Action prepareDialog)
        {
            void PrepareRemappingDialog()
            {
                prepareDialog();

                // Capture the target profile now and show it: the dialog saves into this profile only.
                // Done here, once the coordinator lets the dialog open, so a refused second request
                // cannot change the profile of the dialog that is already open.
                _dialogTarget = MappingDialogTarget.Capture(_mappingService?.ConfigurationName);
                string? targetProfile = _dialogTarget.Profile;
                RemappingDialogProfileText.Text = string.IsNullOrEmpty(targetProfile)
                    ? string.Empty
                    : string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(ResourceHelper.GetString("RemappingDialogProfile_Format")), targetProfile);
                RemappingDialogProfileText.Visibility = string.IsNullOrEmpty(targetProfile) ? Visibility.Collapsed : Visibility.Visible;

                RemappingDialog.PrimaryButtonClick += RemappingDialog_PrimaryButtonClick;
                UnifiedMappingControl.ValidationStateChanged += UnifiedMappingControl_ValidationStateChanged;
                RemappingDialog.IsPrimaryButtonEnabled = UnifiedMappingControl.IsInputComplete();
            }

            void CleanupRemappingDialog()
            {
                _isEditMode = false;
                _editingItem = null;
                _dialogTarget = null;
                UnifiedMappingControl.ValidationStateChanged -= UnifiedMappingControl_ValidationStateChanged;
                try
                {
                    RemappingDialog.PrimaryButtonClick -= RemappingDialog_PrimaryButtonClick;
                }
                finally
                {
                    KeyboardHookHelper.Instance.CleanupHook();
                }
            }

            return TryShowDialogAsync(
                RemappingDialog,
                nameof(RemappingDialog),
                PrepareRemappingDialog,
                CleanupRemappingDialog);
        }

        // Whether the profile the dialog was opened for is still the one the editor shows and the
        // engine has active. Duplicate checks run against the editor's current profile, so they are
        // only meaningful while this holds.
        private bool IsDialogTargetCurrent() =>
            _mappingService != null &&
            _dialogTarget != null &&
            _dialogTarget.CanSave(_mappingService.ConfigurationName, ProfileManager.GetActiveProfile());

        private void ShowDialogProfileChanged() =>
            UnifiedMappingControl.ShowValidationError(
                ResourceHelper.GetString("Error_ProfileChanged_Title"),
                string.Format(
                    CultureInfo.CurrentCulture,
                    CompositeFormat.Parse(ResourceHelper.GetString("Error_ProfileChanged_Format")),
                    _dialogTarget?.Profile,
                    ProfileManager.GetActiveProfile()));

        // The editor was just rebuilt for the active profile (a switch, or a reload after a
        // restore). If the add/edit dialog is open, evaluate it again, so a "Profile changed" message
        // and a disabled Save clear as soon as the dialog's profile is active again (and appear as
        // soon as it is not), without the user having to change an input first.
        private void RevalidateOpenRemappingDialog()
        {
            if (_dialogTarget == null)
            {
                return;
            }

            if (IsDialogTargetCurrent())
            {
                UnifiedMappingControl.HideValidationMessage();
            }

            UnifiedMappingControl_ValidationStateChanged(this, EventArgs.Empty);
        }

        private void UnifiedMappingControl_ValidationStateChanged(object? sender, EventArgs e)
        {
            if (!UnifiedMappingControl.IsInputComplete())
            {
                RemappingDialog.IsPrimaryButtonEnabled = false;
                return;
            }

            if (_mappingService != null && !IsDialogTargetCurrent())
            {
                ShowDialogProfileChanged();
                RemappingDialog.IsPrimaryButtonEnabled = false;
                return;
            }

            if (_mappingService != null)
            {
                List<string> triggerKeys = UnifiedMappingControl.GetTriggerKeys();
                if (triggerKeys?.Count > 0)
                {
                    ValidationErrorType error = ValidateMapping(UnifiedMappingControl.CurrentActionType, triggerKeys);
                    if (error != ValidationErrorType.NoError)
                    {
                        UnifiedMappingControl.ShowValidationErrorFromType(error);
                        RemappingDialog.IsPrimaryButtonEnabled = false;
                        return;
                    }
                }
            }

            UnifiedMappingControl.HideValidationMessage();
            RemappingDialog.IsPrimaryButtonEnabled = true;
        }

        #endregion

        #region Save Logic

        private void RemappingDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            UnifiedMappingControl.HideValidationMessage();

            RefreshServiceStatus();
            if (!IsServiceRunning)
            {
                UnifiedMappingControl.ShowValidationError(
                    ResourceHelper.GetString("ServiceDownBanner/Title"),
                    ResourceHelper.GetString("ServiceDownBanner/Message"));
                args.Cancel = true;
                return;
            }

            if (_mappingService == null)
            {
                Logger.LogError("Mapping service is null, cannot save mapping");
                UnifiedMappingControl.ShowValidationError(ResourceHelper.GetString("Error_MappingServiceUnavailable_Title"), ResourceHelper.GetString("Error_MappingServiceUnavailable_Message"));
                args.Cancel = true;
                return;
            }

            // Checked before validation: the duplicate checks would otherwise run against the profile
            // that is active now instead of the one the dialog was opened for.
            if (!IsDialogTargetCurrent())
            {
                ShowDialogProfileChanged();
                args.Cancel = true;
                return;
            }

            try
            {
                List<string> triggerKeys = UnifiedMappingControl.GetTriggerKeys();

                if (triggerKeys == null || triggerKeys.Count == 0)
                {
                    UnifiedMappingControl.ShowValidationErrorFromType(ValidationErrorType.EmptyOriginalKeys);
                    args.Cancel = true;
                    return;
                }

                ValidationErrorType validationError = ValidateMapping(UnifiedMappingControl.CurrentActionType, triggerKeys);
                if (validationError != ValidationErrorType.NoError)
                {
                    UnifiedMappingControl.ShowValidationErrorFromType(validationError);
                    args.Cancel = true;
                    return;
                }

                switch (SaveMappingTransaction(triggerKeys))
                {
                    case MappingSaveResult.Saved:
                        LoadAllMappings();
                        break;

                    case MappingSaveResult.ProfileChanged:
                        ShowDialogProfileChanged();
                        args.Cancel = true;
                        break;

                    default:
                        UnifiedMappingControl.ShowValidationError(ResourceHelper.GetString("Error_SaveFailed_Title"), ResourceHelper.GetString("Error_SaveFailed_Message"));
                        args.Cancel = true;
                        break;
                }
            }
            catch (NotImplementedException ex)
            {
                UnifiedMappingControl.ShowValidationError(ResourceHelper.GetString("Error_NotImplemented_Title"), ex.Message);
                args.Cancel = true;
            }
            catch (Exception ex)
            {
                Logger.LogError("Error saving mapping: " + ex.Message);
                KeyboardManagerTelemetryHelper.TryWriteEvent(
                    new KeyboardManagerErrorEvent("MainPage.RemappingDialog_PrimaryButtonClick", ex));
                UnifiedMappingControl.ShowValidationError(ResourceHelper.GetString("Error_Generic_Title"), ResourceHelper.GetString("Error_Generic_Message") + ex.Message);
                args.Cancel = true;
            }
        }

        private ValidationErrorType ValidateMapping(UnifiedMappingControl.ActionType actionType, List<string> triggerKeys)
        {
            bool isAppSpecific = UnifiedMappingControl.GetIsAppSpecific();
            string appName = UnifiedMappingControl.GetAppName();

            // Identify the row being edited (any mapping type) so validation can exclude it by identity
            // instead of a count tolerance — its Id is its key in ShortcutSettingsDictionary.
            string? editingId = _isEditMode ? (_editingItem?.Item as IToggleableShortcut)?.Id : null;

            return actionType switch
            {
                UnifiedMappingControl.ActionType.KeyOrShortcut => ValidationHelper.ValidateKeyMapping(
                    triggerKeys, UnifiedMappingControl.GetActionKeys(), isAppSpecific, appName, _mappingService!, _isEditMode, editingId, UnifiedMappingControl.GetCondition()),
                UnifiedMappingControl.ActionType.Text => ValidationHelper.ValidateTextMapping(
                    triggerKeys, UnifiedMappingControl.GetTextContent(), isAppSpecific, appName, _mappingService!, _isEditMode, editingId),
                UnifiedMappingControl.ActionType.OpenUrl => ValidationHelper.ValidateUrlMapping(
                    triggerKeys, UnifiedMappingControl.GetUrl(), isAppSpecific, appName, _mappingService!, _isEditMode, editingId),
                UnifiedMappingControl.ActionType.OpenApp => ValidationHelper.ValidateAppMapping(
                    triggerKeys, UnifiedMappingControl.GetProgramPath(), isAppSpecific, appName, _mappingService!, _isEditMode, editingId),
                UnifiedMappingControl.ActionType.Disable => ValidationHelper.ValidateDisableMapping(
                    triggerKeys, isAppSpecific, appName, _mappingService!, _isEditMode, editingId, UnifiedMappingControl.GetCondition()),
                _ => ValidationErrorType.NoError,
            };
        }

        private MappingSaveResult SaveMappingTransaction(List<string> triggerKeys)
        {
            if (_mappingService == null || _dialogTarget == null)
            {
                return MappingSaveResult.Failed;
            }

            using FileStream? transactionLock = TryBeginMappingTransaction("MainPage.SaveMappingTransaction");
            if (transactionLock is null)
            {
                return MappingSaveResult.Failed;
            }

            KeyboardMappingService? originalService = null;
            KeyboardMappingService? candidateService = null;
            bool candidateSaveAttempted = false;
            try
            {
                originalService = new KeyboardMappingService();
                candidateService = new KeyboardMappingService();
                KeyboardMappingService original = originalService;
                KeyboardMappingService candidate = candidateService;
                KeyboardMappingService editorService = _mappingService;
                string? persistedProfile = null;
                ShortcutKeyMapping? savedMapping = null;
                ShortcutKeyMapping? replacedActiveMapping = null;
                bool verifyFailed = false;

                // Both services load the profile that is active now. The target check runs before
                // the write step: otherwise an add would land in the new profile, and an edit would
                // briefly rewrite the new profile's config (and make the engine reload it) before
                // failing.
                MappingSaveResult result = _dialogTarget.Save(
                    editorService.ConfigurationName,
                    original.ConfigurationName,
                    candidate.ConfigurationName,
                    Write,
                    () => persistedProfile);

                if (result == MappingSaveResult.ProfileChanged)
                {
                    Logger.LogWarning($"Remapping not saved: the dialog was opened for profile '{_dialogTarget.Profile}', but '{ProfileManager.GetActiveProfile()}' is active now.");
                    return result;
                }

                if (result != MappingSaveResult.Saved)
                {
                    // Not for ProfileChanged above: a verify that fails because the engine switched
                    // profiles in between is an expected outcome, not an error.
                    if (verifyFailed)
                    {
                        KeyboardManagerTelemetryHelper.TryWriteEvent(
                            new KeyboardManagerErrorEvent("MainPage.SaveMappingTransaction", 0u, "SaveSettingsFailed"));
                    }

                    return result;
                }

                KeyboardMappingService previousService = _mappingService;
                _mappingService = candidateService;
                candidateService = null;
                previousService.Dispose();

                if (savedMapping is not null)
                {
                    MarkRemapCountTelemetryDirty(savedMapping);
                }

                if (replacedActiveMapping is not null)
                {
                    MarkRemapCountTelemetryDirty(replacedActiveMapping);
                }

                return MappingSaveResult.Saved;

                // The write step. Runs only once the target check above has passed.
                MappingWriteResult Write()
                {
                    if (!editorService.HasSameMappings(original) ||
                        !original.HasSameMappings(candidate))
                    {
                        return MappingWriteResult.Failed;
                    }

                    string? replacingId = null;
                    bool exactMatch = false;

                    if (_isEditMode)
                    {
                        if (_editingItem?.Item is not IToggleableShortcut existingMapping ||
                            string.IsNullOrEmpty(existingMapping.Id) ||
                            !SettingsManager.EditorSettings.ShortcutSettingsDictionary.TryGetValue(existingMapping.Id, out ShortcutSettings? existingSettings))
                        {
                            return MappingWriteResult.Failed;
                        }

                        replacingId = existingMapping.Id;
                        exactMatch = existingSettings.Shortcut.ExactMatch;
                        if (existingSettings.IsActive)
                        {
                            if (!DeleteMapping(candidate, existingSettings.Shortcut))
                            {
                                return MappingWriteResult.Failed;
                            }

                            replacedActiveMapping = existingSettings.Shortcut;
                        }
                    }

                    ShortcutKeyMapping? replacementMapping = CreateShortcutKeyMapping(candidate, triggerKeys, exactMatch);
                    if (replacementMapping == null ||
                        HasDuplicateEditorMapping(replacementMapping, replacingId) ||
                        !AddMapping(candidate, replacementMapping))
                    {
                        return MappingWriteResult.Failed;
                    }

                    candidateSaveAttempted = true;
                    if (!candidate.SaveSettingsAndVerify(out persistedProfile))
                    {
                        RestoreOriginalMappingSettings(original);
                        verifyFailed = true;
                        return MappingWriteResult.VerifyFailed;
                    }

                    if (!SettingsManager.TryCommitShortcutKeyMapping(replacementMapping, replacingId, candidate.ConfigurationName))
                    {
                        RestoreOriginalMappingSettings(original);
                        KeyboardManagerTelemetryHelper.TryWriteEvent(
                            new KeyboardManagerErrorEvent("MainPage.SaveMappingTransaction", 0u, "CommitMetadataFailed"));
                        return MappingWriteResult.Failed;
                    }

                    savedMapping = replacementMapping;
                    return MappingWriteResult.Written;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("Error saving mapping transaction: " + ex.Message);
                if (candidateSaveAttempted && originalService != null)
                {
                    RestoreOriginalMappingSettings(originalService);
                }

                KeyboardManagerTelemetryHelper.TryWriteEvent(new KeyboardManagerErrorEvent("MainPage.SaveMappingTransaction", ex));
                return MappingSaveResult.Failed;
            }
            finally
            {
                candidateService?.Dispose();
                originalService?.Dispose();
            }
        }

        private ShortcutKeyMapping? CreateShortcutKeyMapping(KeyboardMappingService mappingService, List<string> triggerKeys, bool exactMatch)
        {
            string? originalKeys = GetKeyCodes(mappingService, triggerKeys);
            if (string.IsNullOrEmpty(originalKeys))
            {
                return null;
            }

            var mapping = new ShortcutKeyMapping
            {
                OriginalKeys = originalKeys,
                ExactMatch = exactMatch,
                TargetApp = UnifiedMappingControl.GetIsAppSpecific() ? UnifiedMappingControl.GetAppName() : string.Empty,
            };

            switch (UnifiedMappingControl.CurrentActionType)
            {
                case UnifiedMappingControl.ActionType.KeyOrShortcut:
                    mapping.OperationType = ShortcutOperationType.RemapShortcut;
                    mapping.TargetKeys = GetKeyCodes(mappingService, UnifiedMappingControl.GetActionKeys()) ?? string.Empty;

                    // The dual-key condition (Always / Alone-tap) only applies to a single-key trigger;
                    // the control returns Always when the toggle is hidden for multi-key shortcuts.
                    mapping.Condition = UnifiedMappingControl.GetCondition();
                    break;

                case UnifiedMappingControl.ActionType.Text:
                    mapping.OperationType = ShortcutOperationType.RemapText;
                    mapping.TargetText = UnifiedMappingControl.GetTextContent();
                    break;

                case UnifiedMappingControl.ActionType.OpenUrl:
                    mapping.OperationType = ShortcutOperationType.OpenUri;
                    mapping.UriToOpen = UnifiedMappingControl.GetUrl();
                    break;

                case UnifiedMappingControl.ActionType.OpenApp:
                    mapping.OperationType = ShortcutOperationType.RunProgram;
                    mapping.ProgramPath = UnifiedMappingControl.GetProgramPath();
                    mapping.ProgramArgs = UnifiedMappingControl.GetProgramArgs();
                    mapping.StartInDirectory = UnifiedMappingControl.GetStartInDirectory();
                    mapping.IfRunningAction = UnifiedMappingControl.GetIfRunningAction();
                    mapping.Visibility = UnifiedMappingControl.GetVisibility();
                    mapping.Elevation = UnifiedMappingControl.GetElevationLevel();
                    break;

                case UnifiedMappingControl.ActionType.Disable:
                    mapping.OperationType = ShortcutOperationType.RemapShortcut;
                    mapping.TargetKeys = VkDisabledString;

                    // A single-key disable can also be "alone" (tapping alone does nothing while the key
                    // still works in combination); preserve the condition so it routes to the alone table.
                    mapping.Condition = UnifiedMappingControl.GetCondition();
                    break;

                case UnifiedMappingControl.ActionType.MouseClick:
                    throw new NotImplementedException("Mouse click remapping is not yet supported.");

                default:
                    return null;
            }

            return string.IsNullOrEmpty(mapping.TargetKeys) &&
                     mapping.OperationType is not ShortcutOperationType.RunProgram and not ShortcutOperationType.OpenUri and not ShortcutOperationType.RemapText
                ? null
                : mapping;
        }

        private static string? GetKeyCodes(KeyboardMappingService mappingService, IEnumerable<string> keyNames)
        {
            var keyCodes = keyNames.Select(mappingService.GetKeyCodeFromName).ToList();
            return keyCodes.Count == 0 || keyCodes.Any(keyCode => keyCode == 0)
                ? null
                : string.Join(";", keyCodes.Select(keyCode => keyCode.ToString(CultureInfo.InvariantCulture)));
        }

        private static bool AddMapping(KeyboardMappingService mappingService, ShortcutKeyMapping mapping)
        {
            string[] originalKeys = mapping.OriginalKeys.Split(';', StringSplitOptions.RemoveEmptyEntries);
            if (originalKeys.Length == 0)
            {
                return false;
            }

            if (mapping.OperationType == ShortcutOperationType.RemapText && originalKeys.Length == 1)
            {
                return int.TryParse(originalKeys[0], out int originalKey) &&
                       mappingService.AddSingleKeyToTextMapping(originalKey, mapping.TargetText);
            }

            if (mapping.OperationType == ShortcutOperationType.RemapShortcut && originalKeys.Length == 1)
            {
                if (!int.TryParse(originalKeys[0], out int originalKey))
                {
                    return false;
                }

                // Route "alone" (dual-key tap) single-key remaps to the separate alone table so the
                // key still passes through as a modifier when held in combination.
                bool isAlone = mapping.Condition == SingleKeyRemapCondition.Alone;
                if (mapping.TargetKeys.Contains(';'))
                {
                    return isAlone
                        ? mappingService.AddSingleKeyAloneMapping(originalKey, mapping.TargetKeys)
                        : mappingService.AddSingleKeyMapping(originalKey, mapping.TargetKeys);
                }

                if (!int.TryParse(mapping.TargetKeys, out int targetKey))
                {
                    return false;
                }

                return isAlone
                    ? mappingService.AddSingleKeyAloneMapping(originalKey, targetKey)
                    : mappingService.AddSingleKeyMapping(originalKey, targetKey);
            }

            return mappingService.AddShortcutMapping(mapping);
        }

        private static bool DeleteMapping(KeyboardMappingService mappingService, ShortcutKeyMapping mapping)
        {
            string[] originalKeys = mapping.OriginalKeys.Split(';', StringSplitOptions.RemoveEmptyEntries);
            if (originalKeys.Length == 0)
            {
                return false;
            }

            if (mapping.OperationType == ShortcutOperationType.RemapText && originalKeys.Length == 1)
            {
                return int.TryParse(originalKeys[0], out int originalKey) && mappingService.DeleteSingleKeyToTextMapping(originalKey);
            }

            if (mapping.OperationType == ShortcutOperationType.RemapShortcut && originalKeys.Length == 1)
            {
                if (!int.TryParse(originalKeys[0], out int originalKey))
                {
                    return false;
                }

                // Delete from whichever table the remap lives in, matching how it was added.
                return mapping.Condition == SingleKeyRemapCondition.Alone
                    ? mappingService.DeleteSingleKeyAloneMapping(originalKey)
                    : mappingService.DeleteSingleKeyMapping(originalKey);
            }

            return mappingService.DeleteShortcutMapping(mapping.OriginalKeys, mapping.TargetApp);
        }

        private static bool HasDuplicateEditorMapping(ShortcutKeyMapping replacementMapping, string? replacingId) =>
            DuplicateMappingHelper.HasDuplicateEditorMapping(
                SettingsManager.EditorSettings.ShortcutSettingsDictionary,
                replacementMapping,
                replacingId,
                KeyboardManagerInterop.AreShortcutsEqual);

        private static void RestoreOriginalMappingSettings(KeyboardMappingService originalService)
        {
            if (!originalService.SaveSettingsAndVerify())
            {
                Logger.LogError("Failed to restore the original mapping settings after a transaction failure.");
                KeyboardManagerTelemetryHelper.TryWriteEvent(
                    new KeyboardManagerErrorEvent("MainPage.RestoreOriginalMappingSettings", 0u, "RestoreSettingsFailed"));
            }
        }

        private bool DeleteMultiKeyMapping(List<string> originalKeys, string targetApp = "")
        {
            string originalKeysString = string.Join(";", originalKeys.Select(k => _mappingService!.GetKeyCodeFromName(k).ToString(CultureInfo.InvariantCulture)));
            return _mappingService!.DeleteShortcutMapping(originalKeysString, targetApp);
        }

        #endregion

        #region Delete Handlers

        private async void DeleteMapping_Click(object sender, RoutedEventArgs e)
        {
            if (!IsServiceRunning || sender is not MenuFlyoutItem menuFlyoutItem || _mappingService == null)
            {
                return;
            }

            // Capture the row and the profile BEFORE the confirmation is shown. An engine-driven profile
            // switch can rebuild the list while the dialog is open; the recycled menu item's Tag then
            // points at the row of the new profile in the same position, and reading it after the
            // await deleted that row instead.
            object? target = menuFlyoutItem.Tag;
            string profileAtOpen = _mappingService.ConfigurationName;

            ContentDialogResult? result = await TryShowDialogAsync(
                DeleteConfirmationDialog,
                nameof(DeleteConfirmationDialog));
            if (result != ContentDialogResult.Primary)
            {
                return;
            }

            RefreshServiceStatus();
            if (_disposed || !IsServiceRunning || _mappingService == null)
            {
                return;
            }

            if (!IsStillEditingProfile(profileAtOpen))
            {
                Logger.LogWarning("Delete cancelled: the active profile changed while the confirmation was open.");
                return;
            }

            try
            {
                switch (target)
                {
                    case Remapping remapping:
                        HandleRemappingDelete(remapping);
                        RefreshAppFilterOptions();
                        ApplyFilter();
                        break;

                    case IToggleableShortcut shortcut:
                        HandleShortcutDelete(shortcut);
                        LoadAllMappings();
                        break;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("Error deleting mapping: " + ex.Message);
                KeyboardManagerTelemetryHelper.TryWriteEvent(
                    new KeyboardManagerErrorEvent("MainPage.DeleteMapping_Click", ex));
            }
        }

        // True when the editor is still showing the profile a confirmation dialog was opened for.
        private bool IsStillEditingProfile(string profileAtOpen) =>
            _mappingService != null &&
            string.Equals(_mappingService.ConfigurationName, profileAtOpen, StringComparison.OrdinalIgnoreCase);

        private void HandleRemappingDelete(Remapping remapping)
        {
            if (DeleteMappingTransaction(remapping.Id))
            {
                LoadRemappings();
            }
            else
            {
                Logger.LogWarning($"Failed to delete remapping: {string.Join("+", remapping.Shortcut)}");
            }
        }

        private void HandleShortcutDelete(IToggleableShortcut shortcut)
        {
            if (!DeleteMappingTransaction(shortcut.Id))
            {
                Logger.LogWarning($"Failed to delete mapping: {string.Join("+", shortcut.Shortcut)}");
            }
        }

        #endregion

        #region Toggle Switch Handlers

        private void ToggleSwitch_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingToggle ||
                sender is not ToggleSwitch toggleSwitch ||
                toggleSwitch.DataContext is not IToggleableShortcut shortcut ||
                _mappingService == null)
            {
                return;
            }

            // Only act on a genuine user toggle, where the control's new state diverges from the model.
            // ListView container recycling (heavy during filtering, bulk-delete reloads and scrolling of a
            // long list) re-applies the OneTime IsOn binding to the recycled-in item, which also raises
            // Toggled. Without this guard those spurious events call Enable/DisableShortcut, whose
            // non-idempotent ToggleShortcutKeyMappingActiveState flips the wrong entry's persisted active
            // state — making unrelated mappings silently turn OFF.
            if (toggleSwitch.IsOn == shortcut.IsActive)
            {
                return;
            }

            // The check above is not enough when the list is rebuilt with other rows, for example after
            // the active profile changed. A reused container gets the new row's IsOn through x:Bind
            // before its content, and so its DataContext, is the new row. Toggled is then raised with the
            // previous row in DataContext, and the two values differ like after a user toggle. The list
            // already knows which row the container is for, so an event for another row is not the user's.
            if (RowOfContainer(toggleSwitch) is object row && !ReferenceEquals(row, shortcut))
            {
                return;
            }

            RefreshServiceStatus();
            if (!IsServiceRunning)
            {
                RestoreToggleState(toggleSwitch, shortcut.IsActive);
                return;
            }

            try
            {
                bool desiredState = toggleSwitch.IsOn;
                if (!SetMappingActiveStateTransaction(shortcut.Id, desiredState))
                {
                    RestoreToggleState(toggleSwitch, shortcut.IsActive);
                    Logger.LogWarning($"Failed to set mapping active state to {desiredState}.");
                    return;
                }

                shortcut.IsActive = desiredState;
            }
            catch (Exception ex)
            {
                RestoreToggleState(toggleSwitch, shortcut.IsActive);
                Logger.LogError("Error toggling shortcut active state: " + ex.Message);
                KeyboardManagerTelemetryHelper.TryWriteEvent(
                    new KeyboardManagerErrorEvent("MainPage.ToggleSwitch_Toggled", ex));
            }
        }

        // The row the list shows in the container that holds this element. Null when the element is
        // not inside a list item, or the list has no row for the container; the caller then handles
        // the event as before.
        private static object? RowOfContainer(DependencyObject element)
        {
            for (DependencyObject? current = element; current is not null; current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
            {
                if (current is ListViewItem container)
                {
                    return ItemsControl.ItemsControlFromItemContainer(container)?.ItemFromContainer(container);
                }
            }

            return null;
        }

        private void RestoreToggleState(ToggleSwitch toggleSwitch, bool isActive)
        {
            _isUpdatingToggle = true;
            try
            {
                toggleSwitch.IsOn = isActive;
            }
            finally
            {
                _isUpdatingToggle = false;
            }
        }

        private bool DeleteMappingTransaction(string mappingId)
        {
            using FileStream? transactionLock = TryBeginMappingTransaction("MainPage.DeleteMappingTransaction");
            if (transactionLock is null)
            {
                return false;
            }

            if (!SettingsManager.EditorSettings.ShortcutSettingsDictionary.TryGetValue(mappingId, out ShortcutSettings? settings))
            {
                return false;
            }

            if (!settings.IsActive)
            {
                // A turned-off row is not in the native config, so only the editor's metadata changes.
                // Remove it from the profile the editor is showing: the engine may have auto-switched
                // a moment ago (the editor follows after a short debounce), and the live active profile
                // would then be another one.
                if (!SettingsManager.TryRemoveShortcutKeyMapping(mappingId, _mappingService?.ConfigurationName))
                {
                    KeyboardManagerTelemetryHelper.TryWriteEvent(
                        new KeyboardManagerErrorEvent("MainPage.DeleteMappingTransaction", 0u, "CommitMetadataFailed"));
                    return false;
                }

                return true;
            }

            bool deleted = ExecuteMappingTransaction(
                candidate => DeleteMapping(candidate, settings.Shortcut),
                profileName => SettingsManager.TryRemoveShortcutKeyMapping(mappingId, profileName),
                "MainPage.DeleteMappingTransaction");

            if (deleted)
            {
                MarkRemapCountTelemetryDirty(settings.Shortcut);
            }

            return deleted;
        }

        private bool SetMappingActiveStateTransaction(string mappingId, bool isActive)
        {
            using FileStream? transactionLock = TryBeginMappingTransaction("MainPage.SetMappingActiveStateTransaction");
            if (transactionLock is null)
            {
                return false;
            }

            if (!SettingsManager.EditorSettings.ShortcutSettingsDictionary.TryGetValue(mappingId, out ShortcutSettings? settings))
            {
                return false;
            }

            if (settings.IsActive == isActive)
            {
                return true;
            }

            bool updated = ExecuteMappingTransaction(
                candidate => isActive ? AddMapping(candidate, settings.Shortcut) : DeleteMapping(candidate, settings.Shortcut),
                profileName => SettingsManager.TrySetShortcutKeyMappingActiveState(mappingId, isActive, profileName),
                "MainPage.SetMappingActiveStateTransaction");

            if (updated)
            {
                MarkRemapCountTelemetryDirty(settings.Shortcut);
            }

            return updated;
        }

        private static FileStream? TryBeginMappingTransaction(string operationName)
        {
            FileStream? transactionLock = SettingsManager.TryAcquireMappingTransactionLock();
            if (transactionLock is null)
            {
                KeyboardManagerTelemetryHelper.TryWriteEvent(
                    new KeyboardManagerErrorEvent(operationName, 0u, "TransactionLockTimeout"));
                return null;
            }

            try
            {
                if (!SettingsManager.TryReloadSettings())
                {
                    KeyboardManagerTelemetryHelper.TryWriteEvent(
                        new KeyboardManagerErrorEvent(operationName, 0u, "ReloadSettingsFailed"));
                    return null;
                }

                FileStream acquiredLock = transactionLock;
                transactionLock = null;
                return acquiredLock;
            }
            finally
            {
                transactionLock?.Dispose();
            }
        }

        // commitMetadata receives the profile the candidate service was built against
        // (candidateService.ConfigurationName). The native save lands in that profile's config, so the
        // metadata must be attributed to it too, even if the engine auto-switches in between.
        private bool ExecuteMappingTransaction(
            Func<KeyboardMappingService, bool> updateCandidate,
            Func<string?, bool> commitMetadata,
            string operationName = "MainPage.ExecuteMappingTransaction")
        {
            if (_mappingService == null)
            {
                return false;
            }

            KeyboardMappingService? originalService = null;
            KeyboardMappingService? candidateService = null;
            bool candidateSaveAttempted = false;
            try
            {
                originalService = new KeyboardMappingService();
                candidateService = new KeyboardMappingService();
                if (!_mappingService.HasSameMappings(originalService) ||
                    !originalService.HasSameMappings(candidateService) ||
                    !updateCandidate(candidateService))
                {
                    return false;
                }

                candidateSaveAttempted = true;
                if (!candidateService.SaveSettingsAndVerify())
                {
                    RestoreOriginalMappingSettings(originalService);
                    KeyboardManagerTelemetryHelper.TryWriteEvent(
                        new KeyboardManagerErrorEvent(operationName, 0u, "SaveSettingsFailed"));
                    return false;
                }

                if (!commitMetadata(candidateService.ConfigurationName))
                {
                    RestoreOriginalMappingSettings(originalService);
                    KeyboardManagerTelemetryHelper.TryWriteEvent(
                        new KeyboardManagerErrorEvent(operationName, 0u, "CommitMetadataFailed"));
                    return false;
                }

                KeyboardMappingService previousService = _mappingService;
                _mappingService = candidateService;
                candidateService = null!;
                previousService.Dispose();
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogError("Error applying mapping transaction: " + ex.Message);
                if (candidateSaveAttempted && originalService is not null)
                {
                    RestoreOriginalMappingSettings(originalService);
                }

                KeyboardManagerTelemetryHelper.TryWriteEvent(new KeyboardManagerErrorEvent(operationName, ex));
                return false;
            }
            finally
            {
                candidateService?.Dispose();
                originalService?.Dispose();
            }
        }

        #endregion

        #region Load Methods

        /// <summary>
        /// Settings restore can replace default.json/editorSettings.json while the editor stays open, which
        /// would leave rows with stale mapping ids. Rebuild from disk the way startup does when either changed.
        /// </summary>
        internal void ReloadIfChangedOnDisk()
        {
            if (_mappingService == null)
            {
                return;
            }

            try
            {
                using var current = new KeyboardMappingService();
                if (!_isReloadPending && _mappingService.HasSameMappings(current) && !SettingsManager.HasSettingsChangedOnDisk())
                {
                    return;
                }

                _isReloadPending = true;
                FlushPendingRemapCountTelemetry();

                // Keep the current view if the files are mid-write or locked; the next activation retries.
                // The service the editor settings were reconciled against is the one the page then
                // uses: a second service created afterwards could already be for another profile.
                KeyboardMappingService? loaded = SettingsManager.TryLoadActiveProfile();
                if (loaded == null)
                {
                    return;
                }

                // An open edit dialog targets a row id that may no longer exist.
                if (_isEditMode && _dialogCoordinator.IsDialogOpen)
                {
                    RemappingDialog.Hide();
                }

                KeyboardMappingService previousService = _mappingService;
                _mappingService = loaded;
                previousService.Dispose();
                LoadProfiles();
                LoadAllMappings();
                _isReloadPending = false;
                _activeProfileReloadRetries = 0;
                _activeProfileSlowRetry?.Stop();
                RevalidateOpenRemappingDialog();
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to reload Keyboard Manager mappings after activation: " + ex.Message);
                KeyboardManagerTelemetryHelper.TryWriteEvent(
                    new KeyboardManagerErrorEvent("MainPage.ReloadIfChangedOnDisk", ex));
            }
        }

        // The rows shown are those of the profile this page has loaded, which the editor settings
        // were last reconciled against. That is the active profile except while a live reload is
        // being retried, and then the rows must stay those of the loaded one.
        private string? LoadedProfileForFiltering()
        {
            string? loaded = _mappingService?.ConfigurationName;
            return string.IsNullOrWhiteSpace(loaded) ? SettingsManager.ResolveActiveProfileForFiltering() : loaded;
        }

        private void LoadAllMappings()
        {
            SortOrder = SettingsManager.EditorSettings.SortOrder;
            LoadRemappings();
            LoadTextMappings();
            LoadProgramShortcuts();
            LoadUrlShortcuts();
            RefreshAppFilterOptions();
            ApplyFilter();
        }

        private void UpdateHasAnyMappings()
        {
            bool hasData = _allRemappings.Count > 0 || _allDisabled.Count > 0 || _allTextMappings.Count > 0 || _allProgramShortcuts.Count > 0 || _allUrlShortcuts.Count > 0;
            bool hasVisible = RemappingList.Count > 0 || DisabledList.Count > 0 || TextMappings.Count > 0 || ProgramShortcuts.Count > 0 || UrlShortcuts.Count > 0;

            HasAnyData = hasData;
            MappingState = !hasData ? "Empty" : (hasVisible ? "HasMappings" : "NoResults");
        }

        private void LoadRemappings()
        {
            // Clear first so switching to a profile with no remaps empties the list
            // (rather than leaving the previous profile's entries on screen).
            RemappingList.Clear();
            DisabledList.Clear();

            SettingsManager.EditorSettings.ShortcutsByOperationType.TryGetValue(ShortcutOperationType.RemapShortcut, out var remapShortcutIds);

            _allRemappings.Clear();
            _allDisabled.Clear();

            if (remapShortcutIds == null)
            {
                return;
            }

            string? activeProfile = LoadedProfileForFiltering();
            foreach (var id in remapShortcutIds)
            {
                if (!SettingsManager.EditorSettings.ShortcutSettingsDictionary.TryGetValue(id, out ShortcutSettings? shortcutSettings) ||
                    !SettingsManager.IsMappingInActiveProfile(shortcutSettings, activeProfile))
                {
                    continue;
                }

                ShortcutKeyMapping mapping = shortcutSettings.Shortcut;
                var originalKeyNames = ParseKeyCodes(mapping.OriginalKeys);
                var remappedKeyNames = ParseKeyCodes(mapping.TargetKeys);

                bool isDisabled = mapping.TargetKeys == VkDisabledString;

                var remapping = new Remapping
                {
                    Shortcut = originalKeyNames,
                    RemappedKeys = isDisabled ? new List<string>() : remappedKeyNames,
                    IsAllApps = string.IsNullOrEmpty(mapping.TargetApp),
                    AppName = mapping.TargetApp ?? string.Empty,
                    Id = shortcutSettings.Id,
                    IsActive = shortcutSettings.IsActive,

                    // Round-trip the dual-key condition so the list badge and edit dialog reflect Alone.
                    Condition = mapping.Condition,
                    TriggerKeyCodes = ParseVkCodes(mapping.OriginalKeys),
                    SearchableText = BuildSearchableText(originalKeyNames.Concat(isDisabled ? Enumerable.Empty<string>() : remappedKeyNames).Append(mapping.TargetApp ?? string.Empty)),
                };

                if (isDisabled)
                {
                    _allDisabled.Add(remapping);
                }
                else
                {
                    _allRemappings.Add(remapping);
                }
            }
        }

        private void LoadTextMappings()
        {
            TextMappings.Clear();

            SettingsManager.EditorSettings.ShortcutsByOperationType.TryGetValue(ShortcutOperationType.RemapText, out var remapShortcutIds);

            _allTextMappings.Clear();

            if (remapShortcutIds == null)
            {
                return;
            }

            string? activeProfile = LoadedProfileForFiltering();
            foreach (var id in remapShortcutIds)
            {
                if (!SettingsManager.EditorSettings.ShortcutSettingsDictionary.TryGetValue(id, out ShortcutSettings? shortcutSettings) ||
                    !SettingsManager.IsMappingInActiveProfile(shortcutSettings, activeProfile))
                {
                    continue;
                }

                ShortcutKeyMapping mapping = shortcutSettings.Shortcut;
                var originalKeyNames = ParseKeyCodes(mapping.OriginalKeys);

                _allTextMappings.Add(new TextMapping
                {
                    Shortcut = originalKeyNames,
                    Text = mapping.TargetText,
                    IsAllApps = string.IsNullOrEmpty(mapping.TargetApp),
                    AppName = mapping.TargetApp ?? string.Empty,
                    Id = shortcutSettings.Id,
                    IsActive = shortcutSettings.IsActive,
                    TriggerKeyCodes = ParseVkCodes(mapping.OriginalKeys),
                    SearchableText = BuildSearchableText(originalKeyNames.Append(mapping.TargetText).Append(mapping.TargetApp ?? string.Empty)),
                });
            }
        }

        private void LoadProgramShortcuts()
        {
            ProgramShortcuts.Clear();

            SettingsManager.EditorSettings.ShortcutsByOperationType.TryGetValue(ShortcutOperationType.RunProgram, out var remapShortcutIds);

            _allProgramShortcuts.Clear();

            if (remapShortcutIds == null)
            {
                return;
            }

            string? activeProfile = LoadedProfileForFiltering();
            foreach (var id in remapShortcutIds)
            {
                if (!SettingsManager.EditorSettings.ShortcutSettingsDictionary.TryGetValue(id, out ShortcutSettings? shortcutSettings) ||
                    !SettingsManager.IsMappingInActiveProfile(shortcutSettings, activeProfile))
                {
                    continue;
                }

                ShortcutKeyMapping mapping = shortcutSettings.Shortcut;
                var originalKeyNames = ParseKeyCodes(mapping.OriginalKeys);

                _allProgramShortcuts.Add(new ProgramShortcut
                {
                    Shortcut = originalKeyNames,
                    AppToRun = mapping.ProgramPath,
                    Args = mapping.ProgramArgs,
                    IsActive = shortcutSettings.IsActive,
                    Id = shortcutSettings.Id,
                    IsAllApps = string.IsNullOrEmpty(mapping.TargetApp),
                    AppName = mapping.TargetApp ?? string.Empty,
                    StartInDirectory = mapping.StartInDirectory,
                    Elevation = mapping.Elevation.ToString(),
                    IfRunningAction = mapping.IfRunningAction.ToString(),
                    Visibility = mapping.Visibility.ToString(),
                    TriggerKeyCodes = ParseVkCodes(mapping.OriginalKeys),
                    SearchableText = BuildSearchableText(originalKeyNames.Append(mapping.ProgramPath).Append(mapping.ProgramArgs).Append(mapping.TargetApp ?? string.Empty)),
                });
            }
        }

        private void LoadUrlShortcuts()
        {
            UrlShortcuts.Clear();

            SettingsManager.EditorSettings.ShortcutsByOperationType.TryGetValue(ShortcutOperationType.OpenUri, out var remapShortcutIds);

            _allUrlShortcuts.Clear();

            if (remapShortcutIds == null)
            {
                return;
            }

            string? activeProfile = LoadedProfileForFiltering();
            foreach (var id in remapShortcutIds)
            {
                if (!SettingsManager.EditorSettings.ShortcutSettingsDictionary.TryGetValue(id, out ShortcutSettings? shortcutSettings) ||
                    !SettingsManager.IsMappingInActiveProfile(shortcutSettings, activeProfile))
                {
                    continue;
                }

                ShortcutKeyMapping mapping = shortcutSettings.Shortcut;
                var originalKeyNames = ParseKeyCodes(mapping.OriginalKeys);

                _allUrlShortcuts.Add(new URLShortcut
                {
                    Shortcut = originalKeyNames,
                    URL = mapping.UriToOpen,
                    Id = shortcutSettings.Id,
                    IsActive = shortcutSettings.IsActive,
                    IsAllApps = string.IsNullOrEmpty(mapping.TargetApp),
                    AppName = mapping.TargetApp ?? string.Empty,
                    TriggerKeyCodes = ParseVkCodes(mapping.OriginalKeys),
                    SearchableText = BuildSearchableText(originalKeyNames.Append(mapping.UriToOpen).Append(mapping.TargetApp ?? string.Empty)),
                });
            }
        }

        private List<string> ParseKeyCodes(string keyCodesString)
        {
            return keyCodesString.Split(';')
                .Where(keyCode => int.TryParse(keyCode, out _))
                .Select(keyCode =>
                {
                    int code = int.Parse(keyCode, CultureInfo.InvariantCulture);
                    return _mappingService?.GetKeyDisplayName(code) ?? $"VK {code}";
                })
                .ToList();
        }

        // Parse the raw ";"-separated VK code string into integers (no display-name conversion),
        // so modifier filtering can classify keys by code and stay locale-independent.
        private static List<int> ParseVkCodes(string keyCodesString)
        {
            var codes = new List<int>();
            foreach (var part in keyCodesString.Split(';'))
            {
                if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
                {
                    codes.Add(code);
                }
            }

            return codes;
        }

        // Combine a row's human-readable parts into a single lowercased string for text search.
        private static string BuildSearchableText(IEnumerable<string> parts)
        {
            var sb = new StringBuilder();
            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part))
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }

                sb.Append(part);
            }

            return sb.ToString().ToLowerInvariant();
        }

        #endregion

        #region Filter and Selection

        // Rebuilds the five bound (visible) collections from their backing lists using the active filters.
        private void ApplyFilter()
        {
            RebuildView(_allRemappings, RemappingList);
            RebuildView(_allDisabled, DisabledList);
            RebuildView(_allTextMappings, TextMappings);
            RebuildView(_allProgramShortcuts, ProgramShortcuts);
            RebuildView(_allUrlShortcuts, UrlShortcuts);
            UpdateHasAnyMappings();
        }

        private void RebuildView<T>(List<T> source, ObservableCollection<T> view)
            where T : IToggleableShortcut
        {
            view.Clear();
            foreach (var item in MappingSortHelper.Sort(source.Where(item => RowMatches(item)), _sortOrder))
            {
                view.Add(item);
            }
        }

        private void SortOrder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not RadioMenuFlyoutItem item ||
                item.Tag is not string tag ||
                !Enum.TryParse(tag, out MappingSortOrder selectedOrder) ||
                selectedOrder == _sortOrder)
            {
                return;
            }

            SortOrder = selectedOrder;
            if (!SettingsManager.TrySetSortOrder(selectedOrder))
            {
                Logger.LogWarning($"Failed to persist Keyboard Manager sort order '{selectedOrder}'.");
            }

            ApplyFilter();
        }

        // Returns true when a row passes the active filters. Filter categories combine with AND;
        // the modifier toggles combine with OR (selecting Win + Ctrl shows the Win OR Ctrl layers).
        private bool RowMatches(IToggleableShortcut row)
        {
            if (_filterWin || _filterCtrl || _filterAlt || _filterShift)
            {
                bool modifierMatch =
                    (_filterWin && ContainsAny(row.TriggerKeyCodes, _winVkCodes)) ||
                    (_filterCtrl && ContainsAny(row.TriggerKeyCodes, _ctrlVkCodes)) ||
                    (_filterAlt && ContainsAny(row.TriggerKeyCodes, _altVkCodes)) ||
                    (_filterShift && ContainsAny(row.TriggerKeyCodes, _shiftVkCodes));

                if (!modifierMatch)
                {
                    return false;
                }
            }

            if (_appFilter == GlobalOnlyToken)
            {
                if (!row.IsAllApps)
                {
                    return false;
                }
            }
            else if (_appFilter != null)
            {
                if (row.IsAllApps || !string.Equals(row.AppName, _appFilter, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            if (!string.IsNullOrEmpty(_normalizedSearchText) &&
                row.SearchableText.IndexOf(_normalizedSearchText, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            return true;
        }

        private static bool ContainsAny(IReadOnlyList<int> codes, int[] vkSet)
        {
            for (int i = 0; i < codes.Count; i++)
            {
                if (Array.IndexOf(vkSet, codes[i]) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        // Recomputes the app-filter combo's items from the backing lists, preserving the current selection.
        private void RefreshAppFilterOptions()
        {
            var apps = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            AddApps(_allRemappings, apps);
            AddApps(_allDisabled, apps);
            AddApps(_allTextMappings, apps);
            AddApps(_allProgramShortcuts, apps);
            AddApps(_allUrlShortcuts, apps);

            string? previous = _appFilter;

            _suppressFilterEvents = true;

            AppFilterOptions.Clear();
            AppFilterOptions.Add(ResourceHelper.GetString("FilterApp_AllApps"));
            AppFilterOptions.Add(ResourceHelper.GetString("FilterApp_GlobalOnly"));
            foreach (var app in apps)
            {
                AppFilterOptions.Add(app);
            }

            int index = 0;
            if (previous == GlobalOnlyToken)
            {
                index = 1;
            }
            else if (previous != null)
            {
                int found = AppFilterOptions.IndexOf(previous);
                index = found >= 0 ? found : 0;
            }

            AppFilterCombo.SelectedIndex = index;
            _appFilter = index == 0 ? null : (index == 1 ? GlobalOnlyToken : AppFilterOptions[index]);

            _suppressFilterEvents = false;
        }

        private static void AddApps<T>(List<T> source, SortedSet<string> apps)
            where T : IToggleableShortcut
        {
            foreach (var item in source)
            {
                if (!item.IsAllApps && !string.IsNullOrEmpty(item.AppName))
                {
                    apps.Add(item.AppName);
                }
            }
        }

        private void ModifierFilter_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressFilterEvents)
            {
                return;
            }

            _filterWin = WinFilterToggle.IsChecked == true;
            _filterCtrl = CtrlFilterToggle.IsChecked == true;
            _filterAlt = AltFilterToggle.IsChecked == true;
            _filterShift = ShiftFilterToggle.IsChecked == true;
            ApplyFilter();
        }

        private void AppFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressFilterEvents)
            {
                return;
            }

            int index = AppFilterCombo.SelectedIndex;
            _appFilter = index <= 0 ? null : (index == 1 ? GlobalOnlyToken : AppFilterOptions[index]);
            ApplyFilter();
        }

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _suppressFilterEvents = true;

            SearchText = string.Empty;
            WinFilterToggle.IsChecked = false;
            CtrlFilterToggle.IsChecked = false;
            AltFilterToggle.IsChecked = false;
            ShiftFilterToggle.IsChecked = false;
            AppFilterCombo.SelectedIndex = 0;

            _filterWin = false;
            _filterCtrl = false;
            _filterAlt = false;
            _filterShift = false;
            _appFilter = null;

            _suppressFilterEvents = false;

            ApplyFilter();
        }

        private void SelectionModeButton_Click(object sender, RoutedEventArgs e)
        {
            bool entering = !IsSelectionMode;

            // When leaving selection mode, clear the selection while the lists are still in Multiple
            // mode. ListView.SelectedItems is only valid for Multiple, so it must be touched before
            // ListSelectionMode flips to None below (otherwise it throws and takes the panel down).
            if (!entering)
            {
                ClearAllSelections();
            }

            IsSelectionMode = entering;

            UpdateSelectedCount();
        }

        private void ClearAllSelections()
        {
            ClearSelectionIfMultiple(RemappingsListView);
            ClearSelectionIfMultiple(DisabledListView);
            ClearSelectionIfMultiple(TextListView);
            ClearSelectionIfMultiple(ProgramsListView);
            ClearSelectionIfMultiple(UrlsListView);
        }

        // ListView.SelectedItems is only valid while SelectionMode is Multiple; touching it in any
        // other mode throws. Guard so selection housekeeping is safe whatever the current mode is.
        private static void ClearSelectionIfMultiple(ListViewBase list)
        {
            if (list.SelectionMode == ListViewSelectionMode.Multiple)
            {
                list.SelectedItems.Clear();
            }
        }

        private void MappingList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateSelectedCount();
        }

        private void UpdateSelectedCount()
        {
            SelectedCount =
                SelectedCountIfMultiple(RemappingsListView) +
                SelectedCountIfMultiple(DisabledListView) +
                SelectedCountIfMultiple(TextListView) +
                SelectedCountIfMultiple(ProgramsListView) +
                SelectedCountIfMultiple(UrlsListView);
        }

        // Mirrors ClearSelectionIfMultiple: SelectedItems.Count also throws outside Multiple mode.
        private static int SelectedCountIfMultiple(ListViewBase list)
            => list.SelectionMode == ListViewSelectionMode.Multiple ? list.SelectedItems.Count : 0;

        private async void DeleteSelectedBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!IsServiceRunning || _mappingService == null || SelectedCount == 0)
            {
                return;
            }

            void PrepareBulkDeleteDialog()
            {
                _bulkDeleteConfirmationFormat ??= CompositeFormat.Parse(ResourceHelper.GetString("BulkDeleteConfirmation_Format"));
                BulkDeleteConfirmationText.Text = string.Format(CultureInfo.CurrentCulture, _bulkDeleteConfirmationFormat, SelectedCount);
            }

            // The selection is read after the confirmation, so refuse if an engine-driven profile switch
            // rebuilt the lists while it was open (see DeleteMapping_Click): whatever is selected then
            // is not what the count in the dialog referred to.
            string profileAtOpen = _mappingService.ConfigurationName;

            ContentDialogResult? result = await TryShowDialogAsync(
                BulkDeleteConfirmationDialog,
                nameof(BulkDeleteConfirmationDialog),
                PrepareBulkDeleteDialog);
            if (result != ContentDialogResult.Primary)
            {
                return;
            }

            RefreshServiceStatus();
            if (_disposed || !IsServiceRunning || _mappingService == null)
            {
                return;
            }

            if (!IsStillEditingProfile(profileAtOpen))
            {
                Logger.LogWarning("Bulk delete cancelled: the active profile changed while the confirmation was open.");
                IsSelectionMode = false;
                UpdateSelectedCount();
                return;
            }

            try
            {
                // Snapshot the selection first; deletion mutates the collections and settings underneath.
                var remappings = RemappingsListView.SelectedItems.OfType<Remapping>().ToList();
                var disabled = DisabledListView.SelectedItems.OfType<Remapping>().ToList();
                var texts = TextListView.SelectedItems.OfType<TextMapping>().ToList();
                var programs = ProgramsListView.SelectedItems.OfType<ProgramShortcut>().ToList();
                var urls = UrlsListView.SelectedItems.OfType<URLShortcut>().ToList();

                foreach (var item in remappings)
                {
                    HandleRemappingDelete(item);
                }

                foreach (var item in disabled)
                {
                    HandleRemappingDelete(item);
                }

                foreach (var item in texts)
                {
                    HandleShortcutDelete(item);
                }

                foreach (var item in programs)
                {
                    HandleShortcutDelete(item);
                }

                foreach (var item in urls)
                {
                    HandleShortcutDelete(item);
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("Error during bulk delete: " + ex.Message);
                KeyboardManagerTelemetryHelper.TryWriteEvent(
                    new KeyboardManagerErrorEvent("MainPage.DeleteSelectedBtn_Click", ex));
            }

            IsSelectionMode = false;
            LoadAllMappings();
            UpdateSelectedCount();
        }

        #endregion

        #region IDisposable

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        private void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                if (disposing)
                {
                    FlushPendingRemapCountTelemetry();
                }
            }
            finally
            {
                if (disposing)
                {
                    _serviceCheckTimer?.Stop();
                    _serviceCheckTimer = null;
                    _activeProfileDebounce?.Stop();
                    _activeProfileDebounce = null;
                    _activeProfileSlowRetry?.Stop();
                    _activeProfileSlowRetry = null;
                    if (_settingsWatcher != null)
                    {
                        _settingsWatcher.Dispose();
                        _settingsWatcher = null;
                    }

                    // Still set when the page goes away while the auto-switch dialog is open: without
                    // this its thread and raw-input registration would live until the process ends.
                    _autoSwitchWatcher?.Dispose();
                    _autoSwitchWatcher = null;

                    _mappingService?.Dispose();
                    _mappingService = null;
                }

                _disposed = true;
            }
        }

        #endregion
    }
}
#pragma warning restore SA1124 // Do not use regions
