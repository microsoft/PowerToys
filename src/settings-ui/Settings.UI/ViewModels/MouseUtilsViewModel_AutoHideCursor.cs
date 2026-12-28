// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.CompilerServices;

using global::PowerToys.GPOWrapper;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class MouseUtilsViewModel : PageViewModelBase
    {
        private GpoRuleConfigured _autoHideCursorEnabledGpoRuleConfiguration;
        private bool _autoHideCursorEnabledStateIsGPOConfigured;
        private bool _isAutoHideCursorEnabled;
        private bool _autoHideCursorHideOnTyping;
        private bool _autoHideCursorHideOnIdle;
        private int _autoHideCursorIdleDelaySeconds;

        private AutoHideCursorSettings AutoHideCursorSettingsConfig { get; set; }

        private void InitializeAutoHideCursorSettings(ISettingsRepository<AutoHideCursorSettings> autoHideCursorSettingsRepository)
        {
            ArgumentNullException.ThrowIfNull(autoHideCursorSettingsRepository);

            AutoHideCursorSettingsConfig = autoHideCursorSettingsRepository.SettingsConfig;
            AutoHideCursorSettingsConfig.UpgradeSettingsConfiguration();
            _autoHideCursorHideOnTyping = AutoHideCursorSettingsConfig.Properties.HideOnTyping.Value;
            _autoHideCursorHideOnIdle = AutoHideCursorSettingsConfig.Properties.HideOnIdle.Value;
            _autoHideCursorIdleDelaySeconds = Math.Clamp(
                AutoHideCursorSettingsConfig.Properties.IdleDelayMs.Value,
                AutoHideCursorProperties.MinimumIdleDelayMs,
                AutoHideCursorProperties.MaximumIdleDelayMs) / 1000;
        }

        private void InitializeAutoHideCursorEnabledValues()
        {
            _autoHideCursorEnabledGpoRuleConfiguration = GPOWrapper.GetConfiguredAutoHideCursorEnabledValue();
            _autoHideCursorEnabledStateIsGPOConfigured =
                _autoHideCursorEnabledGpoRuleConfiguration == GpoRuleConfigured.Disabled ||
                _autoHideCursorEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            if (_autoHideCursorEnabledGpoRuleConfiguration == GpoRuleConfigured.Disabled || _autoHideCursorEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled)
            {
                _isAutoHideCursorEnabled = _autoHideCursorEnabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            }
            else
            {
                _isAutoHideCursorEnabled = GeneralSettingsConfig.Enabled.AutoHideCursor;
            }
        }

        public bool IsAutoHideCursorEnabled
        {
            get => _isAutoHideCursorEnabled;
            set
            {
                if (_autoHideCursorEnabledStateIsGPOConfigured)
                {
                    return;
                }

                if (_isAutoHideCursorEnabled != value)
                {
                    _isAutoHideCursorEnabled = value;
                    GeneralSettingsConfig.Enabled.AutoHideCursor = value;
                    OnPropertyChanged(nameof(IsAutoHideCursorEnabled));
                    OnPropertyChanged(nameof(IsAutoHideCursorIdleDelayEnabled));

                    OutGoingGeneralSettings outgoing = new OutGoingGeneralSettings(GeneralSettingsConfig);
                    SendConfigMSG(outgoing.ToString());
                    NotifyAutoHideCursorPropertyChanged();
                }
            }
        }

        public bool IsAutoHideCursorEnabledGpoConfigured => _autoHideCursorEnabledStateIsGPOConfigured;

        public bool AutoHideCursorHideOnTyping
        {
            get => _autoHideCursorHideOnTyping;
            set
            {
                if (_autoHideCursorHideOnTyping != value)
                {
                    _autoHideCursorHideOnTyping = value;
                    AutoHideCursorSettingsConfig.Properties.HideOnTyping.Value = value;
                    NotifyAutoHideCursorPropertyChanged();
                }
            }
        }

        public bool AutoHideCursorHideOnIdle
        {
            get => _autoHideCursorHideOnIdle;
            set
            {
                if (_autoHideCursorHideOnIdle != value)
                {
                    _autoHideCursorHideOnIdle = value;
                    AutoHideCursorSettingsConfig.Properties.HideOnIdle.Value = value;
                    OnPropertyChanged(nameof(IsAutoHideCursorIdleDelayEnabled));
                    NotifyAutoHideCursorPropertyChanged();
                }
            }
        }

        public int AutoHideCursorIdleDelaySeconds
        {
            get => _autoHideCursorIdleDelaySeconds;
            set
            {
                int normalizedValue = Math.Clamp(
                    value,
                    AutoHideCursorProperties.MinimumIdleDelayMs / 1000,
                    AutoHideCursorProperties.MaximumIdleDelayMs / 1000);
                if (_autoHideCursorIdleDelaySeconds != normalizedValue)
                {
                    _autoHideCursorIdleDelaySeconds = normalizedValue;
                    AutoHideCursorSettingsConfig.Properties.IdleDelayMs.Value = normalizedValue * 1000;
                    NotifyAutoHideCursorPropertyChanged();
                }
            }
        }

        public bool IsAutoHideCursorIdleDelayEnabled => _isAutoHideCursorEnabled && _autoHideCursorHideOnIdle;

        private void NotifyAutoHideCursorPropertyChanged([CallerMemberName] string propertyName = null)
        {
            OnPropertyChanged(propertyName);

            SndAutoHideCursorSettings outsettings = new SndAutoHideCursorSettings(AutoHideCursorSettingsConfig);
            SndModuleSettings<SndAutoHideCursorSettings> ipcMessage = new SndModuleSettings<SndAutoHideCursorSettings>(outsettings);
            SendConfigMSG(ipcMessage.ToJsonString());
            SettingsUtils.SaveSettings(AutoHideCursorSettingsConfig.ToJsonString(), AutoHideCursorSettings.ModuleName);
        }
    }
}
