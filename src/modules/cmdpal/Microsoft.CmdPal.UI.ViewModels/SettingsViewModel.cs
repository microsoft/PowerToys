// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Messaging;
using ManagedCommon;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.UI.ViewModels;

public partial class SettingsViewModel : INotifyPropertyChanged,
    IDisposable,
    IRecipient<DockAutoHideConflictMessage>
{
    private static readonly List<TimeSpan> AutoGoHomeIntervals =
    [
        Timeout.InfiniteTimeSpan,
        TimeSpan.Zero,
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromSeconds(90),
        TimeSpan.FromSeconds(120),
        TimeSpan.FromSeconds(180),
    ];

    private readonly ISettingsService _settingsService;
    private readonly TopLevelCommandManager _topLevelCommandManager;
    private readonly IMonitorService? _monitorService;
    private readonly ILanguageService _languageService;
    private readonly TaskScheduler _uiScheduler;

    private int _languageIndex;
    private bool _languageRestartFailed;
    private bool _disposed;

    public event PropertyChangedEventHandler? PropertyChanged;

    public List<LanguageItem> Languages { get; private set; } = [];

    public bool IsPseudoLocalizationMissing => _languageService.IsPseudoLocalizationMissing;

    public int LanguageIndex
    {
        get => _languageIndex;
        set
        {
            if (_languageIndex == value || value < 0 || value >= Languages.Count)
            {
                return;
            }

            LanguageRestartFailed = false;
            _languageIndex = value;
            _settingsService.UpdateSettings(s => s with { Language = Languages[value].Tag });

            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LanguageIndex)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LanguageChanged)));
        }
    }

    public bool LanguageRestartFailed
    {
        get => _languageRestartFailed;
        set
        {
            if (_languageRestartFailed == value)
            {
                return;
            }

            _languageRestartFailed = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LanguageRestartFailed)));
        }
    }

    public bool LanguageChanged
    {
        get
        {
            if (Languages.Count == 0)
            {
                return false;
            }

            var currentLanguage = _languageIndex >= 0 && _languageIndex < Languages.Count
                ? Languages[_languageIndex].Tag : string.Empty;

            return !string.Equals(
                _languageService.CurrentLanguageTag,
                _languageService.GetEffectiveLanguageTag(currentLanguage),
                StringComparison.OrdinalIgnoreCase);
        }
    }

    public AppearanceSettingsViewModel Appearance { get; }

    public DockAppearanceSettingsViewModel DockAppearance { get; }

    public HotkeySettings? Hotkey
    {
        get => _settingsService.Settings.Hotkey;
        set
        {
            _settingsService.UpdateSettings(s => s with { Hotkey = value ?? SettingsModel.DefaultActivationShortcut });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Hotkey)));
        }
    }

    public bool IsWindowsKeyHotkeyAvailable => SettingsModel.IsWindowsKeyHotkeyFeatureEnabled;

    public bool UseWindowsKey
    {
        get => _settingsService.Settings.IsWindowsKeyHotkeyActive;
        set
        {
            if (!IsWindowsKeyHotkeyAvailable || value == UseWindowsKey)
            {
                return;
            }

            _settingsService.UpdateSettings(s => s with { UseWindowsKey = value });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UseWindowsKey)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UseLowLevelGlobalHotkey)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanEditLowLevelGlobalHotkey)));
        }
    }

    public bool CanEditLowLevelGlobalHotkey => !UseWindowsKey;

    public bool UseLowLevelGlobalHotkey
    {
        get => UseWindowsKey || _settingsService.Settings.UseLowLevelGlobalHotkey;
        set
        {
            // A two-way binding can write the forced checked state back to the source.
            if (!CanEditLowLevelGlobalHotkey || value == UseLowLevelGlobalHotkey)
            {
                return;
            }

            _settingsService.UpdateSettings(s => s with { UseLowLevelGlobalHotkey = value });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UseLowLevelGlobalHotkey)));
        }
    }

    public bool EnableExternalCommandLinks
    {
        get => _settingsService.Settings.EnableExternalCommandLinks;
        set
        {
            _settingsService.UpdateSettings(s => s with { EnableExternalCommandLinks = value });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EnableExternalCommandLinks)));
        }
    }

    public bool AllowAltF4
    {
        get => _settingsService.Settings.AllowAltF4;
        set
        {
            _settingsService.UpdateSettings(s => s with { AllowAltF4 = value });
        }
    }

    public bool ShowAppDetails
    {
        get => _settingsService.Settings.ShowAppDetails;
        set
        {
            _settingsService.UpdateSettings(s => s with { ShowAppDetails = value });
        }
    }

    public bool BackspaceGoesBack
    {
        get => _settingsService.Settings.BackspaceGoesBack;
        set
        {
            _settingsService.UpdateSettings(s => s with { BackspaceGoesBack = value });
        }
    }

    public bool SingleClickActivates
    {
        get => _settingsService.Settings.SingleClickActivates;
        set
        {
            _settingsService.UpdateSettings(s => s with { SingleClickActivates = value });
        }
    }

    public bool HighlightSearchOnActivate
    {
        get => _settingsService.Settings.HighlightSearchOnActivate;
        set
        {
            _settingsService.UpdateSettings(s => s with { HighlightSearchOnActivate = value });
        }
    }

    public bool KeepPreviousQuery
    {
        get => _settingsService.Settings.KeepPreviousQuery;
        set
        {
            _settingsService.UpdateSettings(s => s with { KeepPreviousQuery = value });
        }
    }

    public bool MultilineSearchInput
    {
        get => _settingsService.Settings.MultilineSearchInput;
        set
        {
            _settingsService.UpdateSettings(s => s with { MultilineSearchInput = value });
        }
    }

    public int MonitorPositionIndex
    {
        get => (int)_settingsService.Settings.SummonOn;
        set
        {
            _settingsService.UpdateSettings(s => s with { SummonOn = (MonitorBehavior)value });
        }
    }

    public int ToastPositionIndex
    {
        get => (int)_settingsService.Settings.ToastPosition;
        set
        {
            _settingsService.UpdateSettings(s => s with { ToastPosition = (ToastPosition)value });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsToastPositionFromSystemSettings)));
        }
    }

    public bool IsToastPositionFromSystemSettings => _settingsService.Settings.ToastPosition == ToastPosition.UseSystemSettings;

    public bool ShowSystemTrayIcon
    {
        get => _settingsService.Settings.ShowSystemTrayIcon;
        set
        {
            _settingsService.UpdateSettings(s => s with { ShowSystemTrayIcon = value });
        }
    }

    public bool CompactMode
    {
        get => _settingsService.Settings.CompactMode;
        set
        {
            if (value == CompactMode)
            {
                return;
            }

            _settingsService.UpdateSettings(s => s with { CompactMode = value });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CompactMode)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CommandPaletteOpeningModeIndex)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanConfigureQuickAccessShelf)));
        }
    }

    public int CommandPaletteOpeningModeIndex
    {
        get => CompactMode ? 1 : 0;
        set
        {
            if (value is 0 or 1)
            {
                CompactMode = value == 1;
            }
        }
    }

    public bool ShowQuickAccessShelf
    {
        get => _settingsService.Settings.ShowQuickAccessShelf;
        set
        {
            if (value == ShowQuickAccessShelf)
            {
                return;
            }

            _settingsService.UpdateSettings(s => s with { ShowQuickAccessShelf = value });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanConfigureQuickAccessShelf)));
        }
    }

    public bool CanConfigureQuickAccessShelf => CompactMode && ShowQuickAccessShelf;

    public double MaxQuickAccessShelfPinnedCommandLimit => SettingsModel.MaxQuickAccessShelfPinnedCommandLimit;

    public int ListItemAltNumberBehaviorIndex
    {
        get => (int)_settingsService.Settings.ListItemAltNumberBehavior;
        set
        {
            _settingsService.UpdateSettings(s => s with { ListItemAltNumberBehavior = (AltNumberShortcutBehavior)value });
        }
    }

    public double QuickAccessShelfPinnedCommandLimit
    {
        get => _settingsService.Settings.QuickAccessShelfPinnedCommandLimit;
        set
        {
            if (double.IsNaN(value))
            {
                return;
            }

            var limit = (int)Math.Round(value, MidpointRounding.AwayFromZero);
            _settingsService.UpdateSettings(s => s with { QuickAccessShelfPinnedCommandLimit = limit });
        }
    }

    public int RecentCommandsOnQuickAccessShelfIndex
    {
        get => (int)_settingsService.Settings.RecentCommandsOnQuickAccessShelf;
        set
        {
            if (!Enum.IsDefined((RecentCommandsPlacement)value))
            {
                return;
            }

            _settingsService.UpdateSettings(s => s with { RecentCommandsOnQuickAccessShelf = (RecentCommandsPlacement)value });
        }
    }

    public int RecentCommandsOnHomeIndex
    {
        get => (int)_settingsService.Settings.RecentCommandsOnHome;
        set
        {
            if (!Enum.IsDefined((RecentCommandsPlacement)value))
            {
                return;
            }

            _settingsService.UpdateSettings(s => s with { RecentCommandsOnHome = (RecentCommandsPlacement)value });
        }
    }

    public double MinRecentCommandsDisplayLimit => SettingsModel.MinRecentCommandsDisplayLimit;

    public double MaxRecentCommandsDisplayLimit => SettingsModel.MaxRecentCommandsDisplayLimit;

    public double RecentCommandsDisplayLimit
    {
        get => _settingsService.Settings.RecentCommandsDisplayLimit;
        set
        {
            if (double.IsNaN(value))
            {
                return;
            }

            var limit = (int)Math.Round(value, MidpointRounding.AwayFromZero);
            _settingsService.UpdateSettings(s => s with { RecentCommandsDisplayLimit = limit });
        }
    }

    public int TrayIconClickActionIndex
    {
        get => (int)_settingsService.Settings.TrayIconClickAction;
        set
        {
            if (Enum.IsDefined(typeof(TrayIconClickAction), value))
            {
                _settingsService.UpdateSettings(s => s with { TrayIconClickAction = (TrayIconClickAction)value });
            }
        }
    }

    public double CompactCenterHeightPercentage
    {
        get => _settingsService.Settings.CompactCenterHeightPercentage;
        set
        {
            _settingsService.UpdateSettings(s => s with { CompactCenterHeightPercentage = (int)value });
        }
    }

    public bool IgnoreShortcutWhenFullscreen
    {
        get => _settingsService.Settings.IgnoreShortcutWhenFullscreen;
        set
        {
            _settingsService.UpdateSettings(s => s with { IgnoreShortcutWhenFullscreen = value });
        }
    }

    public bool IgnoreShortcutWhenBusy
    {
        get => _settingsService.Settings.IgnoreShortcutWhenBusy;
        set
        {
            _settingsService.UpdateSettings(s => s with { IgnoreShortcutWhenBusy = value });
        }
    }

    public bool AllowBreakthroughShortcut
    {
        get => _settingsService.Settings.AllowBreakthroughShortcut;
        set
        {
            _settingsService.UpdateSettings(s => s with { AllowBreakthroughShortcut = value });
        }
    }

    public bool DisableAnimations
    {
        get => _settingsService.Settings.DisableAnimations;
        set
        {
            _settingsService.UpdateSettings(s => s with { DisableAnimations = value });
        }
    }

    public int AutoGoBackIntervalIndex
    {
        get
        {
            var index = AutoGoHomeIntervals.IndexOf(_settingsService.Settings.AutoGoHomeInterval);
            return index >= 0 ? index : 0;
        }

        set
        {
            if (value >= 0 && value < AutoGoHomeIntervals.Count)
            {
                _settingsService.UpdateSettings(s => s with { AutoGoHomeInterval = AutoGoHomeIntervals[value] });
            }
        }
    }

    public int EscapeKeyBehaviorIndex
    {
        get => (int)_settingsService.Settings.EscapeKeyBehaviorSetting;
        set
        {
            _settingsService.UpdateSettings(s => s with { EscapeKeyBehaviorSetting = (EscapeKeyBehavior)value });
        }
    }

    public DockSide Dock_Side
    {
        get => _settingsService.Settings.DockSettings.Side;
        set
        {
            _settingsService.UpdateSettings(s => s with { DockSettings = s.DockSettings with { Side = value } });
        }
    }

    public DockSize Dock_DockSize
    {
        get => _settingsService.Settings.DockSettings.DockSize;
        set
        {
            _settingsService.UpdateSettings(s => s with { DockSettings = s.DockSettings with { DockSize = value } });
        }
    }

    public DockBackdrop Dock_Backdrop
    {
        get => _settingsService.Settings.DockSettings.Backdrop;
        set
        {
            _settingsService.UpdateSettings(s => s with { DockSettings = s.DockSettings with { Backdrop = value } });
        }
    }

    public bool Dock_ShowLabels
    {
        get => _settingsService.Settings.DockSettings.ShowLabels;
        set
        {
            _settingsService.UpdateSettings(s => s with { DockSettings = s.DockSettings with { ShowLabels = value } });
        }
    }

    public bool Dock_AlwaysOnTop
    {
        get => _settingsService.Settings.DockSettings.AlwaysOnTop;
        set
        {
            _settingsService.UpdateSettings(s => s with { DockSettings = s.DockSettings with { AlwaysOnTop = value } });
        }
    }

    public bool Dock_AutoHide
    {
        get => _settingsService.Settings.DockSettings.AutoHide;
        set
        {
            _settingsService.UpdateSettings(s => s with { DockSettings = s.DockSettings with { AutoHide = value } });
        }
    }

    private bool _dockAutoHideConflict;

    public bool Dock_AutoHideConflict
    {
        get => _dockAutoHideConflict;
        private set
        {
            if (_dockAutoHideConflict != value)
            {
                _dockAutoHideConflict = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Dock_AutoHideConflict)));
            }
        }
    }

    public HotkeySettings? Dock_FocusHotkey
    {
        get => _settingsService.Settings.DockFocusHotkey;
        set
        {
            _settingsService.UpdateSettings(s => s with { DockFocusHotkey = value ?? SettingsModel.DefaultDockFocusShortcut });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Dock_FocusHotkey)));
        }
    }

    public bool Dock_FocusPrimaryFirst
    {
        get => _settingsService.Settings.DockFocusPrimaryFirst;
        set
        {
            _settingsService.UpdateSettings(s => s with { DockFocusPrimaryFirst = value });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Dock_FocusPrimaryFirst)));
        }
    }

    public bool Dock_FocusAcrossMonitors
    {
        get => _settingsService.Settings.DockFocusAcrossMonitors;
        set
        {
            _settingsService.UpdateSettings(s => s with { DockFocusAcrossMonitors = value });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Dock_FocusAcrossMonitors)));
        }
    }

    public bool Dock_RememberLastFocusedItem
    {
        get => _settingsService.Settings.DockRememberLastFocusedItem;
        set
        {
            _settingsService.UpdateSettings(s => s with { DockRememberLastFocusedItem = value });
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Dock_RememberLastFocusedItem)));
        }
    }

    public bool EnableDock
    {
        get => _settingsService.Settings.EnableDock;
        set
        {
            _settingsService.UpdateSettings(s => s with { EnableDock = value });
            WeakReferenceMessenger.Default.Send(new ShowHideDockMessage(value));
            WeakReferenceMessenger.Default.Send(new ReloadCommandsMessage()); // TODO! we need to update the MoreCommands of all top level items, but we don't _really_ want to reload
        }
    }

    public bool EnableDock2Go
    {
        get => _settingsService.Settings.EnableDock2Go;
        set => _settingsService.UpdateSettings(s => s with { EnableDock2Go = value });
    }

    public bool UseTrayPinsForDock2Go
    {
        get => _settingsService.Settings.UseTrayPinsForDock2Go;
        set => _settingsService.UpdateSettings(s => s with { UseTrayPinsForDock2Go = value });
    }

    public int Dock2GoSizeIndex
    {
        get => _settingsService.Settings.Dock2GoSize == DockSize.Compact ? 1 : 0;
        set
        {
            if (value is 0 or 1)
            {
                _settingsService.UpdateSettings(s => s with { Dock2GoSize = value == 1 ? DockSize.Compact : DockSize.Default });
            }
        }
    }

    public int Dock2GoStackFromIndex
    {
        get => _settingsService.Settings.Dock2GoStackFromRight ? 1 : 0;
        set
        {
            if (value is 0 or 1)
            {
                _settingsService.UpdateSettings(s => s with { Dock2GoStackFromRight = value == 1 });
            }
        }
    }

    public ObservableCollection<ProviderSettingsViewModel> CommandProviders { get; } = new();

    public ObservableCollection<FallbackSettingsViewModel> FallbackRankings { get; set; } = new();

    public ObservableCollection<DockMonitorConfigViewModel> MonitorConfigs { get; } = new();

    public SettingsExtensionsViewModel Extensions { get; }

    public SettingsViewModel(
        TopLevelCommandManager topLevelCommandManager,
        TaskScheduler scheduler,
        IThemeService themeService,
        ISettingsService settingsService,
        ILanguageService languageService,
        IMonitorService? monitorService = null)
    {
        _settingsService = settingsService;
        _topLevelCommandManager = topLevelCommandManager;
        _monitorService = monitorService;
        _languageService = languageService;
        _uiScheduler = scheduler;

        InitializeLanguages(languageService);

        Appearance = new AppearanceSettingsViewModel(themeService, settingsService);
        DockAppearance = new DockAppearanceSettingsViewModel(themeService, settingsService);

        PopulateMonitorConfigs();

        var activeProviders = GetCommandProviders();
        var allProviderSettings = _settingsService.Settings.ProviderSettings;

        var fallbacks = new List<FallbackSettingsViewModel>();
        var currentRankings = _settingsService.Settings.FallbackRanks;
        var needsSave = false;
        var currentSettingsModel = _settingsService.Settings;

        foreach (var item in activeProviders)
        {
            var (newModel, providerSettings) = currentSettingsModel.GetProviderSettings(item);
            currentSettingsModel = newModel;

            var providerSettingsModel = new ProviderSettingsViewModel(item, providerSettings, settingsService);
            CommandProviders.Add(providerSettingsModel);

            fallbacks.AddRange(providerSettingsModel.FallbackCommands);
        }

        // Only persist if provider enumeration actually changed the model
        // Smelly? Yes, but it avoids an unnecessary write to disk.
        // I don't love it, but it seems better than the alternatives.
        // Open to suggestions.
        if (!ReferenceEquals(currentSettingsModel, _settingsService.Settings))
        {
            var finalModel = currentSettingsModel;
            _settingsService.UpdateSettings(_ => finalModel, hotReload: false);
        }

        var fallbackRankings = new List<Scored<FallbackSettingsViewModel>>(fallbacks.Count);
        foreach (var fallback in fallbacks)
        {
            var index = currentRankings.IndexOf(fallback.RankId);

            // settings migration note: Prior to cmdpal v0.14, fallback ranks
            // were stored per ID. After that, we also store the provider ID as
            // the RankId.
            //
            // This code here handles migrating the old key if we don't find the
            // new one.
            if (index < 0)
            {
                index = currentRankings.IndexOf(fallback.Id);
                if (index >= 0)
                {
                    needsSave = true;
                }
            }

            var score = fallbacks.Count;

            if (index >= 0)
            {
                score = index;
            }

            fallbackRankings.Add(new Scored<FallbackSettingsViewModel>() { Item = fallback, Score = score });

            if (index == -1)
            {
                needsSave = true;
            }
        }

        FallbackRankings = new ObservableCollection<FallbackSettingsViewModel>(fallbackRankings.OrderBy(o => o.Score).Select(fr => fr.Item));
        Extensions = new SettingsExtensionsViewModel(CommandProviders, scheduler);

        if (needsSave)
        {
            ApplyFallbackSort();
        }

        WeakReferenceMessenger.Default.Register<DockAutoHideConflictMessage>(this);
        _settingsService.SettingsChanged += SettingsService_SettingsChanged;
    }

    public void Receive(DockAutoHideConflictMessage message)
    {
        Dock_AutoHideConflict = message.IsConflict;
    }

    /// <summary>Returns settings for a loaded provider, adding a late provider to this view model.</summary>
    public ProviderSettingsViewModel? FindOrAddCommandProvider(string providerId)
    {
        var existing = CommandProviders.FirstOrDefault(provider =>
            string.Equals(provider.ProviderId, providerId, StringComparison.Ordinal));
        if (existing is not null)
        {
            return existing;
        }

        var provider = _topLevelCommandManager.LookupProvider(providerId);
        if (provider is null)
        {
            return null;
        }

        var currentSettings = _settingsService.Settings;
        var (updatedSettings, providerSettings) = currentSettings.GetProviderSettings(provider);
        if (!ReferenceEquals(currentSettings, updatedSettings))
        {
            _settingsService.UpdateSettings(
                settings =>
                {
                    (var model, providerSettings) = settings.GetProviderSettings(provider);
                    return model;
                },
                hotReload: false);
        }

        var providerViewModel = new ProviderSettingsViewModel(provider, providerSettings, _settingsService);
        CommandProviders.Add(providerViewModel);
        return providerViewModel;
    }

    private void InitializeLanguages(ILanguageService languageService)
    {
        var defaultItem = new LanguageItem(string.Empty, Properties.Resources.Language_Default);

        var sorted = new List<LanguageItem>();
        foreach (var tag in languageService.AvailableLanguages)
        {
            try
            {
                var culture = new CultureInfo(tag);
                sorted.Add(new LanguageItem(tag, culture.NativeName));
            }
            catch (CultureNotFoundException ex)
            {
                Logger.LogError($"Culture '{tag}' not found", ex);
            }
        }

        var comparer = StringComparer.Create(CultureInfo.CurrentUICulture, ignoreCase: true);
        sorted.Sort((a, b) => comparer.Compare(a.DisplayName, b.DisplayName));
        sorted.Insert(0, defaultItem);
        Languages = sorted;

        var currentLang = _settingsService.Settings.Language ?? string.Empty;
        _languageIndex = Math.Max(0, Languages.FindIndex(l => l.Tag.Equals(currentLang, StringComparison.OrdinalIgnoreCase)));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _settingsService.SettingsChanged -= SettingsService_SettingsChanged;
        WeakReferenceMessenger.Default.UnregisterAll(this);
        foreach (var provider in CommandProviders)
        {
            provider.Dispose();
        }

        Appearance?.Dispose();
        DockAppearance?.Dispose();
        GC.SuppressFinalize(this);
    }

    private void SettingsService_SettingsChanged(ISettingsService sender, SettingsModel settings)
    {
        // SettingsChanged may run inside a binding setter or on a background thread.
        // Queue the refresh so bindings read the latest settings on the UI scheduler.
        _ = Task.Factory.StartNew(
            () =>
            {
                if (_disposed)
                {
                    return;
                }

                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CompactMode)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CommandPaletteOpeningModeIndex)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowQuickAccessShelf)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanConfigureQuickAccessShelf)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UseWindowsKey)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UseLowLevelGlobalHotkey)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanEditLowLevelGlobalHotkey)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Hotkey)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MultilineSearchInput)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EnableDock2Go)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Dock2GoSizeIndex)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Dock2GoStackFromIndex)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UseTrayPinsForDock2Go)));
            },
            CancellationToken.None,
            TaskCreationOptions.None,
            _uiScheduler);
    }

    private IEnumerable<CommandProviderWrapper> GetCommandProviders()
    {
        var allProviders = _topLevelCommandManager.CommandProviders;
        return allProviders;
    }

    public void ApplyFallbackSort()
    {
        _settingsService.UpdateSettings(s => s with { FallbackRanks = FallbackRankings.Select(s2 => s2.RankId).ToArray() });
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FallbackRankings)));
    }

    /// <summary>
    /// Builds or refreshes the <see cref="MonitorConfigs"/> collection by reconciling
    /// connected monitors with persisted per-monitor settings.
    /// </summary>
    public void PopulateMonitorConfigs()
    {
        if (_monitorService is null)
        {
            return;
        }

        var monitors = _monitorService.GetMonitors();
        var currentSettings = _settingsService.Settings.DockSettings;

        var reconciled = MonitorConfigReconciler.Reconcile(currentSettings.MonitorConfigs, monitors);
        var currentMonitorConfigs = currentSettings.MonitorConfigs ?? System.Collections.Immutable.ImmutableList<DockMonitorConfig>.Empty;

        if (!reconciled.SequenceEqual(currentMonitorConfigs))
        {
            _settingsService.UpdateSettings(s => s with
            {
                DockSettings = s.DockSettings with { MonitorConfigs = reconciled },
            });
        }

        MonitorConfigs.Clear();
        foreach (var monitor in monitors)
        {
            var config = reconciled.FirstOrDefault(c =>
                string.Equals(c.MonitorDeviceId, monitor.StableId, StringComparison.OrdinalIgnoreCase));

            if (config is not null)
            {
                MonitorConfigs.Add(new DockMonitorConfigViewModel(config, monitor, _settingsService));
            }
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MonitorConfigs)));
    }
}
