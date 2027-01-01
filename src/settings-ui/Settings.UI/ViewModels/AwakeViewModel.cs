// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class AwakeViewModel : Observable
    {
        // What Awake offers without any custom intervals, in seconds.
        private static readonly uint[] DefaultTrayTimes = [1800, 3600, 7200];

        private readonly Func<string, string> _getText;

        public AwakeViewModel(Func<string, string> getText)
        {
            _getText = getText;
        }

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

        public bool IsExpirationConfigurationEnabled => ModuleSettings.Properties.Mode == AwakeMode.EXPIRABLE && IsEnabled;

        public bool IsTimeConfigurationEnabled => ModuleSettings.Properties.Mode == AwakeMode.TIMED && IsEnabled;

        public bool IsScreenConfigurationPossibleEnabled => ModuleSettings.Properties.Mode != AwakeMode.PASSIVE && IsEnabled;

        public AwakeMode Mode
        {
            get => ModuleSettings.Properties.Mode;
            set
            {
                if (ModuleSettings.Properties.Mode != value)
                {
                    ModuleSettings.Properties.Mode = value;
                    ModuleSettings.Properties.IntervalStartDateTime = value == AwakeMode.TIMED ? DateTimeOffset.Now : null;

                    if (value == AwakeMode.TIMED && IntervalMinutes == 0 && IntervalHours == 0)
                    {
                        // Handle the special case where both hours and minutes are zero.
                        // Otherwise, this will reset to passive very quickly in the UI.
                        ModuleSettings.Properties.IntervalMinutes = 1;
                        OnPropertyChanged(nameof(IntervalMinutes));
                    }
                    else if (value == AwakeMode.EXPIRABLE && ExpirationDateTime <= DateTimeOffset.Now)
                    {
                        // To make sure that we're not tracking expirable keep-awake in the past,
                        // let's make sure that every time it's enabled from the settings UI, it's
                        // five (5) minutes into the future.
                        ExpirationDateTime = DateTimeOffset.Now.AddMinutes(5);

                        // The expiration date/time is updated and will send the notification
                        // but we need to do this manually for the expiration time that is
                        // bound to the time control on the settings page.
                        OnPropertyChanged(nameof(ExpirationTime));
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
            get => ModuleSettings.Properties.KeepDisplayOn;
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
                }
            }
        }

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
                    ModuleSettings.Properties.ExpirationDateTime = value;
                    NotifyPropertyChanged();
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
                    ExpirationDateTime = new DateTime(ExpirationDateTime.Year, ExpirationDateTime.Month, ExpirationDateTime.Day, value.Hours, value.Minutes, value.Seconds);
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
        }

        public void RefreshModuleSettings()
        {
            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(KeepDisplayOn));
            OnPropertyChanged(nameof(AllowDisplayOffWhileLocked));
            OnPropertyChanged(nameof(AllowSleepOnBattery));
            OnPropertyChanged(nameof(TurnOffAtRestart));
            OnPropertyChanged(nameof(IntervalHours));
            OnPropertyChanged(nameof(IntervalMinutes));
            OnPropertyChanged(nameof(ExpirationDateTime));
            OnPropertyChanged(nameof(ExpirationTime));
            OnPropertyChanged(nameof(ShowTrayIcon));
            OnPropertyChanged(nameof(ToggleOnLeftClick));
            RefreshTrayTimes();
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
