// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Text.Json;
using global::PowerToys.GPOWrapper;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.SerializationContext;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    internal sealed class WslPathViewModel : Observable
    {
        private readonly ISettingsRepository<GeneralSettings> _repository;
        private readonly Func<string, int> _sendSettings;
        private readonly WslPathSettings _settings;
        private GpoRuleConfigured _policy;

        public WslPathViewModel(SettingsUtils settingsUtils, ISettingsRepository<GeneralSettings> repository, Func<string, int> sendSettings)
        {
            ArgumentNullException.ThrowIfNull(settingsUtils);
            _repository = repository;
            _sendSettings = sendSettings;
            _settings = settingsUtils.GetSettingsOrDefault<WslPathSettings>(WslPathSettings.ModuleName);
            _settings.Properties ??= new WslPathProperties();
            _settings.Properties.StartStoppedDistributions ??= new BoolProperty(false);
            RefreshEnabledState();
        }

        public bool IsEnabledGpoConfigured => _policy is GpoRuleConfigured.Enabled or GpoRuleConfigured.Disabled;

        public bool IsEnabled
        {
            get => IsEnabledGpoConfigured ? _policy == GpoRuleConfigured.Enabled : _repository.SettingsConfig.Enabled.WslPath;
            set
            {
                var generalSettings = _repository.SettingsConfig;
                if (IsEnabledGpoConfigured || generalSettings.Enabled.WslPath == value)
                {
                    return;
                }

                generalSettings.Enabled.WslPath = value;
                _sendSettings(new OutGoingGeneralSettings(generalSettings).ToString());
                OnPropertyChanged(nameof(IsEnabled));
            }
        }

        public bool StartStoppedDistributions
        {
            get => _settings.Properties.StartStoppedDistributions.Value;
            set
            {
                if (_settings.Properties.StartStoppedDistributions.Value == value)
                {
                    return;
                }

                _settings.Properties.StartStoppedDistributions.Value = value;
                _sendSettings(string.Format(
                    CultureInfo.InvariantCulture,
                    "{{ \"powertoys\": {{ \"{0}\": {1} }} }}",
                    WslPathSettings.ModuleName,
                    JsonSerializer.Serialize(_settings, SourceGenerationContextContext.Default.WslPathSettings)));
                OnPropertyChanged(nameof(StartStoppedDistributions));
            }
        }

        public void RefreshEnabledState()
        {
            _policy = ModuleGpoHelper.GetModuleGpoConfiguration(ModuleType.WslPath);
            OnPropertyChanged(nameof(IsEnabledGpoConfigured));
            OnPropertyChanged(nameof(IsEnabled));
        }
    }
}
