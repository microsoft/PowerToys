// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using PowerToys.GPOWrapper;

namespace Microsoft.PowerToys.Settings.UI.Views
{
    /// <summary>
    /// Awake is configured from its tray flyout (and the command line), so this page only turns the
    /// module on or off, sets the shortcut that opens the flyout, and points users there.
    /// </summary>
    public sealed partial class AwakePage : NavigablePage, IRefreshablePage
    {
        private readonly SettingsRepository<GeneralSettings> _generalSettingsRepository;

        private readonly Func<string, int> _sendConfigMsg;

        private AwakeViewModel ViewModel { get; set; }

        public AwakePage()
        {
            _sendConfigMsg = ShellPage.SendDefaultIPCMessage;

            ViewModel = new AwakeViewModel(SettingsUtils.Default, _sendConfigMsg);
            ViewModel.PropertyChanged += ViewModel_PropertyChanged;

            _generalSettingsRepository = SettingsRepository<GeneralSettings>.GetInstance(SettingsUtils.Default);

            UpdateEnabledState(_generalSettingsRepository.SettingsConfig.Enabled.Awake);

            DataContext = ViewModel;

            InitializeComponent();

            Loaded += (s, e) => ViewModel.OnPageLoaded();
            Unloaded += (s, e) => ViewModel?.Dispose();
        }

        private void ViewModel_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (_sendConfigMsg != null
                && e.PropertyName == nameof(AwakeViewModel.IsEnabled)
                && ViewModel.IsEnabled != _generalSettingsRepository.SettingsConfig.Enabled.Awake)
            {
                _generalSettingsRepository.SettingsConfig.Enabled.Awake = ViewModel.IsEnabled;

                var generalSettingsMessage = new OutGoingGeneralSettings(_generalSettingsRepository.SettingsConfig).ToString();

                Logger.LogInfo($"Saved general settings from Awake page.");
                _sendConfigMsg(generalSettingsMessage);
            }
        }

        /// <summary>
        /// Updates the tool enablement state.
        /// </summary>
        /// <param name="recommendedState">The state that is recommended for the tool, but can be overridden if a GPO policy is in place.</param>
        private void UpdateEnabledState(bool recommendedState)
        {
            var enabledGpoRuleConfiguration = GPOWrapper.GetConfiguredAwakeEnabledValue();

            if (enabledGpoRuleConfiguration == GpoRuleConfigured.Disabled || enabledGpoRuleConfiguration == GpoRuleConfigured.Enabled)
            {
                // Get the enabled state from GPO.
                ViewModel.IsEnabledGpoConfigured = true;
                ViewModel.EnabledGPOConfiguration = enabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            }
            else
            {
                ViewModel.IsEnabled = recommendedState;
            }
        }

        public void RefreshEnabledState()
        {
            UpdateEnabledState(_generalSettingsRepository.SettingsConfig.Enabled.Awake);
            ViewModel.RefreshEnabledState();
        }
    }
}
