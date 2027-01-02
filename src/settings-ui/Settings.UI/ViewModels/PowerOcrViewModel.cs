// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Timers;
using global::PowerToys.GPOWrapper;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Enumerations;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.SerializationContext;
using Microsoft.PowerToys.Settings.UI.Services;
using Microsoft.UI.Dispatching;
using Windows.Globalization;
using Windows.Media.Ocr;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    public partial class PowerOcrViewModel : PageViewModelBase
    {
        protected override string ModuleName => PowerOcrSettings.ModuleName;

        private bool _disposed;

        // Delay saving of settings in order to avoid calling save multiple times and hitting file in use exception. If there is no other request to save settings in given interval, we proceed to save it; otherwise, we schedule saving it after this interval
        private const int SaveSettingsDelayInMs = 500;

        private GeneralSettings GeneralSettingsConfig { get; set; }

        // Always the repository's current instance: it is replaced each time settings.json changes.
        private PowerOcrSettings PowerOcrSettingsConfig => _powerOcrSettingsRepository.SettingsConfig;

        private readonly SettingsUtils _settingsUtils;
        private readonly System.Threading.Lock _delayedActionLock = new System.Threading.Lock();

        private readonly ISettingsRepository<PowerOcrSettings> _powerOcrSettingsRepository;
        private readonly DispatcherQueue _dispatcherQueue;
        private Timer _delayedTimer;
        private PowerOcrSettings _lastAppliedSettings;

        private GpoRuleConfigured _enabledGpoRuleConfiguration;
        private bool _enabledStateIsGPOConfigured;
        private bool _isEnabled;
        private int _languageIndex;
        private List<Language> possibleOcrLanguages;

        public ObservableCollection<string> AvailableLanguages { get; } = new ObservableCollection<string>();

        public int LanguageIndex
        {
            get
            {
                return _languageIndex;
            }

            set
            {
                if (value != _languageIndex)
                {
                    _languageIndex = value;
                    var settings = PowerOcrSettingsConfig;
                    if (settings != null && _languageIndex < possibleOcrLanguages.Count && _languageIndex >= 0)
                    {
                        settings.Properties.PreferredLanguage = possibleOcrLanguages[_languageIndex].NativeName;
                        NotifySettingsChanged();
                    }

                    OnPropertyChanged(nameof(LanguageIndex));
                }
            }
        }

        private Func<string, int> SendConfigMSG { get; }

        public PowerOcrViewModel(
            SettingsUtils settingsUtils,
            ISettingsRepository<GeneralSettings> settingsRepository,
            ISettingsRepository<PowerOcrSettings> powerOcrsettingsRepository,
            Func<string, int> ipcMSGCallBackFunc)
            : this(settingsUtils, settingsRepository, powerOcrsettingsRepository, ipcMSGCallBackFunc, DispatcherQueue.GetForCurrentThread())
        {
        }

        internal PowerOcrViewModel(
            SettingsUtils settingsUtils,
            ISettingsRepository<GeneralSettings> settingsRepository,
            ISettingsRepository<PowerOcrSettings> powerOcrsettingsRepository,
            Func<string, int> ipcMSGCallBackFunc,
            DispatcherQueue dispatcherQueue)
        {
            // To obtain the general settings configurations of PowerToys Settings.
            ArgumentNullException.ThrowIfNull(settingsRepository);

            GeneralSettingsConfig = settingsRepository.SettingsConfig;

            // To obtain the settings configurations of Fancy zones.
            ArgumentNullException.ThrowIfNull(settingsRepository);

            _settingsUtils = settingsUtils ?? throw new ArgumentNullException(nameof(settingsUtils));

            ArgumentNullException.ThrowIfNull(powerOcrsettingsRepository);

            _powerOcrSettingsRepository = powerOcrsettingsRepository;

            InitializeEnabledValue();

            // set the callback functions value to handle outgoing IPC message.
            SendConfigMSG = ipcMSGCallBackFunc;

            _delayedTimer = new Timer();
            _delayedTimer.Interval = SaveSettingsDelayInMs;
            _delayedTimer.Elapsed += DelayedTimer_Tick;
            _delayedTimer.AutoReset = false;

            _dispatcherQueue = dispatcherQueue;
            _lastAppliedSettings = PowerOcrSettingsConfig;
            _powerOcrSettingsRepository.SettingsChanged += OnPowerOcrSettingsChanged;
        }

        private void InitializeEnabledValue()
        {
            _enabledGpoRuleConfiguration = GPOWrapper.GetConfiguredTextExtractorEnabledValue();
            if (_enabledGpoRuleConfiguration == GpoRuleConfigured.Disabled || _enabledGpoRuleConfiguration == GpoRuleConfigured.Enabled)
            {
                // Get the enabled state from GPO.
                _enabledStateIsGPOConfigured = true;
                _isEnabled = _enabledGpoRuleConfiguration == GpoRuleConfigured.Enabled;
            }
            else
            {
                _isEnabled = GeneralSettingsConfig.Enabled.PowerOcr;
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

                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    OnPropertyChanged(nameof(IsEnabled));

                    // Set the status of PowerOcr in the general settings
                    GeneralSettingsConfig.Enabled.PowerOcr = value;
                    var outgoing = new OutGoingGeneralSettings(GeneralSettingsConfig);

                    SendConfigMSG(outgoing.ToString());
                }
            }
        }

        public bool IsWin11OrGreater
        {
            get => OSVersionHelper.IsWindows11();
        }

        public bool IsEnabledGpoConfigured
        {
            get => _enabledStateIsGPOConfigured;
        }

        public HotkeySettings ActivationShortcut
        {
            get => PowerOcrSettingsConfig.Properties.ActivationShortcut;
            set
            {
                var settings = PowerOcrSettingsConfig;
                if (settings.Properties.ActivationShortcut != value)
                {
                    settings.Properties.ActivationShortcut = value ?? settings.Properties.DefaultActivationShortcut;
                    OnPropertyChanged(nameof(ActivationShortcut));

                    _settingsUtils.SaveSettings(settings.ToJsonString(), PowerOcrSettings.ModuleName);
                    NotifySettingsChanged();
                }
            }
        }

        public int DefaultCaptureMode
        {
            get => (int)PowerOcrSettingsConfig.Properties.DefaultCaptureMode;
            set
            {
                var settings = PowerOcrSettingsConfig;
                var mode = (PowerOcrCaptureMode)value;
                if (Enum.IsDefined(mode) && mode != settings.Properties.DefaultCaptureMode)
                {
                    settings.Properties.DefaultCaptureMode = mode;
                    OnPropertyChanged(nameof(DefaultCaptureMode));

                    _settingsUtils.SaveSettings(settings.ToJsonString(), PowerOcrSettings.ModuleName);
                }
            }
        }

        // Runs on a FileSystemWatcher thread, so it only hands the work to the UI thread.
        private void OnPowerOcrSettingsChanged(PowerOcrSettings newSettings)
        {
            if (_disposed)
            {
                return;
            }

            if (_dispatcherQueue == null || _dispatcherQueue.HasThreadAccess)
            {
                ApplyReloadedSettings();
            }
            else if (!_dispatcherQueue.TryEnqueue(ApplyReloadedSettings))
            {
                Logger.LogWarning("Failed to queue a Text Extractor settings refresh.");
            }
        }

        // Refreshes the bindings only. It must never save, send IPC or touch the language list,
        // because our own saves come back through here.
        private void ApplyReloadedSettings()
        {
            if (_disposed)
            {
                return;
            }

            // Reads the newest settings, so reload events that are still queued become no-ops.
            var latest = PowerOcrSettingsConfig;
            var previous = _lastAppliedSettings;
            if (latest.Properties is null)
            {
                // A hand-edited or DSC "properties": null would crash every getter, so keep the shown properties in memory.
                latest.Properties = previous.Properties;
            }

            if (ReferenceEquals(previous, latest))
            {
                return;
            }

            _lastAppliedSettings = latest;

            if (previous.Properties.DefaultCaptureMode != latest.Properties.DefaultCaptureMode)
            {
                OnPropertyChanged(nameof(DefaultCaptureMode));
            }

            var shownShortcut = previous.Properties.ActivationShortcut;
            var latestShortcut = latest.Properties.ActivationShortcut;
            if (latestShortcut is null)
            {
                // A hand-edited null would crash the binding and the next conflict update, so keep the shown shortcut in memory.
                latest.Properties.ActivationShortcut = shownShortcut;
            }
            else if (!ReferenceEquals(shownShortcut, latestShortcut))
            {
                if (HasSameKeys(shownShortcut, latestShortcut))
                {
                    // Same shortcut in a new object: carry the conflict state over before the control rebinds to it.
                    latestShortcut.HasConflict = shownShortcut.HasConflict;
                    latestShortcut.IsSystemConflict = shownShortcut.IsSystemConflict;
                    latestShortcut.ConflictDescription = shownShortcut.ConflictDescription;
                }
                else
                {
                    GlobalHotkeyConflictManager.Instance?.RequestAllConflicts();
                }

                // GetAllHotkeySettings() now returns the new object, so the control must show that one.
                OnPropertyChanged(nameof(ActivationShortcut));
            }
        }

        // HotkeySettings is a record, so == also compares the conflict state and event handlers.
        private static bool HasSameKeys(HotkeySettings a, HotkeySettings b)
        {
            return a is not null && b is not null
                && a.Win == b.Win && a.Ctrl == b.Ctrl && a.Alt == b.Alt && a.Shift == b.Shift && a.Code == b.Code;
        }

        internal void UpdateLanguages()
        {
            UpdateLanguages(OcrEngine.AvailableRecognizerLanguages);
        }

        internal void UpdateLanguages(IEnumerable<Language> ocrLanguages)
        {
            int preferredLanguageIndex = -1;
            int systemLanguageIndex = -1;
            CultureInfo systemCulture = CultureInfo.CurrentUICulture;

            // get the list of all installed OCR languages. While processing them, search for the previously preferred language and also for the current ui language
            possibleOcrLanguages = ocrLanguages.OrderBy(x => x.NativeName).ToList();
            AvailableLanguages.Clear();
            foreach (Language language in possibleOcrLanguages)
            {
                // PreferredLanguage is persisted as NativeName (see LanguageIndex) and matched the same way by Text Extractor.
                if (PowerOcrSettingsConfig.Properties.PreferredLanguage?.Equals(language.NativeName, StringComparison.OrdinalIgnoreCase) == true)
                {
                    preferredLanguageIndex = AvailableLanguages.Count;
                }

                if (systemCulture.DisplayName.Equals(language.DisplayName, StringComparison.Ordinal) || systemCulture.Parent.DisplayName.Equals(language.DisplayName, StringComparison.Ordinal))
                {
                    systemLanguageIndex = AvailableLanguages.Count;
                }

                AvailableLanguages.Add(EnsureStartUpper(language.NativeName));
            }

            // if the previously stored preferred language is not available (has been deleted or this is the first run with language preference)
            if (preferredLanguageIndex == -1)
            {
                // try to use the current ui language. If it is also not available, set the first language as preferred (to have any selected language)
                if (systemLanguageIndex >= 0)
                {
                    preferredLanguageIndex = systemLanguageIndex;
                }
                else
                {
                    preferredLanguageIndex = 0;
                }
            }

            // set the language index -> the preferred language gets selected in the combo box
            LanguageIndex = preferredLanguageIndex;
        }

        private void ScheduleSavingOfSettings()
        {
            lock (_delayedActionLock)
            {
                if (_delayedTimer.Enabled)
                {
                    _delayedTimer.Stop();
                }

                _delayedTimer.Start();
            }
        }

        private void DelayedTimer_Tick(object sender, EventArgs e)
        {
            lock (_delayedActionLock)
            {
                _delayedTimer.Stop();
                NotifySettingsChanged();
            }
        }

        private void NotifySettingsChanged()
        {
            // Using InvariantCulture as this is an IPC message
            SendConfigMSG(
                   string.Format(
                       CultureInfo.InvariantCulture,
                       "{{ \"powertoys\": {{ \"{0}\": {1} }} }}",
                       PowerOcrSettings.ModuleName,
                       JsonSerializer.Serialize(PowerOcrSettingsConfig, SourceGenerationContextContext.Default.PowerOcrSettings)));
        }

        public void RefreshEnabledState()
        {
            InitializeEnabledValue();
            OnPropertyChanged(nameof(IsEnabled));
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    _powerOcrSettingsRepository.SettingsChanged -= OnPowerOcrSettingsChanged;
                    _delayedTimer?.Dispose();
                    _delayedTimer = null;
                }

                _disposed = true;
            }

            base.Dispose(disposing);
        }

        public string SnippingToolInfoBarMargin
        {
            // Workaround for wrong StackPanel behavior: On hidden controls the margin is still reserved.
            get => IsWin11OrGreater ? "0,0,0,25" : "0,0,0,0";
        }

        private string EnsureStartUpper(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return input;
            }

            var inputArray = input.ToCharArray();
            inputArray[0] = char.ToUpper(inputArray[0], CultureInfo.CurrentCulture);
            return new string(inputArray);
        }
    }
}
