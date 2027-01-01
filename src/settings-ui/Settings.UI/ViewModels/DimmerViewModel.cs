// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using global::PowerToys.GPOWrapper;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.SerializationContext;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class DimmerViewModel : PageViewModelBase
    {
        private const int TaskbarDimmingNever = 2;

        protected override string ModuleName => DimmerSettings.ModuleName;

        private SettingsUtils SettingsUtils { get; set; }

        private GeneralSettings GeneralSettingsConfig { get; set; }

        private DimmerSettings Settings { get; set; }

        private Func<string, int> SendConfigMSG { get; }

        private GpoRuleConfigured _enabledGpoRuleConfiguration;
        private bool _enabledStateIsGPOConfigured;
        private bool _isEnabled;

        public DimmerViewModel(SettingsUtils settingsUtils, ISettingsRepository<GeneralSettings> settingsRepository, ISettingsRepository<DimmerSettings> moduleSettingsRepository, Func<string, int> ipcMSGCallBackFunc)
        {
            ArgumentNullException.ThrowIfNull(settingsUtils);
            ArgumentNullException.ThrowIfNull(settingsRepository);
            ArgumentNullException.ThrowIfNull(moduleSettingsRepository);

            SettingsUtils = settingsUtils;
            GeneralSettingsConfig = settingsRepository.SettingsConfig;
            Settings = moduleSettingsRepository.SettingsConfig;
            SendConfigMSG = ipcMSGCallBackFunc;

            InitializeEnabledValue();
        }

        private void InitializeEnabledValue()
        {
            _enabledGpoRuleConfiguration = GPOWrapper.GetConfiguredDimmerEnabledValue();
            if (_enabledGpoRuleConfiguration == GpoRuleConfigured.Disabled || _enabledGpoRuleConfiguration == GpoRuleConfigured.Enabled)
            {
                // Get the enabled state from GPO.
                _enabledStateIsGPOConfigured = true;
                _isEnabled = _enabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            }
            else
            {
                _isEnabled = GeneralSettingsConfig.Enabled.Dimmer;
            }
        }

        public override Dictionary<string, HotkeySettings[]> GetAllHotkeySettings()
        {
            var hotkeysDict = new Dictionary<string, HotkeySettings[]>
            {
                [ModuleName] = [ActivationShortcut],
            };

            return hotkeysDict;
        }

        public bool IsEnabled
        {
            get => _isEnabled;

            set
            {
                if (_enabledStateIsGPOConfigured)
                {
                    // If it's GPO configured, shouldn't be able to change this state.
                    return;
                }

                if (value != _isEnabled)
                {
                    _isEnabled = value;

                    // Set the status in the general settings configuration
                    GeneralSettingsConfig.Enabled.Dimmer = value;
                    OutGoingGeneralSettings snd = new OutGoingGeneralSettings(GeneralSettingsConfig);

                    SendConfigMSG(snd.ToString());
                    OnPropertyChanged(nameof(IsEnabled));
                }
            }
        }

        public bool IsEnabledGpoConfigured
        {
            get => _enabledStateIsGPOConfigured;
        }

        public HotkeySettings ActivationShortcut
        {
            get => Settings.Properties.ActivationShortcut;

            set
            {
                if (value != Settings.Properties.ActivationShortcut)
                {
                    Settings.Properties.ActivationShortcut = value;
                    NotifySettingsChanged();
                }
            }
        }

        public bool DoNotActivateOnGameMode
        {
            get => Settings.Properties.DoNotActivateOnGameMode.Value;

            set
            {
                if (value != Settings.Properties.DoNotActivateOnGameMode.Value)
                {
                    Settings.Properties.DoNotActivateOnGameMode.Value = value;
                    NotifySettingsChanged();
                }
            }
        }

        public int Strength
        {
            get => Settings.Properties.Strength.Value;

            set
            {
                if (value != Settings.Properties.Strength.Value)
                {
                    Settings.Properties.Strength.Value = value;
                    NotifySettingsChanged();
                }
            }
        }

        // The index of the selected option: always, when inactive or never.
        public int TaskbarDimming
        {
            get => Settings.Properties.TaskbarDimming.Value;

            set
            {
                // A ComboBox reports -1 while it has no selection.
                if (value >= 0 && value != Settings.Properties.TaskbarDimming.Value)
                {
                    Settings.Properties.TaskbarDimming.Value = value;
                    NotifySettingsChanged();
                    OnPropertyChanged(nameof(IsTaskbarDimmingEnabled));
                }
            }
        }

        public bool IsTaskbarDimmingEnabled => TaskbarDimming != TaskbarDimmingNever;

        public int ExtraTaskbarDimming
        {
            get => Settings.Properties.ExtraTaskbarDimming.Value;

            set
            {
                if (value != Settings.Properties.ExtraTaskbarDimming.Value)
                {
                    Settings.Properties.ExtraTaskbarDimming.Value = value;
                    NotifySettingsChanged();
                }
            }
        }

        public bool AlwaysDimDesktop
        {
            get => Settings.Properties.AlwaysDimDesktop.Value;

            set
            {
                if (value != Settings.Properties.AlwaysDimDesktop.Value)
                {
                    Settings.Properties.AlwaysDimDesktop.Value = value;
                    NotifySettingsChanged();
                }
            }
        }

        public int ExtraDesktopDimming
        {
            get => Settings.Properties.ExtraDesktopDimming.Value;

            set
            {
                if (value != Settings.Properties.ExtraDesktopDimming.Value)
                {
                    Settings.Properties.ExtraDesktopDimming.Value = value;
                    NotifySettingsChanged();
                }
            }
        }

        public void RefreshEnabledState()
        {
            InitializeEnabledValue();
            OnPropertyChanged(nameof(IsEnabled));
        }

        private void NotifySettingsChanged([CallerMemberName] string propertyName = null)
        {
            OnPropertyChanged(propertyName);
            SettingsUtils.SaveSettings(Settings.ToJsonString(), DimmerSettings.ModuleName);

            // Using InvariantCulture as this is an IPC message
            SendConfigMSG(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{{ \"powertoys\": {{ \"{0}\": {1} }} }}",
                    DimmerSettings.ModuleName,
                    JsonSerializer.Serialize(Settings, SourceGenerationContextContext.Default.DimmerSettings)));
        }
    }
}
