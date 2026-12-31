// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Globalization;
using PowerToys.GPOWrapper;
using Windows.System.Power;

namespace Microsoft.PowerToys.Settings.UI.Views
{
    public sealed partial class AwakePage : NavigablePage, IRefreshablePage
    {
        private readonly SettingsRepository<GeneralSettings> _generalSettingsRepository;
        private readonly SettingsRepository<AwakeSettings> _moduleSettingsRepository;

        private readonly DispatcherQueue _dispatcherQueue;

        private readonly Func<string, int> _sendConfigMsg;

        private string _lastMessage;

        private AwakeViewModel ViewModel { get; set; }

        public AwakePage()
        {
            _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
            _sendConfigMsg = ShellPage.SendDefaultIPCMessage;

            // PowerToys can have another language than Windows.
            string language = ApplicationLanguages.PrimaryLanguageOverride;
            ViewModel = new AwakeViewModel(ResourceLoaderInstance.ResourceLoader.GetString, string.IsNullOrEmpty(language) ? CultureInfo.CurrentUICulture : CultureInfo.GetCultureInfo(language))
            {
                HasBattery = PowerManager.BatteryStatus != BatteryStatus.NotPresent,
                IsIndefiniteModeAllowed = GPOWrapper.GetAllowedAwakeIndefiniteModeValue() != GpoRuleConfigured.Disabled,
                IsKeepScreenOnAllowed = GPOWrapper.GetAllowedAwakeKeepScreenOnValue() != GpoRuleConfigured.Disabled,
                CanChangeLidAction = NativeMethods.CanChangeLidAction(),
            };
            ViewModel.PropertyChanged += ViewModel_PropertyChanged;

            _generalSettingsRepository = SettingsRepository<GeneralSettings>.GetInstance(SettingsUtils.Default);
            _moduleSettingsRepository = SettingsRepository<AwakeSettings>.GetInstance(SettingsUtils.Default);

            // We load the view model settings first.
            LoadSettings(_generalSettingsRepository, _moduleSettingsRepository);

            DataContext = ViewModel;

            // The repository outlives the page, which would never be freed while it listens.
            _moduleSettingsRepository.SettingsChanged += OnSettingsChanged;
            Unloaded += (s, e) =>
            {
                _moduleSettingsRepository.SettingsChanged -= OnSettingsChanged;
                ViewModel.Dispose();
            };

            InitializeComponent();
            Loaded += (s, e) => ViewModel.OnPageLoaded();
        }

        /// <summary>
        /// Triggered whenever a view model property changes. This is done in addition to the baked-in view model changes.
        /// </summary>
        /// <remarks>
        /// TODO: The logic here needs to be optimized since doing string comparison on values is not ideal.
        /// </remarks>
        /// <param name="sender">Sender of the change.</param>
        /// <param name="e">Property parameter.</param>
        private void ViewModel_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (_sendConfigMsg != null)
            {
                if (e.PropertyName == "IsEnabled")
                {
                    if (ViewModel.IsEnabled != _generalSettingsRepository.SettingsConfig.Enabled.Awake)
                    {
                        _generalSettingsRepository.SettingsConfig.Enabled.Awake = ViewModel.IsEnabled;

                        var generalSettingsMessage = new OutGoingGeneralSettings(_generalSettingsRepository.SettingsConfig).ToString();

                        Logger.LogInfo($"Saved general settings from Awake page.");
                        _sendConfigMsg(generalSettingsMessage);
                    }
                }
                else
                {
                    if (ViewModel.ModuleSettings != null)
                    {
                        string message = GetMessage(ViewModel.ModuleSettings);

                        // Events come without a change as well, and then the file can be newer than the page.
                        if (message != _lastMessage)
                        {
                            _lastMessage = message;
                            Logger.LogInfo($"Saved Awake settings from Awake page.");
                            _sendConfigMsg(message);
                        }
                    }
                }
            }
        }

        private static string GetMessage(AwakeSettings settings) => new SndModuleSettings<SndAwakeSettings>(new SndAwakeSettings(settings)).ToJsonString();

        private void LoadSettings(ISettingsRepository<GeneralSettings> generalSettingsRepository, ISettingsRepository<AwakeSettings> moduleSettingsRepository)
        {
            if (generalSettingsRepository != null)
            {
                if (moduleSettingsRepository != null)
                {
                    UpdateViewModelSettings(moduleSettingsRepository.SettingsConfig, generalSettingsRepository.SettingsConfig);
                }
                else
                {
                    throw new ArgumentNullException(nameof(moduleSettingsRepository));
                }
            }
            else
            {
                throw new ArgumentNullException(nameof(generalSettingsRepository));
            }
        }

        private void UpdateViewModelSettings(AwakeSettings awakeSettings, GeneralSettings generalSettings)
        {
            if (awakeSettings != null)
            {
                if (generalSettings != null)
                {
                    ViewModel.IsEnabled = generalSettings.Enabled.Awake;
                    _lastMessage = GetMessage(awakeSettings);
                    ViewModel.ModuleSettings = (AwakeSettings)awakeSettings.Clone();

                    UpdateEnabledState(generalSettings.Enabled.Awake);
                }
                else
                {
                    throw new ArgumentNullException(nameof(generalSettings));
                }
            }
            else
            {
                throw new ArgumentNullException(nameof(awakeSettings));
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

        private void OnSettingsChanged(AwakeSettings settings)
        {
            _dispatcherQueue.TryEnqueue(() => LoadSettings(_generalSettingsRepository, _moduleSettingsRepository));
        }

        private void ScheduleSwitch_Toggled(object sender, RoutedEventArgs e)
        {
            AwakeScheduleSettingsExpander.IsExpanded = ((ToggleSwitch)sender).IsOn;
        }

        private void AddAppFlyout_Opening(object sender, object e)
        {
            // These parts of Windows always run, and Awake would always be on.
            string[] windows = ["ApplicationFrameHost", "explorer", "TextInputHost"];
            NewApp.ItemsSource = Process.GetProcesses().Where(process => process.MainWindowHandle != 0).Select(process => process.ProcessName).Except(windows, StringComparer.OrdinalIgnoreCase).Order().Select(name => name + ".exe").ToArray();
        }

        private void AddApp_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.AddApp(NewApp.Text);
            NewApp.Text = string.Empty;
            AddAppFlyout.Hide();
        }

        private void RemoveApp_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.RemoveApp((string)((Button)sender).Tag);
        }

        private void AddTrayTime_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.AddTrayTime(NewTrayTimeHours.Value, NewTrayTimeMinutes.Value);
            AddTrayTimeFlyout.Hide();
        }

        private void RemoveTrayTime_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.RemoveTrayTime((string)((Button)sender).Tag);
        }

        public void RefreshEnabledState()
        {
            UpdateEnabledState(_generalSettingsRepository.SettingsConfig.Enabled.Awake);
            ViewModel.RefreshEnabledState();
        }
    }
}
