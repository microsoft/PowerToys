// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class AwakeViewModel : PageViewModelBase
    {
        // What Awake offers without any custom intervals, in seconds.
        private static readonly uint[] DefaultTrayTimes = [1800, 3600, 7200];

        private readonly Func<string, string> _getText;

        public AwakeViewModel(Func<string, string> getText, CultureInfo language)
        {
            _getText = getText;

            // The days are in the order of the region, but in the language of the page.
            ScheduleDays = Enumerable.Range((int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek, 7).Select(day => new AwakeScheduleDay(this, (DayOfWeek)(day % 7), language.DateTimeFormat)).ToArray();
        }

        protected override string ModuleName => AwakeSettings.ModuleName;

        public AwakeSettings ModuleSettings
        {
            get => _moduleSettings;
            set
            {
                if (_moduleSettings != value)
                {
                    _moduleSettings = value;
                    RefreshModuleSettings();
                    RefreshEnabledState();
                }
            }
        }

        public bool IsEnabled
        {
            get
            {
                if (_enabledStateIsGPOConfigured)
                {
                    return _enabledGPOConfiguration;
                }
                else
                {
                    return _isEnabled;
                }
            }

            set
            {
                if (_isEnabled != value)
                {
                    if (_enabledStateIsGPOConfigured)
                    {
                        // If it's GPO configured, shouldn't be able to change this state.
                        return;
                    }

                    _isEnabled = value;

                    RefreshEnabledState();

                    NotifyPropertyChanged();
                }
            }
        }

        public bool IsEnabledGpoConfigured
        {
            get => _enabledStateIsGPOConfigured;
            set
            {
                if (_enabledStateIsGPOConfigured != value)
                {
                    _enabledStateIsGPOConfigured = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool EnabledGPOConfiguration
        {
            get => _enabledGPOConfiguration;
            set
            {
                if (_enabledGPOConfiguration != value)
                {
                    _enabledGPOConfiguration = value;
                    NotifyPropertyChanged();
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether a group policy lets Awake go on without an end.
        /// </summary>
        public bool IsIndefiniteModeAllowed { get; init; } = true;

        /// <summary>
        /// Gets a value indicating whether a group policy lets Awake keep the screen on.
        /// </summary>
        public bool IsKeepScreenOnAllowed { get; init; } = true;

        public bool AreSomeSettingsManaged => !IsIndefiniteModeAllowed || !IsKeepScreenOnAllowed;

        public bool IsExpirationConfigurationEnabled => ModuleSettings.Properties.Mode == AwakeMode.EXPIRABLE && IsEnabled;

        public bool IsTimeConfigurationEnabled => ModuleSettings.Properties.Mode == AwakeMode.TIMED && IsEnabled;

        public bool IsScreenConfigurationPossibleEnabled => ModuleSettings.Properties.Mode != AwakeMode.PASSIVE && IsEnabled && IsKeepScreenOnAllowed;

        public AwakeMode Mode
        {
            get => ModuleSettings.Properties.Mode;
            set
            {
                if (ModuleSettings.Properties.Mode != value)
                {
                    ModuleSettings.Properties.Mode = value;
                    ModuleSettings.Properties.IntervalStartDateTime = value == AwakeMode.TIMED ? DateTimeOffset.Now : null;

                    if (value == AwakeMode.TIMED)
                    {
                        EnsureInterval();
                    }
                    else if (value == AwakeMode.EXPIRABLE && ExpirationDateTime <= DateTimeOffset.Now)
                    {
                        // To make sure that we're not tracking expirable keep-awake in the past,
                        // let's make sure that every time it's enabled from the settings UI, it's
                        // five (5) minutes into the future.
                        ExpirationDateTime = DateTimeOffset.Now.AddMinutes(5);
                    }

                    OnPropertyChanged(nameof(IsTimeConfigurationEnabled));
                    OnPropertyChanged(nameof(IsScreenConfigurationPossibleEnabled));
                    OnPropertyChanged(nameof(IsExpirationConfigurationEnabled));

                    NotifyPropertyChanged();
                }
            }
        }

        public bool KeepDisplayOn
        {
            get => ModuleSettings.Properties.KeepDisplayOn && IsKeepScreenOnAllowed;
            set
            {
                if (ModuleSettings.Properties.KeepDisplayOn != value)
                {
                    ModuleSettings.Properties.KeepDisplayOn = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool AllowDisplayOffWhileLocked
        {
            get => ModuleSettings.Properties.AllowDisplayOffWhileLocked;
            set
            {
                if (ModuleSettings.Properties.AllowDisplayOffWhileLocked != value)
                {
                    ModuleSettings.Properties.AllowDisplayOffWhileLocked = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public int EndAction
        {
            get => (int)ModuleSettings.Properties.EndAction;
            set
            {
                if (ModuleSettings.Properties.EndAction != (AwakeEndAction)value)
                {
                    ModuleSettings.Properties.EndAction = (AwakeEndAction)value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool HasBattery { get; init; }

        public bool AllowSleepOnBattery
        {
            get => ModuleSettings.Properties.AllowSleepOnBattery;
            set
            {
                if (ModuleSettings.Properties.AllowSleepOnBattery != value)
                {
                    ModuleSettings.Properties.AllowSleepOnBattery = value;
                    NotifyPropertyChanged();
                    OnPropertyChanged(nameof(CanOverheat));
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether the PC has a lid, and no policy says what closing it does.
        /// </summary>
        public bool CanChangeLidAction { get; init; }

        public bool KeepAwakeWithLidClosed
        {
            get => ModuleSettings.Properties.KeepAwakeWithLidClosed;
            set
            {
                if (ModuleSettings.Properties.KeepAwakeWithLidClosed != value)
                {
                    ModuleSettings.Properties.KeepAwakeWithLidClosed = value;
                    NotifyPropertyChanged();
                    OnPropertyChanged(nameof(CanOverheat));
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether the PC can overheat in a bag, where it is on battery power.
        /// </summary>
        public bool CanOverheat => IsEnabled && KeepAwakeWithLidClosed && !AllowSleepOnBattery;

        public bool TurnOffAtRestart
        {
            get => ModuleSettings.Properties.TurnOffAtRestart;
            set
            {
                if (ModuleSettings.Properties.TurnOffAtRestart != value)
                {
                    ModuleSettings.Properties.TurnOffAtRestart = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public uint IntervalHours
        {
            get => ModuleSettings.Properties.IntervalHours;
            set
            {
                if (ModuleSettings.Properties.IntervalHours != value)
                {
                    ModuleSettings.Properties.IntervalHours = value;
                    ModuleSettings.Properties.IntervalStartDateTime = DateTimeOffset.Now;
                    EnsureInterval();
                    NotifyPropertyChanged();
                }
            }
        }

        public uint IntervalMinutes
        {
            get => ModuleSettings.Properties.IntervalMinutes;
            set
            {
                if (ModuleSettings.Properties.IntervalMinutes != value)
                {
                    ModuleSettings.Properties.IntervalMinutes = value;
                    ModuleSettings.Properties.IntervalStartDateTime = DateTimeOffset.Now;
                    EnsureInterval();
                    NotifyPropertyChanged();
                }
            }
        }

        public DateTimeOffset ExpirationDateTime
        {
            get => ModuleSettings.Properties.ExpirationDateTime;
            set
            {
                if (ModuleSettings.Properties.ExpirationDateTime != value)
                {
                    // With an end in the past, Awake would turn off at once.
                    DateTimeOffset now = DateTimeOffset.Now;
                    ModuleSettings.Properties.ExpirationDateTime = value > now ? value : now.AddMinutes(5);
                    NotifyPropertyChanged();
                    OnPropertyChanged(nameof(ExpirationTime));
                }
            }
        }

        public TimeSpan ExpirationTime
        {
            // Without the seconds, which the picker would otherwise take off the end.
            get => new(ExpirationDateTime.Hour, ExpirationDateTime.Minute, 0);
            set
            {
                if (ExpirationTime != value)
                {
                    // A time that has passed today is meant for tomorrow.
                    DateTime end = ExpirationDateTime.Date + value;
                    ExpirationDateTime = end > DateTime.Now ? end : DateTime.Today.AddDays(1) + value;
                }
            }
        }

        public bool UseSchedule
        {
            get => ModuleSettings.Properties.UseSchedule;
            set
            {
                if (ModuleSettings.Properties.UseSchedule != value)
                {
                    ModuleSettings.Properties.UseSchedule = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public TimeSpan ScheduleStart
        {
            get => TimeSpan.FromMinutes(ModuleSettings.Properties.ScheduleStart);
            set
            {
                if (ScheduleStart != value)
                {
                    ModuleSettings.Properties.ScheduleStart = (uint)value.TotalMinutes;
                    NotifyPropertyChanged();
                }
            }
        }

        public TimeSpan ScheduleEnd
        {
            get => TimeSpan.FromMinutes(ModuleSettings.Properties.ScheduleEnd);
            set
            {
                if (ScheduleEnd != value)
                {
                    ModuleSettings.Properties.ScheduleEnd = (uint)value.TotalMinutes;
                    NotifyPropertyChanged();
                }
            }
        }

        /// <summary>
        /// Gets the days of the week in the order of the region.
        /// </summary>
        public IReadOnlyList<AwakeScheduleDay> ScheduleDays { get; }

        /// <summary>
        /// Gets the apps that turn Awake on, by the names of their files.
        /// </summary>
        public IReadOnlyList<string> Apps { get; private set; } = [];

        public HotkeySettings ActivationShortcut
        {
            get => ModuleSettings.Properties.ActivationShortcut;
            set
            {
                if (ModuleSettings.Properties.ActivationShortcut != value)
                {
                    // The Reset button passes null.
                    ModuleSettings.Properties.ActivationShortcut = value ?? AwakeProperties.DefaultActivationShortcut;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool ShowTrayIcon
        {
            get => ModuleSettings.Properties.ShowTrayIcon;
            set
            {
                if (ModuleSettings.Properties.ShowTrayIcon != value)
                {
                    ModuleSettings.Properties.ShowTrayIcon = value;
                    NotifyPropertyChanged();
                }
            }
        }

        public bool ToggleOnLeftClick
        {
            get => ModuleSettings.Properties.ToggleOnLeftClick;
            set
            {
                if (ModuleSettings.Properties.ToggleOnLeftClick != value)
                {
                    ModuleSettings.Properties.ToggleOnLeftClick = value;
                    NotifyPropertyChanged();
                }
            }
        }

        /// <summary>
        /// Gets the names of the intervals in the tray menu.
        /// </summary>
        public IReadOnlyList<string> TrayTimeNames { get; private set; } = [];

        private IEnumerable<KeyValuePair<string, uint>> TrayTimes => ModuleSettings.Properties.CustomTrayTimes.Count > 0
            ? ModuleSettings.Properties.CustomTrayTimes
            : DefaultTrayTimes.Select(seconds => KeyValuePair.Create(GetName(TimeSpan.FromSeconds(seconds)), seconds));

        public override Dictionary<string, HotkeySettings[]> GetAllHotkeySettings() => new() { [ModuleName] = [ActivationShortcut] };

        public void AddTrayTime(double hours, double minutes)
        {
            uint seconds = ((uint)hours * 3600) + ((uint)minutes * 60);

            if (seconds > 0)
            {
                SetTrayTimes(TrayTimes.Append(new(GetName(TimeSpan.FromSeconds(seconds)), seconds)));
            }
        }

        public void RemoveTrayTime(string name)
        {
            SetTrayTimes(TrayTimes.Where(time => time.Key != name));
        }

        /// <summary>
        /// Adds an app by its name, with or without the path and the extension.
        /// </summary>
        public void AddApp(string name)
        {
            name = Path.GetFileName(name.Trim(' ', '"'));

            if (name.Length > 0)
            {
                name = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
                SetApps(Apps.Append(name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase));
            }
        }

        public void LetSleepOnBattery() => AllowSleepOnBattery = true;

        public void RemoveApp(string name)
        {
            SetApps(Apps.Where(app => app != name));
        }

        public void NotifyPropertyChanged([CallerMemberName] string propertyName = null)
        {
            Logger.LogInfo($"Changed the property {propertyName}");
            OnPropertyChanged(propertyName);
        }

        public void RefreshEnabledState()
        {
            OnPropertyChanged(nameof(IsEnabled));
            OnPropertyChanged(nameof(IsTimeConfigurationEnabled));
            OnPropertyChanged(nameof(IsScreenConfigurationPossibleEnabled));
            OnPropertyChanged(nameof(IsExpirationConfigurationEnabled));
            OnPropertyChanged(nameof(CanOverheat));
        }

        public void RefreshModuleSettings()
        {
            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(KeepDisplayOn));
            OnPropertyChanged(nameof(AllowDisplayOffWhileLocked));
            OnPropertyChanged(nameof(EndAction));
            OnPropertyChanged(nameof(AllowSleepOnBattery));
            OnPropertyChanged(nameof(KeepAwakeWithLidClosed));
            OnPropertyChanged(nameof(CanOverheat));
            OnPropertyChanged(nameof(TurnOffAtRestart));
            OnPropertyChanged(nameof(IntervalHours));
            OnPropertyChanged(nameof(IntervalMinutes));
            OnPropertyChanged(nameof(ExpirationDateTime));
            OnPropertyChanged(nameof(ExpirationTime));
            OnPropertyChanged(nameof(UseSchedule));
            OnPropertyChanged(nameof(ScheduleStart));
            OnPropertyChanged(nameof(ScheduleEnd));
            OnPropertyChanged(nameof(ShowTrayIcon));
            OnPropertyChanged(nameof(ToggleOnLeftClick));
            RefreshTrayTimes();
            RefreshApps();

            foreach (AwakeScheduleDay day in ScheduleDays)
            {
                day.Refresh();
            }

            // New settings do not know whether their shortcut has a conflict.
            ApplyConflictUpdates(GetAllHotkeySettings());
            OnPropertyChanged(nameof(ActivationShortcut));
        }

        // Without any time, the interval would be over at once.
        private void EnsureInterval()
        {
            if (IntervalMinutes == 0 && IntervalHours == 0)
            {
                ModuleSettings.Properties.IntervalMinutes = 1;
                OnPropertyChanged(nameof(IntervalMinutes));
            }
        }

        private void SetTrayTimes(IEnumerable<KeyValuePair<string, uint>> times)
        {
            // Copied, because the times come from the dictionary.
            KeyValuePair<string, uint>[] sortedTimes = [.. times.DistinctBy(time => time.Key).OrderBy(time => time.Value)];
            ModuleSettings.Properties.CustomTrayTimes.Clear();

            foreach ((string name, uint seconds) in sortedTimes)
            {
                ModuleSettings.Properties.CustomTrayTimes.Add(name, seconds);
            }

            RefreshTrayTimes();
        }

        private void RefreshTrayTimes()
        {
            string[] names = [.. TrayTimes.Select(time => time.Key)];

            if (!names.SequenceEqual(TrayTimeNames))
            {
                TrayTimeNames = names;
                NotifyPropertyChanged(nameof(TrayTimeNames));
            }
        }

        private void SetApps(IEnumerable<string> apps)
        {
            ModuleSettings.Properties.Apps = [.. apps];
            RefreshApps();
        }

        private void RefreshApps()
        {
            if (!ModuleSettings.Properties.Apps.SequenceEqual(Apps))
            {
                Apps = ModuleSettings.Properties.Apps.ToArray();
                NotifyPropertyChanged(nameof(Apps));
            }
        }

        private string GetName(TimeSpan time)
        {
            (int Count, string One, string Many)[] parts = [((int)time.TotalHours, "Awake_Hour", "Awake_Hours"), (time.Minutes, "Awake_Minute", "Awake_Minutes")];

            return string.Join(' ', parts
                .Where(part => part.Count > 0)
                .Select(part => string.Format(CultureInfo.CurrentCulture, _getText(part.Count == 1 ? part.One : part.Many), part.Count)));
        }

        private bool _enabledStateIsGPOConfigured;
        private bool _enabledGPOConfiguration;
        private AwakeSettings _moduleSettings;
        private bool _isEnabled;
    }
}
