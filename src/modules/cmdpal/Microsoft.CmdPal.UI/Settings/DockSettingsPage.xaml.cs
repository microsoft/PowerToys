// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using ManagedCommon;
using Microsoft.CmdPal.UI.Messages;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.Windows.Storage.Pickers;

namespace Microsoft.CmdPal.UI.Settings;

public sealed partial class DockSettingsPage : Page, IDisposable
{
    private readonly TaskScheduler _mainTaskScheduler = TaskScheduler.FromCurrentSynchronizationContext();
    private readonly ISettingsService _settingsService;
    private readonly IThemeService _themeService;
    private readonly IMonitorService? _monitorService;

    internal SettingsViewModel ViewModel { get; }

    public List<DockBandSettingsViewModel> AllDockBandItems => GetAllBandSettings();

    public DockSettingsPage()
    {
        this.InitializeComponent();

        _themeService = App.Current.Services.GetRequiredService<IThemeService>();
        var topLevelCommandManager = App.Current.Services.GetService<TopLevelCommandManager>()!;
        _settingsService = App.Current.Services.GetRequiredService<ISettingsService>();
        var languageService = App.Current.Services.GetRequiredService<ILanguageService>();
        _monitorService = App.Current.Services.GetService<IMonitorService>();

        ViewModel = new SettingsViewModel(topLevelCommandManager, _mainTaskScheduler, _themeService, _settingsService, languageService, _monitorService);

        Loaded += DockSettingsPage_Loaded;
        Unloaded += DockSettingsPage_Unloaded;

        // Initialize UI state
        InitializeSettings();
    }

    public void Dispose()
    {
        Loaded -= DockSettingsPage_Loaded;
        Unloaded -= DockSettingsPage_Unloaded;
        _themeService.ThemeChanged -= OnThemeChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        if (_monitorService is not null)
        {
            _monitorService.MonitorsChanged -= OnMonitorsChanged;
        }

        ViewModel.Dispose();
    }

    private void DockSettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        _themeService.ThemeChanged += OnThemeChanged;
        UpdateDockTheme();
        _settingsService.SettingsChanged += OnSettingsChanged;
        if (_monitorService is not null)
        {
            _monitorService.MonitorsChanged += OnMonitorsChanged;
        }

        ViewModel.PopulateMonitorConfigs();
        UpdateMonitorOverridesInfoBars();
    }

    private void DockSettingsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        _themeService.ThemeChanged -= OnThemeChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        if (_monitorService is not null)
        {
            _monitorService.MonitorsChanged -= OnMonitorsChanged;
        }
    }

    private void OpenThemes_Click(object sender, RoutedEventArgs e) =>
        Frame.Navigate(typeof(AppearancePage), SettingsPageTags.Dock);

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) =>
        DispatcherQueue.TryEnqueue(UpdateDockTheme);

    private void UpdateDockTheme()
    {
        var dark = ViewModel.DockAppearance.EffectiveTheme == ElementTheme.Dark;
        var id = _settingsService.Settings.GetThemeSelection(dark).Dock;
        var catalog = App.Current.Services.GetRequiredService<IThemeCatalogService>();
        DockThemeName.Text = id is not null && catalog.TryGetTheme(id, out var theme) && theme is not null
            ? theme.Name
            : Helpers.ResourceLoaderInstance.GetString("Settings_ThemeGallery_BuiltIn");
        ToolTipService.SetToolTip(DockThemeName, DockThemeName.Text);
    }

    private void OnSettingsChanged(ISettingsService sender, SettingsModel settings)
    {
        DispatcherQueue.TryEnqueue(UpdateMonitorOverridesInfoBars);
    }

    private void OnMonitorsChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(UpdateMonitorOverridesInfoBars);
    }

    private void UpdateMonitorOverridesInfoBars()
    {
        if (!IsLoaded)
        {
            return;
        }

        var settings = _settingsService.Settings;
        var monitors = settings.EnableDock ? _monitorService?.GetMonitors() ?? [] : [];
        DisabledDocksInfoBar.IsOpen = settings.EnableDock &&
            settings.DockSettings.HasDisabledDocksForMonitors(monitors);
        PositionOverridesInfoBar.IsOpen = settings.EnableDock &&
            settings.DockSettings.HasPositionOverridesForMonitors(monitors);
    }

    private async void ManageMonitors_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ViewModel.PopulateMonitorConfigs();
            await SettingsPageTarget.NavigateAsync(this, "monitors", CancellationToken.None);
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to navigate to dock monitor settings", ex);
        }
    }

    private void InitializeSettings()
    {
        // Initialize UI controls to match current settings
        DockPositionComboBox.SelectedIndex = SelectedSideIndex;
        DockSizeComboBox.SelectedIndex = SelectedDockSizeIndex;
        BackdropComboBox.SelectedIndex = SelectedBackdropIndex;
        UpdateDockSizeCardVisibility();
    }

    private async void PickBackgroundImage_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (XamlRoot?.ContentIslandEnvironment is null)
            {
                return;
            }

            var windowId = XamlRoot?.ContentIslandEnvironment?.AppWindowId ?? new Microsoft.UI.WindowId(0);

            var picker = new FileOpenPicker(windowId)
            {
                CommitButtonText = ViewModels.Properties.Resources.builtin_settings_appearance_pick_background_image_title!,
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                ViewMode = PickerViewMode.Thumbnail,
            };

            string[] extensions = [".png", ".bmp", ".jpg", ".jpeg", ".jfif", ".gif", ".tiff", ".tif", ".webp", ".jxr"];
            foreach (var ext in extensions)
            {
                picker.FileTypeFilter!.Add(ext);
            }

            var file = await picker.PickSingleFileAsync()!;
            if (file != null)
            {
                ViewModel.DockAppearance.BackgroundImagePath = file.Path ?? string.Empty;
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to pick background image file for dock", ex);
        }
    }

    private void OpenWindowsColorsSettings_Click(Hyperlink sender, HyperlinkClickEventArgs args)
    {
        // LOAD BEARING (or BEAR LOADING?): Process.Start with UseShellExecute inside a XAML input event can trigger WinUI reentrancy
        // and cause FailFast crashes. Task.Run moves the call off the UI thread to prevent hard process termination.
        Task.Run(() =>
        {
            try
            {
                _ = Process.Start(new ProcessStartInfo("ms-settings:colors") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to open Windows Settings", ex);
            }
        });
    }

    // Property bindings for ComboBoxes
    public int SelectedDockSizeIndex
    {
        get => DockSizeToSelectedIndex(ViewModel.Dock_DockSize);
        set => ViewModel.Dock_DockSize = SelectedIndexToDockSize(value);
    }

    public int SelectedSideIndex
    {
        get => SideToSelectedIndex(ViewModel.Dock_Side);
        set
        {
            ViewModel.Dock_Side = SelectedIndexToSide(value);
            UpdateDockSizeCardVisibility();
        }
    }

    public int SelectedBackdropIndex
    {
        get => BackdropToSelectedIndex(ViewModel.Dock_Backdrop);
        set => ViewModel.Dock_Backdrop = SelectedIndexToBackdrop(value);
    }

    public bool ShowLabels
    {
        get => ViewModel.Dock_ShowLabels;
        set => ViewModel.Dock_ShowLabels = value;
    }

    // Conversion methods for ComboBox bindings
    private static int DockSizeToSelectedIndex(DockSize size) => size switch
    {
        DockSize.Default => 0,
        DockSize.Compact => 1,
        _ => 0,
    };

    private static DockSize SelectedIndexToDockSize(int index) => index switch
    {
        0 => DockSize.Default,
        1 => DockSize.Compact,
        _ => DockSize.Default,
    };

    private static int SideToSelectedIndex(DockSide side) => side switch
    {
        DockSide.Left => 0,
        DockSide.Top => 1,
        DockSide.Right => 2,
        DockSide.Bottom => 3,
        _ => 1,
    };

    private static DockSide SelectedIndexToSide(int index) => index switch
    {
        0 => DockSide.Left,
        1 => DockSide.Top,
        2 => DockSide.Right,
        3 => DockSide.Bottom,
        _ => DockSide.Top,
    };

    private static int BackdropToSelectedIndex(DockBackdrop backdrop) => backdrop switch
    {
        DockBackdrop.Transparent => 0,
        DockBackdrop.Acrylic => 1,
        DockBackdrop.Mica => 2,
        DockBackdrop.MicaAlt => 3,
        _ => 1,
    };

    private static DockBackdrop SelectedIndexToBackdrop(int index) => index switch
    {
        0 => DockBackdrop.Transparent,
        1 => DockBackdrop.Acrylic,
        2 => DockBackdrop.Mica,
        3 => DockBackdrop.MicaAlt,
        _ => DockBackdrop.Acrylic,
    };

    private void UpdateDockSizeCardVisibility()
    {
        var side = ViewModel.Dock_Side;
        var isTopOrBottom = side == DockSide.Top || side == DockSide.Bottom;
        DockSizeSettingsCard.Visibility = isTopOrBottom ? Visibility.Visible : Visibility.Collapsed;
    }

    private List<TopLevelViewModel> GetAllBands()
    {
        var allBands = new List<TopLevelViewModel>();

        var tlcManager = App.Current.Services.GetService<TopLevelCommandManager>()!;

        foreach (var item in tlcManager.GetDockBandsSnapshot())
        {
            if (item.IsDockBand)
            {
                allBands.Add(item);
            }
        }

        return allBands;
    }

    private List<DockBandSettingsViewModel> GetAllBandSettings()
    {
        var allSettings = new List<DockBandSettingsViewModel>();

        // var allBands = GetAllBands();
        var tlcManager = App.Current.Services.GetService<TopLevelCommandManager>()!;
        var settingsModel = App.Current.Services.GetRequiredService<ISettingsService>().Settings;
        var settingsService = App.Current.Services.GetRequiredService<ISettingsService>();
        var dockViewModel = App.Current.Services.GetService<DockViewModel>()!;
        var allBands = tlcManager.GetDockBandsSnapshot();
        foreach (var band in allBands)
        {
            var setting = band.DockBandSettings;
            if (setting is not null)
            {
                var bandVm = dockViewModel.FindBandByTopLevel(band);
                allSettings.Add(new(
                    dockSettingsModel: setting,
                    topLevelAdapter: band,
                    bandViewModel: bandVm,
                    settingsService: settingsService
                ));
            }
        }

        return allSettings;
    }
}
