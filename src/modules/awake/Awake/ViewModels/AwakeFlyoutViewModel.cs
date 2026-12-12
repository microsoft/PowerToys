// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Awake.Core;
using Awake.Core.Models;
using Awake.Properties;
using Common.UI;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Awake.ViewModels
{
    /// <summary>
    /// Identifies which keep-awake duration the user has selected in the flyout. Shared across
    /// the launch page and the custom-time page so the selection survives frame navigation.
    /// </summary>
    public enum FlyoutSelectionKind
    {
        Timed,
        Forever,
        Custom,
        WhileApp,
    }

    /// <summary>
    /// Backs the Awake tray flyout. <see cref="Manager"/> is the single source of truth for what is
    /// running: this view model mirrors it (refreshed on <see cref="Manager.ModeChanged"/>) and turns
    /// user actions into the same <c>SetXxxKeepAwake</c> calls the CLI and the settings file use.
    /// The user's pending choice (selected card, custom duration or end time, picked app) is kept
    /// separately, so refreshes never change what Start would apply behind the user's back.
    /// </summary>
    public sealed partial class AwakeFlyoutViewModel : ObservableObject, IDisposable
    {
        private const int PresetCount = 3;

        private static readonly uint[] DefaultPresetMinutes = [30, 60, 120];

        private static readonly CompositeFormat AwakeUntilFormat = CompositeFormat.Parse(Resources.AWAKE_FLYOUT_AWAKE_UNTIL);
        private static readonly CompositeFormat AwakeWhileAppFormat = CompositeFormat.Parse(Resources.AWAKE_FLYOUT_WHILE_APP_RUNS);
        private static readonly CompositeFormat CustomUntilCardFormat = CompositeFormat.Parse(Resources.AWAKE_FLYOUT_CARD_CUSTOM_UNTIL);
        private static readonly CompositeFormat DaysHoursFormat = CompositeFormat.Parse(Resources.AWAKE_FLYOUT_DURATION_DAYS_HOURS);
        private static readonly CompositeFormat HoursMinutesSecondsFormat = CompositeFormat.Parse(Resources.AWAKE_FLYOUT_DURATION_HOURS_MINUTES_SECONDS);
        private static readonly CompositeFormat HoursMinutesFormat = CompositeFormat.Parse(Resources.AWAKE_FLYOUT_DURATION_HOURS_MINUTES);
        private static readonly CompositeFormat MinutesSecondsFormat = CompositeFormat.Parse(Resources.AWAKE_FLYOUT_DURATION_MINUTES_SECONDS);
        private static readonly CompositeFormat HoursFormat = CompositeFormat.Parse(Resources.AWAKE_FLYOUT_DURATION_HOURS_SHORT);
        private static readonly CompositeFormat MinutesFormat = CompositeFormat.Parse(Resources.AWAKE_FLYOUT_DURATION_MINUTES_SHORT);
        private static readonly CompositeFormat SecondsFormat = CompositeFormat.Parse(Resources.AWAKE_FLYOUT_DURATION_SECONDS_SHORT);
        private static readonly CompositeFormat MinuteNameFormat = CompositeFormat.Parse(Resources.AWAKE_MINUTE);
        private static readonly CompositeFormat MinutesNameFormat = CompositeFormat.Parse(Resources.AWAKE_MINUTES);
        private static readonly CompositeFormat HourNameFormat = CompositeFormat.Parse(Resources.AWAKE_HOUR);
        private static readonly CompositeFormat HoursNameFormat = CompositeFormat.Parse(Resources.AWAKE_HOURS);

        private readonly SettingsUtils _settingsUtils;
        private readonly DispatcherQueue? _dispatcherQueue;
        private readonly bool _startedFromPowerToys;
        private bool _suppressApply;
        private FlyoutSelectionKind _pendingSelection = FlyoutSelectionKind.Timed;
        private IReadOnlyList<FlyoutPreset> _presets = BuildPresets(null);

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsActive))]
        public partial AwakeMode Mode { get; private set; }

        [ObservableProperty]
        public partial bool KeepDisplayOn { get; set; }

        [ObservableProperty]
        public partial bool AllowDisplayOffWhileLocked { get; set; }

        [ObservableProperty]
        public partial string CountdownTime { get; private set; } = string.Empty;

        [ObservableProperty]
        public partial string OffAtText { get; private set; } = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ActiveAppIconVisibility))]
        [NotifyPropertyChangedFor(nameof(ActiveCountdownVisibility))]
        public partial bool IsProcessBound { get; private set; }

        [ObservableProperty]
        public partial string BoundAppName { get; private set; } = string.Empty;

        [ObservableProperty]
        public partial string CustomCardText { get; private set; } = Resources.AWAKE_FLYOUT_CUSTOM;

        [ObservableProperty]
        public partial string WhileAppCardText { get; private set; } = Resources.AWAKE_FLYOUT_CARD_WHILE_APP;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ActiveAppIconVisibility))]
        [NotifyPropertyChangedFor(nameof(ActiveCountdownVisibility))]
        public partial ImageSource? WhileAppCardIcon { get; private set; }

        [ObservableProperty]
        public partial FlyoutPreset Preset1 { get; private set; }

        [ObservableProperty]
        public partial FlyoutPreset Preset2 { get; private set; }

        [ObservableProperty]
        public partial FlyoutPreset Preset3 { get; private set; }

        public AwakeFlyoutViewModel(SettingsUtils settingsUtils, bool startedFromPowerToys)
        {
            _settingsUtils = settingsUtils ?? throw new ArgumentNullException(nameof(settingsUtils));
            _startedFromPowerToys = startedFromPowerToys;

            // Created on the UI thread; Manager raises ModeChanged from timer and watcher threads.
            _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

            Preset1 = _presets[0];
            Preset2 = _presets[1];
            Preset3 = _presets[2];
            PendingMinutes = Preset2.Minutes;
            CustomUntil = DefaultCustomUntil();

            Manager.ModeChanged += OnManagerModeChanged;
            Refresh();
        }

        /// <summary>
        /// Raised after <see cref="Refresh"/> has applied a consistent snapshot of the Awake state.
        /// Listeners that derive UI from several properties at once (e.g. which card is selected)
        /// should react to this rather than to the individual property changes along the way.
        /// </summary>
        public event EventHandler? Refreshed;

        // True while a keep-awake session is running; drives the header's active visual state.
        public bool IsActive => Mode != AwakeMode.PASSIVE;

        /// <summary>
        /// Gets a value indicating whether the flyout offers Exit. Only a standalone Awake (not
        /// launched by PowerToys or bound to another process) may be closed from the flyout.
        /// </summary>
        public bool CanExit => !_startedFromPowerToys;

        /// <summary>
        /// Gets a value indicating whether the flyout offers a link to PowerToys Settings, which only
        /// applies when PowerToys runs Awake.
        /// </summary>
        public bool CanOpenSettings => _startedFromPowerToys;

        /// <summary>
        /// Gets or sets a value indicating whether the flyout is on screen. While hidden, mode changes
        /// are not mirrored; <see cref="Refresh"/> runs when the flyout is shown again.
        /// </summary>
        public bool IsViewVisible { get; set; }

        // In the active header, show the bound app's icon (instead of the infinity glyph) whenever
        // Awake is tracking an app and we actually have an icon for it.
        public Visibility ActiveAppIconVisibility =>
            IsProcessBound && WhileAppCardIcon != null ? Visibility.Visible : Visibility.Collapsed;

        public Visibility ActiveCountdownVisibility =>
            IsProcessBound && WhileAppCardIcon != null ? Visibility.Collapsed : Visibility.Visible;

        // The duration the user has selected in the flyout but may not have applied yet (the
        // Start button applies it). Kept on the view model so the launch page and the custom-time
        // page share one source of truth across frame navigation. Raises PropertyChanged so the
        // launch page re-highlights when the view model changes it (e.g. a picked app exited).
        public FlyoutSelectionKind PendingSelection
        {
            get => _pendingSelection;
            set => SetProperty(ref _pendingSelection, value);
        }

        public uint PendingMinutes { get; set; }

        public bool PendingCustomIsUntil { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the user has chosen a custom duration or end time (or one is
        /// running). Until then the Custom card opens the editor instead of starting a hidden value.
        /// </summary>
        public bool HasCustomChoice { get; private set; }

        public uint CustomHours { get; private set; } = 1;

        public uint CustomMinutes { get; private set; }

        public DateTimeOffset CustomUntil { get; private set; }

        public int PendingProcessId { get; private set; }

        private string PendingProcessName { get; set; } = string.Empty;

        private DateTime? PendingProcessStartTime { get; set; }

        /// <summary>
        /// Gets the minutes of the quick duration card at <paramref name="index"/> (0-based).
        /// </summary>
        public uint GetPresetMinutes(int index) => _presets[index].Minutes;

        /// <summary>
        /// Gets the index of the quick duration card for <paramref name="minutes"/>, or -1.
        /// </summary>
        public int IndexOfPreset(uint minutes)
        {
            for (int i = 0; i < _presets.Count; i++)
            {
                if (_presets[i].Minutes == minutes)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Re-reads the current Awake state from <see cref="Manager"/> and the
        /// on-disk settings and updates all bindable properties. Safe to call repeatedly.
        /// </summary>
        public void Refresh()
        {
            try
            {
                _suppressApply = true;

                // Read everything first and assign Mode last, so bindings that react to Mode see a
                // session whose binding and options are already current. The launch page re-derives
                // the selected card from the Refreshed event at the end.
                AwakeMode mode = Manager.CurrentOperatingMode;
                IsProcessBound = Manager.IsProcessBound;
                BoundAppName = Manager.BoundProcessName;

                AwakeSettings? settings = TryLoadSettings();
                if (Manager.IsUsingPowerToysConfig && settings is not null)
                {
                    // The settings file is authoritative under PowerToys, including while passive
                    // (when Manager doesn't track the screen options).
                    KeepDisplayOn = settings.Properties.KeepDisplayOn;
                    AllowDisplayOffWhileLocked = settings.Properties.AllowDisplayOffWhileLocked;
                }
                else
                {
                    KeepDisplayOn = Manager.IsDisplayOn;
                    AllowDisplayOffWhileLocked = Manager.AllowDisplayOffWhileLocked;
                }

                UpdatePresets(settings?.Properties.CustomTrayTimes);

                if (!HasCustomChoice && settings is not null)
                {
                    // Pre-fill the custom editor with the last values saved in Settings.
                    if (settings.Properties.IntervalHours > 0 || settings.Properties.IntervalMinutes > 0)
                    {
                        CustomHours = settings.Properties.IntervalHours;
                        CustomMinutes = settings.Properties.IntervalMinutes;
                    }

                    if (settings.Properties.ExpirationDateTime > DateTimeOffset.Now)
                    {
                        CustomUntil = settings.Properties.ExpirationDateTime.ToLocalTime();
                    }
                }

                if (HasCustomChoice && PendingCustomIsUntil && CustomUntil <= DateTimeOffset.Now && mode != AwakeMode.EXPIRABLE)
                {
                    // The chosen end time has passed; ask for a new one instead of keeping a stale label.
                    HasCustomChoice = false;
                    CustomUntil = DefaultCustomUntil();
                    UpdateCustomCardText();
                }

                if (!IsProcessBound && PendingProcessId != 0 && !RunningAppsProvider.IsSameProcessRunning(PendingProcessId, PendingProcessName, PendingProcessStartTime))
                {
                    // The app picked earlier has exited; don't offer to bind to its stale PID.
                    ClearPendingApp(isActive: mode != AwakeMode.PASSIVE);
                }

                Mode = mode;
                UpdateCountdown();
            }
            finally
            {
                _suppressApply = false;
            }

            Refreshed?.Invoke(this, EventArgs.Empty);
        }

        private AwakeSettings? TryLoadSettings()
        {
            try
            {
                return _settingsUtils.GetSettings<AwakeSettings>(Core.Constants.AppName);
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to load Awake settings for the flyout: {ex.Message}");
                return null;
            }
        }

        private void OnManagerModeChanged(object? sender, EventArgs e)
        {
            if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
            {
                RefreshIfVisible();
            }
            else
            {
                _dispatcherQueue.TryEnqueue(RefreshIfVisible);
            }
        }

        private void RefreshIfVisible()
        {
            if (IsViewVisible)
            {
                Refresh();
            }
        }

        partial void OnKeepDisplayOnChanged(bool value)
        {
            if (!_suppressApply)
            {
                Manager.SetDisplay(value);
            }
        }

        partial void OnAllowDisplayOffWhileLockedChanged(bool value)
        {
            if (!_suppressApply)
            {
                Manager.SetAllowDisplayOffWhileLockedPreference(value);
            }
        }

        /// <summary>
        /// Records a custom duration (without starting it, unless a session is already running) and
        /// updates the Custom card label.
        /// </summary>
        /// <returns>False when a running session could not be updated.</returns>
        public bool SetCustomDuration(uint hours, uint minutes)
        {
            CustomHours = hours;
            CustomMinutes = minutes;
            PendingCustomIsUntil = false;
            HasCustomChoice = true;
            PendingSelection = FlyoutSelectionKind.Custom;
            UpdateCustomCardText();
            return ApplyPendingIfActive();
        }

        /// <summary>
        /// Records a custom end time (without starting it, unless a session is already running) and
        /// updates the Custom card label.
        /// </summary>
        /// <returns>False when a running session could not be updated.</returns>
        public bool SetCustomUntil(DateTimeOffset until)
        {
            CustomUntil = until;
            PendingCustomIsUntil = true;
            HasCustomChoice = true;
            PendingSelection = FlyoutSelectionKind.Custom;
            UpdateCustomCardText();
            return ApplyPendingIfActive();
        }

        /// <summary>
        /// Records a "while app runs" selection (without starting it, unless a session is already
        /// running) and updates the While-app card label and icon.
        /// </summary>
        /// <returns>False when a running session could not be bound to the app.</returns>
        public bool SetPendingApp(RunningAppInfo app)
        {
            ArgumentNullException.ThrowIfNull(app);

            (int Id, string Name, DateTime? StartTime, string Text, ImageSource? Icon) previous =
                (PendingProcessId, PendingProcessName, PendingProcessStartTime, WhileAppCardText, WhileAppCardIcon);

            PendingSelection = FlyoutSelectionKind.WhileApp;
            PendingProcessId = app.ProcessId;
            PendingProcessName = app.ProcessName;
            PendingProcessStartTime = app.StartTime;
            WhileAppCardText = string.IsNullOrEmpty(app.DisplayName) ? Resources.AWAKE_FLYOUT_CARD_WHILE_APP : app.DisplayName;
            WhileAppCardIcon = app.Icon;

            if (ApplyPendingIfActive())
            {
                return true;
            }

            if (IsProcessBound && previous.Id != 0 && previous.Id == Manager.ProcessId)
            {
                // Still bound to the previous app; keep showing it as it was.
                PendingProcessId = previous.Id;
                PendingProcessName = previous.Name;
                PendingProcessStartTime = previous.StartTime;
                WhileAppCardText = previous.Text;
                WhileAppCardIcon = previous.Icon;
            }

            return false;
        }

        /// <summary>
        /// Realigns <see cref="PendingSelection"/> with the running session so the launch page
        /// highlights the matching card after a refresh or a fresh open. Durations without a matching
        /// card and end times map to the Custom card; an app binding maps to the While-app card.
        /// </summary>
        public void SyncPendingFromMode()
        {
            switch (Mode)
            {
                case AwakeMode.INDEFINITE when IsProcessBound:
                    PendingSelection = FlyoutSelectionKind.WhileApp;
                    if (PendingProcessId != Manager.ProcessId)
                    {
                        // Bound by another path (or the icon was lost); keep the name, drop the stale icon.
                        PendingProcessId = Manager.ProcessId;
                        PendingProcessName = string.Empty;
                        PendingProcessStartTime = null;
                        WhileAppCardIcon = null;
                    }

                    if (!string.IsNullOrEmpty(BoundAppName))
                    {
                        WhileAppCardText = BoundAppName;
                    }

                    break;

                case AwakeMode.INDEFINITE:
                    PendingSelection = FlyoutSelectionKind.Forever;
                    break;

                case AwakeMode.EXPIRABLE:
                    CustomUntil = Manager.ExpireAt.ToLocalTime();
                    PendingCustomIsUntil = true;
                    HasCustomChoice = true;
                    UpdateCustomCardText();
                    PendingSelection = FlyoutSelectionKind.Custom;
                    break;

                case AwakeMode.TIMED when Manager.TimedSessionSeconds > 0:
                    uint seconds = Manager.TimedSessionSeconds;
                    if (seconds % 60 == 0 && IndexOfPreset(seconds / 60) >= 0)
                    {
                        PendingMinutes = seconds / 60;
                        PendingSelection = FlyoutSelectionKind.Timed;
                    }
                    else
                    {
                        CustomHours = seconds / 3600;
                        CustomMinutes = (seconds % 3600) / 60;
                        PendingCustomIsUntil = false;
                        HasCustomChoice = true;
                        UpdateCustomCardText();
                        PendingSelection = FlyoutSelectionKind.Custom;
                    }

                    break;

                default:
                    // Nothing is running: keep the user's last in-flyout choice.
                    break;
            }
        }

        /// <summary>
        /// Applies the pending selection, starting (or restarting) a keep-awake session.
        /// </summary>
        /// <returns>
        /// False when the selection can't be applied: the custom duration or end time needs to be
        /// (re)entered, or the chosen app is no longer running and needs to be picked again.
        /// </returns>
        public bool ApplyPendingSelection()
        {
            try
            {
                switch (PendingSelection)
                {
                    case FlyoutSelectionKind.Forever:
                        Manager.SetIndefiniteKeepAwake(KeepDisplayOn);
                        return true;

                    case FlyoutSelectionKind.WhileApp:
                        if (PendingProcessId == 0
                            || !Manager.SetProcessBoundKeepAwake(PendingProcessId, PendingProcessName, PendingProcessStartTime, WhileAppCardText, KeepDisplayOn))
                        {
                            ClearPendingApp(IsActive);
                            return false;
                        }

                        return true;

                    case FlyoutSelectionKind.Custom when !HasCustomChoice:
                        return false;

                    case FlyoutSelectionKind.Custom when PendingCustomIsUntil:
                        if (CustomUntil <= DateTimeOffset.Now)
                        {
                            Logger.LogWarning("Custom end time is in the past; not starting.");
                            return false;
                        }

                        Manager.SetExpirableKeepAwake(CustomUntil, KeepDisplayOn);
                        return true;

                    case FlyoutSelectionKind.Custom:
                        uint seconds = (CustomHours * 3600u) + (CustomMinutes * 60u);
                        if (seconds == 0)
                        {
                            return false;
                        }

                        Manager.SetTimedKeepAwake(seconds, KeepDisplayOn);
                        return true;

                    default:
                        Manager.SetTimedKeepAwake(PendingMinutes * 60u, KeepDisplayOn);
                        return true;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"AwakeFlyoutViewModel.ApplyPendingSelection failed: {ex}");
                return false;
            }
        }

        /// <summary>
        /// Re-applies the pending selection only when a session is already running, so changing
        /// the selection updates the live session without forcing a stop and restart.
        /// </summary>
        /// <returns>False when a running session could not be updated.</returns>
        public bool ApplyPendingIfActive()
        {
            if (!IsActive || ApplyPendingSelection())
            {
                return true;
            }

            // The running session is unchanged; keep the selection on what is actually running.
            SyncPendingFromMode();
            return false;
        }

        /// <summary>
        /// Stops the running keep-awake session and returns to the system power plan.
        /// </summary>
        public void Stop()
        {
            try
            {
                Manager.SetPassiveKeepAwake();
            }
            catch (Exception ex)
            {
                Logger.LogError($"AwakeFlyoutViewModel.Stop failed: {ex}");
            }
        }

        /// <summary>
        /// Exits a standalone Awake. No-op when <see cref="CanExit"/> is false.
        /// </summary>
        public void Exit()
        {
            if (CanExit)
            {
                AwakeApp.Current?.RequestExit();
            }
        }

        /// <summary>
        /// Updates the header countdown from <see cref="Manager.ExpireAt"/>. Called once per second by
        /// the flyout while it is visible.
        /// </summary>
        public void UpdateCountdown()
        {
            bool countdownMode = Mode == AwakeMode.TIMED || Mode == AwakeMode.EXPIRABLE;

            if (countdownMode && Manager.ExpireAt > DateTimeOffset.Now)
            {
                TimeSpan remaining = Manager.ExpireAt - DateTimeOffset.Now;

                CountdownTime = FormatRemaining(remaining);
                OffAtText = string.Format(CultureInfo.CurrentCulture, AwakeUntilFormat, FormatLocalTime(Manager.ExpireAt));
            }
            else if (Mode == AwakeMode.INDEFINITE)
            {
                // No finite end: surface the infinity glyph instead of a countdown.
                CountdownTime = "\u221E";
                OffAtText = IsProcessBound
                    ? string.Format(CultureInfo.CurrentCulture, AwakeWhileAppFormat, BoundAppName)
                    : Resources.AWAKE_FLYOUT_AWAKE_INDEFINITELY;
            }
            else
            {
                // Passive (off) or an already-expired session.
                CountdownTime = Resources.AWAKE_FLYOUT_MODE_OFF;
                OffAtText = string.Empty;
            }
        }

        /// <summary>
        /// Combines a date picker value and a time picker value into a local end time, using the UTC
        /// offset in effect on that date (so it stays correct across daylight saving changes).
        /// </summary>
        /// <returns>The end time, or null for a local time that doesn't exist (skipped by a DST change).</returns>
        internal static DateTimeOffset? CombineDateAndTime(DateTimeOffset date, TimeSpan time)
        {
            var local = new DateTime(date.Year, date.Month, date.Day, time.Hours, time.Minutes, 0, DateTimeKind.Local);
            if (TimeZoneInfo.Local.IsInvalidTime(local))
            {
                return null;
            }

            return new DateTimeOffset(local);
        }

        [RelayCommand]
        private void OpenSettings()
        {
            try
            {
                SettingsDeepLink.OpenSettings(SettingsDeepLink.SettingsWindow.Awake);
            }
            catch (Exception ex)
            {
                Logger.LogError($"OpenSettings failed: {ex.Message}");
            }
        }

        private void ClearPendingApp(bool isActive)
        {
            PendingProcessId = 0;
            PendingProcessName = string.Empty;
            PendingProcessStartTime = null;
            WhileAppCardText = Resources.AWAKE_FLYOUT_CARD_WHILE_APP;
            WhileAppCardIcon = null;

            if (PendingSelection == FlyoutSelectionKind.WhileApp && !isActive)
            {
                PendingSelection = FlyoutSelectionKind.Timed;
            }
        }

        private void UpdateCustomCardText()
        {
            if (!HasCustomChoice)
            {
                CustomCardText = Resources.AWAKE_FLYOUT_CUSTOM;
            }
            else if (PendingCustomIsUntil)
            {
                CustomCardText = string.Format(CultureInfo.CurrentCulture, CustomUntilCardFormat, FormatLocalTime(CustomUntil));
            }
            else
            {
                CustomCardText = FormatInterval(CustomHours, CustomMinutes);
            }
        }

        private void UpdatePresets(Dictionary<string, uint>? customTrayTimes)
        {
            IReadOnlyList<FlyoutPreset> presets = BuildPresets(customTrayTimes);
            if (presets.SequenceEqual(_presets))
            {
                return;
            }

            _presets = presets;
            Preset1 = presets[0];
            Preset2 = presets[1];
            Preset3 = presets[2];

            if (IndexOfPreset(PendingMinutes) < 0)
            {
                // The previously selected quick duration no longer exists; don't let Start apply a
                // duration that no card shows.
                PendingMinutes = presets[1].Minutes;
            }
        }

        /// <summary>
        /// Builds the three quick duration cards. Users who configured <c>customTrayTimes</c> in the
        /// Awake settings (the tray shortcuts of the old menu) get up to three of those, shortest
        /// first; any remaining cards use the defaults (30 minutes, 1 hour, 2 hours).
        /// </summary>
        internal static IReadOnlyList<FlyoutPreset> BuildPresets(Dictionary<string, uint>? customTrayTimes)
        {
            var presets = new List<FlyoutPreset>(PresetCount);

            if (customTrayTimes is not null)
            {
                foreach (var entry in customTrayTimes
                    .Where(entry => entry.Value >= 60 && entry.Value % 60 == 0)
                    .OrderBy(entry => entry.Value))
                {
                    uint minutes = entry.Value / 60;
                    if (presets.Count < PresetCount && presets.All(p => p.Minutes != minutes))
                    {
                        presets.Add(CreatePreset(minutes, entry.Key));
                    }
                }
            }

            foreach (uint minutes in DefaultPresetMinutes)
            {
                if (presets.Count < PresetCount && presets.All(p => p.Minutes != minutes))
                {
                    presets.Add(CreatePreset(minutes, name: null));
                }
            }

            presets.Sort((a, b) => a.Minutes.CompareTo(b.Minutes));
            return presets;
        }

        private static FlyoutPreset CreatePreset(uint minutes, string? name)
        {
            string value;
            string unit;
            string accessibleName;

            if (minutes % 60 == 0)
            {
                uint hours = minutes / 60;
                value = hours.ToString(CultureInfo.CurrentCulture);
                unit = hours == 1 ? Resources.AWAKE_FLYOUT_UNIT_HOUR : Resources.AWAKE_FLYOUT_UNIT_HOURS;
                accessibleName = string.Format(CultureInfo.CurrentCulture, hours == 1 ? HourNameFormat : HoursNameFormat, hours);
            }
            else
            {
                value = minutes.ToString(CultureInfo.CurrentCulture);
                unit = Resources.AWAKE_FLYOUT_UNIT_MIN;
                accessibleName = string.Format(CultureInfo.CurrentCulture, minutes == 1 ? MinuteNameFormat : MinutesNameFormat, minutes);
            }

            // A named tray shortcut keeps its name for screen readers (the card shows the duration).
            if (!string.IsNullOrWhiteSpace(name))
            {
                accessibleName = name;
            }

            return new FlyoutPreset(minutes, value, unit, accessibleName);
        }

        private static DateTimeOffset DefaultCustomUntil()
        {
            DateTimeOffset value = DateTimeOffset.Now.AddHours(1);
            long fiveMinutes = TimeSpan.FromMinutes(5).Ticks;
            long ticks = (value.Ticks + fiveMinutes - 1) / fiveMinutes * fiveMinutes;
            return new DateTimeOffset(ticks, value.Offset);
        }

        /// <summary>
        /// Formats a point in time in the current time zone: a short time for today, date and time
        /// otherwise, so multi-day sessions are unambiguous.
        /// </summary>
        private static string FormatLocalTime(DateTimeOffset value)
        {
            DateTimeOffset local = value.ToLocalTime();
            return local.Date == DateTime.Today
                ? local.ToString("t", CultureInfo.CurrentCulture)
                : local.ToString("g", CultureInfo.CurrentCulture);
        }

        /// <summary>
        /// Formats the big header value using compact unit suffixes (e.g. "5h 10m 10s"), showing
        /// only the relevant units so it stays readable and visibly ticks down.
        /// </summary>
        private static string FormatRemaining(TimeSpan remaining)
        {
            if (remaining.TotalDays >= 1)
            {
                return string.Format(CultureInfo.CurrentCulture, DaysHoursFormat, (int)remaining.TotalDays, remaining.Hours);
            }

            if (remaining.TotalHours >= 1)
            {
                return string.Format(CultureInfo.CurrentCulture, HoursMinutesSecondsFormat, (int)remaining.TotalHours, remaining.Minutes, remaining.Seconds);
            }

            if (remaining.TotalMinutes >= 1)
            {
                return string.Format(CultureInfo.CurrentCulture, MinutesSecondsFormat, remaining.Minutes, remaining.Seconds);
            }

            return string.Format(CultureInfo.CurrentCulture, SecondsFormat, remaining.Seconds);
        }

        private static string FormatInterval(uint hours, uint minutes)
        {
            if (hours > 0 && minutes > 0)
            {
                return string.Format(CultureInfo.CurrentCulture, HoursMinutesFormat, hours, minutes);
            }

            if (hours > 0)
            {
                return string.Format(CultureInfo.CurrentCulture, HoursFormat, hours);
            }

            return string.Format(CultureInfo.CurrentCulture, MinutesFormat, minutes);
        }

        public void Dispose()
        {
            Manager.ModeChanged -= OnManagerModeChanged;
        }
    }
}
