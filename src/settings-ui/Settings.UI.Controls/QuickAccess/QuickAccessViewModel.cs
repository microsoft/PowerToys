// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.PowerToys.Settings.UI.Library.ViewModels.Commands;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Microsoft.PowerToys.Settings.UI.Controls
{
    public partial class QuickAccessViewModel : Observable, IDisposable
    {
        private readonly ISettingsRepository<GeneralSettings> _settingsRepository;

        // Pulling in KBMSettingsRepository separately as we need to listen to changes in the
        // UseNewEditor property to determine the visibility of the KeyboardManager quick access item.
        private readonly SettingsRepository<KeyboardManagerSettings> _kbmSettingsRepository;
        private readonly IQuickAccessLauncher _launcher;
        private readonly Func<ModuleType, bool> _isModuleGpoDisabled;
        private readonly Func<ModuleType, bool> _isModuleGpoEnabled;
        private readonly ResourceLoader _resourceLoader;
        private readonly DispatcherQueue? _dispatcherQueue;
        private GeneralSettings _generalSettings;
        private bool _disposed;

        // Module settings (shortcuts, KBM editor choice) are read in the background at startup.
        // Until they are loaded, tooltips stay empty and the KBM item stays hidden.
        private bool _moduleSettingsLoaded;

        public ObservableCollection<QuickAccessItem> Items { get; } = new();

        public QuickAccessViewModel(
            ISettingsRepository<GeneralSettings> settingsRepository,
            IQuickAccessLauncher launcher,
            Func<ModuleType, bool> isModuleGpoDisabled,
            Func<ModuleType, bool> isModuleGpoEnabled,
            ResourceLoader resourceLoader)
        {
            _settingsRepository = settingsRepository;
            _launcher = launcher;
            _isModuleGpoDisabled = isModuleGpoDisabled;
            _isModuleGpoEnabled = isModuleGpoEnabled;
            _resourceLoader = resourceLoader;
            _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

            _generalSettings = _settingsRepository.SettingsConfig;
            _generalSettings.AddEnabledModuleChangeNotification(ModuleEnabledChanged);
            _settingsRepository.SettingsChanged += OnSettingsChanged;

            _kbmSettingsRepository = SettingsRepository<KeyboardManagerSettings>.GetInstance(SettingsUtils.Default);
            _kbmSettingsRepository.SettingsChanged += OnKbmSettingsChanged;

            // Without a dispatcher there is no way to apply results later, so load synchronously.
            _moduleSettingsLoaded = _dispatcherQueue == null;

            InitializeItems();

            if (!_moduleSettingsLoaded)
            {
                LoadModuleSettingsInBackground();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _settingsRepository.SettingsChanged -= OnSettingsChanged;
            _kbmSettingsRepository.SettingsChanged -= OnKbmSettingsChanged;
            GC.SuppressFinalize(this);
        }

        private void OnSettingsChanged(GeneralSettings newSettings)
        {
            if (_dispatcherQueue != null)
            {
                _dispatcherQueue.TryEnqueue(() =>
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _generalSettings = newSettings;
                    _generalSettings.AddEnabledModuleChangeNotification(ModuleEnabledChanged);
                    RefreshItemsVisibility();
                });
            }
        }

        private void InitializeItems()
        {
            AddFlyoutMenuItem(ModuleType.ColorPicker);
            AddFlyoutMenuItem(ModuleType.CmdPal);
            AddFlyoutMenuItem(ModuleType.EnvironmentVariables);
            AddFlyoutMenuItem(ModuleType.FancyZones);
            AddFlyoutMenuItem(ModuleType.Hosts);
            AddFlyoutMenuItem(ModuleType.KeyboardManager);
            AddFlyoutMenuItem(ModuleType.LightSwitch);
            AddFlyoutMenuItem(ModuleType.MousePointerCrosshairs);
            AddFlyoutMenuItem(ModuleType.MouseWithoutBorders);
            AddFlyoutMenuItem(ModuleType.PowerDisplay);
            AddFlyoutMenuItem(ModuleType.PowerLauncher);
            AddFlyoutMenuItem(ModuleType.PowerOCR);
            AddFlyoutMenuItem(ModuleType.RegistryPreview);
            AddFlyoutMenuItem(ModuleType.MeasureTool);
            AddFlyoutMenuItem(ModuleType.ShortcutGuide);
            AddFlyoutMenuItem(ModuleType.Workspaces);
        }

        private void AddFlyoutMenuItem(ModuleType moduleType)
        {
            if (_isModuleGpoDisabled(moduleType))
            {
                return;
            }

            bool visible = GetItemVisibility(moduleType);
            Items.Add(new QuickAccessItem
            {
                Title = GetModuleItemTitle(moduleType),
                Tag = moduleType,
                Visible = visible,
                Description = visible && _moduleSettingsLoaded ? GetModuleToolTip(moduleType) : string.Empty,
                Icon = Microsoft.PowerToys.Settings.UI.Library.Helpers
                    .ModuleHelper.GetModuleTypeFluentIconName(moduleType),
                Command = new RelayCommand(() => _launcher.Launch(moduleType)),
            });
        }

        private void LoadModuleSettingsInBackground()
        {
            var moduleTypes = Items
                .Select(item => item.Tag)
                .OfType<ModuleType>()
                .Where(IsModuleOn)
                .ToList();

            Task.Run(() =>
            {
                foreach (var moduleType in moduleTypes)
                {
                    try
                    {
                        GetModuleShortcut(moduleType);
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError($"Failed to load {moduleType} settings for Quick Access.", ex);
                    }
                }

                _dispatcherQueue?.TryEnqueue(() =>
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _moduleSettingsLoaded = true;
                    RefreshItemsVisibility();
                });
            });
        }

        private void ModuleEnabledChanged()
        {
            if (_dispatcherQueue != null)
            {
                _dispatcherQueue.TryEnqueue(() =>
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _generalSettings = _settingsRepository.SettingsConfig;
                    _generalSettings.AddEnabledModuleChangeNotification(ModuleEnabledChanged);
                    RefreshItemsVisibility();
                });
            }
        }

        private void RefreshItemsVisibility()
        {
            foreach (var item in Items)
            {
                if (item.Tag is ModuleType moduleType)
                {
                    bool visible = GetItemVisibility(moduleType);

                    item.Visible = visible;
                    item.Description = visible && _moduleSettingsLoaded ? GetModuleToolTip(moduleType) : string.Empty;
                }
            }
        }

        private void OnKbmSettingsChanged(KeyboardManagerSettings newSettings)
        {
            if (_dispatcherQueue != null)
            {
                _dispatcherQueue.TryEnqueue(() =>
                {
                    RefreshItemsVisibility();
                });
            }
        }

        private bool GetItemVisibility(ModuleType moduleType)
        {
            bool visible = IsModuleOn(moduleType);

            // For KeyboardManager Quick Access item is only shown when using the new editor
            if (moduleType == ModuleType.KeyboardManager)
            {
                visible = visible && _moduleSettingsLoaded && _kbmSettingsRepository.SettingsConfig.Properties.UseNewEditor;
            }

            return visible;
        }

        // Generally, if gpo is enabled or if module enabled, then quick access item is visible.
        private bool IsModuleOn(ModuleType moduleType)
        {
            return _isModuleGpoEnabled(moduleType) || Microsoft.PowerToys.Settings.UI.Library.Helpers.ModuleHelper.GetIsModuleEnabled(_generalSettings, moduleType);
        }

        private string GetModuleItemTitle(ModuleType moduleType)
        {
            return moduleType switch
            {
                ModuleType.MouseWithoutBorders => _resourceLoader.GetString(
                    "MouseWithoutBorders_ReconnectButton/Text"),
                _ => _resourceLoader.GetString(
                    Microsoft.PowerToys.Settings.UI.Library.Helpers
                        .ModuleHelper.GetModuleLabelResourceName(moduleType)),
            };
        }

        // Key names depend on the calling thread's keyboard layout, so formatting stays on the UI thread.
        private static string GetModuleToolTip(ModuleType moduleType)
        {
            return GetModuleShortcut(moduleType)?.ToString() ?? string.Empty;
        }

        private static HotkeySettings? GetModuleShortcut(ModuleType moduleType)
        {
            return moduleType switch
            {
                ModuleType.ColorPicker => SettingsRepository<ColorPickerSettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.ActivationShortcut,
                ModuleType.FancyZones => SettingsRepository<FancyZonesSettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.FancyzonesEditorHotkey.Value,
                ModuleType.PowerDisplay => SettingsRepository<PowerDisplaySettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.ActivationShortcut,
                ModuleType.KeyboardManager => SettingsRepository<KeyboardManagerSettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.DefaultEditorShortcut,
                ModuleType.LightSwitch => SettingsRepository<LightSwitchSettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.ToggleThemeHotkey.Value,
                ModuleType.PowerLauncher => SettingsRepository<PowerLauncherSettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.OpenPowerLauncher,
                ModuleType.PowerOCR => SettingsRepository<PowerOcrSettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.ActivationShortcut,
                ModuleType.Workspaces => SettingsRepository<WorkspacesSettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.Hotkey.Value,
                ModuleType.MeasureTool => SettingsRepository<MeasureToolSettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.ActivationShortcut,
                ModuleType.ShortcutGuide => SettingsRepository<ShortcutGuideSettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.OpenShortcutGuide,
                ModuleType.MouseWithoutBorders => SettingsRepository<MouseWithoutBordersSettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.ReconnectShortcut,
                ModuleType.MousePointerCrosshairs => SettingsRepository<MousePointerCrosshairsSettings>.GetInstance(SettingsUtils.Default).SettingsConfig.Properties.ActivationShortcut,
                _ => null,
            };
        }
    }
}
