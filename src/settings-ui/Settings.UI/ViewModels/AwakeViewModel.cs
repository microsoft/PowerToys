// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    /// <summary>
    /// Backs the Awake settings page. Keep-awake sessions are configured from the Awake flyout, so
    /// the page only turns the module on or off and sets the shortcut that opens the flyout.
    /// </summary>
    public partial class AwakeViewModel : PageViewModelBase
    {
        private readonly SettingsUtils _settingsUtils;
        private readonly Func<string, int> _sendConfigMsg;
        private readonly AwakeSettings _settings;

        public AwakeViewModel(SettingsUtils settingsUtils, Func<string, int> ipcMSGCallBackFunc)
        {
            ArgumentNullException.ThrowIfNull(settingsUtils);

            _settingsUtils = settingsUtils;
            _sendConfigMsg = ipcMSGCallBackFunc;
            _settings = settingsUtils.GetSettingsOrDefault<AwakeSettings>(AwakeSettings.ModuleName);
        }

        protected override string ModuleName => AwakeSettings.ModuleName;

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

        public HotkeySettings ActivationShortcut
        {
            get => _settings.Properties.ActivationShortcut;
            set
            {
                // Compare before coalescing so resetting with null still raises PropertyChanged when the
                // shortcut is already the default; ShortcutControl depends on this.
                if (EqualityComparer<HotkeySettings>.Default.Equals(_settings.Properties.ActivationShortcut, value))
                {
                    return;
                }

                _settings.Properties.ActivationShortcut = value ?? _settings.Properties.DefaultActivationShortcut;
                NotifyPropertyChanged();
                SaveActivationShortcut();
            }
        }

        public override Dictionary<string, HotkeySettings[]> GetAllHotkeySettings()
        {
            return new Dictionary<string, HotkeySettings[]>
            {
                [ModuleName] = [ActivationShortcut],
            };
        }

        public void NotifyPropertyChanged([CallerMemberName] string propertyName = null)
        {
            Logger.LogInfo($"Changed the property {propertyName}");
            OnPropertyChanged(propertyName);
        }

        public void RefreshEnabledState()
        {
            OnPropertyChanged(nameof(IsEnabled));
        }

        private void SaveActivationShortcut()
        {
            // The flyout writes the session (mode, duration, screen options) to the same file while this
            // page is open, so start from what is on disk rather than the copy loaded with the page.
            AwakeSettings latest = _settingsUtils.GetSettingsOrDefault<AwakeSettings>(AwakeSettings.ModuleName);
            latest.Properties.ActivationShortcut = _settings.Properties.ActivationShortcut;
            string json = latest.ToJsonString();

            // Saved here as well because the runner only forwards module settings while Awake is enabled.
            _settingsUtils.SaveSettings(json, AwakeSettings.ModuleName);

            _sendConfigMsg?.Invoke(string.Format(
                CultureInfo.InvariantCulture,
                "{{ \"powertoys\": {{ \"{0}\": {1} }} }}",
                AwakeSettings.ModuleName,
                json));
        }

        private bool _enabledStateIsGPOConfigured;
        private bool _enabledGPOConfiguration;
        private bool _isEnabled;
    }
}
