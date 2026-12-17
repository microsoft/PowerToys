// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using global::PowerToys.GPOWrapper;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.Library.Utilities;
using Microsoft.PowerToys.Settings.UI.SerializationContext;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class WordCountViewModel : PageViewModelBase
    {
        protected override string ModuleName => WordCountSettings.ModuleName;

        private readonly SettingsUtils settingsUtils;
        private readonly GeneralSettings generalSettings;
        private readonly WordCountSettings settings;
        private readonly Func<string, int> sendConfigMessage;
        private bool isEnabled;
        private bool isEnabledGpoConfigured;

        public WordCountViewModel(SettingsUtils settingsUtils, ISettingsRepository<GeneralSettings> settingsRepository, ISettingsRepository<WordCountSettings> moduleSettingsRepository, Func<string, int> ipcMSGCallBackFunc)
        {
            ArgumentNullException.ThrowIfNull(settingsUtils);
            ArgumentNullException.ThrowIfNull(settingsRepository);
            ArgumentNullException.ThrowIfNull(moduleSettingsRepository);
            ArgumentNullException.ThrowIfNull(ipcMSGCallBackFunc);

            this.settingsUtils = settingsUtils;
            generalSettings = settingsRepository.SettingsConfig;
            settings = moduleSettingsRepository.SettingsConfig;
            sendConfigMessage = ipcMSGCallBackFunc;
            InitializeEnabledValue();
        }

        public bool IsEnabled
        {
            get => isEnabled;
            set
            {
                if (isEnabledGpoConfigured || isEnabled == value)
                {
                    return;
                }

                isEnabled = value;
                generalSettings.Enabled.WordCount = value;
                sendConfigMessage(new OutGoingGeneralSettings(generalSettings).ToString());
                OnPropertyChanged(nameof(IsEnabled));
            }
        }

        public bool IsEnabledGpoConfigured => isEnabledGpoConfigured;

        public HotkeySettings ActivationShortcut
        {
            get => settings.Properties.ActivationShortcut;
            set
            {
                if (value == settings.Properties.ActivationShortcut)
                {
                    return;
                }

                settings.Properties.ActivationShortcut = value;
                OnPropertyChanged(nameof(ActivationShortcut));
                settingsUtils.SaveSettings(settings.ToJsonString(), WordCountSettings.ModuleName);
                sendConfigMessage(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{{ \"powertoys\": {{ \"{0}\": {1} }} }}",
                        WordCountSettings.ModuleName,
                        JsonSerializer.Serialize(settings, SourceGenerationContextContext.Default.WordCountSettings)));
            }
        }

        public override Dictionary<string, HotkeySettings[]> GetAllHotkeySettings()
        {
            return new Dictionary<string, HotkeySettings[]>
            {
                [ModuleName] = [ActivationShortcut],
            };
        }

        public void RefreshEnabledState()
        {
            InitializeEnabledValue();
            OnPropertyChanged(nameof(IsEnabled));
            OnPropertyChanged(nameof(IsEnabledGpoConfigured));
        }

        private void InitializeEnabledValue()
        {
            var policy = GPOWrapper.GetConfiguredWordCountEnabledValue();
            isEnabledGpoConfigured = policy == GpoRuleConfigured.Enabled || policy == GpoRuleConfigured.Disabled;
            isEnabled = isEnabledGpoConfigured ? policy == GpoRuleConfigured.Enabled : generalSettings.Enabled.WordCount;
        }
    }
}
