// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using CommunityToolkit.Mvvm.Messaging;
using ManagedCommon;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.Messages;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.Storage.Pickers;
using Windows.Graphics.Imaging;
using Windows.Win32.Foundation;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Settings;

/// <summary>
/// An empty page that can be used on its own or navigated to within a Frame.
/// </summary>
public sealed partial class AppearancePage : Page, IDisposable
{
    private readonly TaskScheduler _mainTaskScheduler = TaskScheduler.FromCurrentSynchronizationContext();

    private CompactPositionPickerWindow? _compactPositionPickerWindow;
    private bool _isOpeningCompactPositionPicker;

    internal SettingsViewModel ViewModel { get; }

    internal SavedThemePickerViewModel SavedThemes { get; }

    public AppearancePage()
    {
        InitializeComponent();

        var themeService = App.Current.Services.GetRequiredService<IThemeService>();
        var topLevelCommandManager = App.Current.Services.GetService<TopLevelCommandManager>()!;
        var settingsService = App.Current.Services.GetRequiredService<ISettingsService>();
        var languageService = App.Current.Services.GetRequiredService<ILanguageService>();
        ViewModel = new SettingsViewModel(topLevelCommandManager, _mainTaskScheduler, themeService, settingsService, languageService);
        SavedThemes = new SavedThemePickerViewModel(
            settingsService,
            App.Current.Services.GetRequiredService<IThemeCatalogService>(),
            themeService,
            RS_.GetString("Settings_ThemeBuilder_BuiltIn"));
        SavedThemes.PropertyChanged += SavedThemes_PropertyChanged;
        Unloaded += AppearancePage_Unloaded;
    }

    public void Dispose()
    {
        SavedThemes.PropertyChanged -= SavedThemes_PropertyChanged;
        SavedThemes.Dispose();
        ViewModel.Dispose();
    }

    private void AppearancePage_Unloaded(object sender, RoutedEventArgs e)
    {
        _compactPositionPickerWindow?.Close();
        _compactPositionPickerWindow = null;
    }

    private void OpenRecentItemsSettings_Click(object sender, RoutedEventArgs e)
    {
        WeakReferenceMessenger.Default.Send(new OpenSettingsMessage(
            SettingsLinkId: SettingsLinkIds.Appearance.HomeRecentCommands));
    }

    private async void OpenCompactPositionPicker_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_compactPositionPickerWindow is not null)
            {
                _compactPositionPickerWindow.Activate();
                return;
            }

            if (_isOpeningCompactPositionPicker || XamlRoot?.ContentIslandEnvironment is null)
            {
                return;
            }

            SoftwareBitmapSource? screenshotSource = null;
            try
            {
                _isOpeningCompactPositionPicker = true;
                OpenCompactPositionPickerButton.IsEnabled = false;

                var windowId = XamlRoot.ContentIslandEnvironment.AppWindowId;
                var displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Nearest) ?? DisplayArea.Primary;
                screenshotSource = await CreateScreenshotSourceAsync(DesktopScreenshotHelper.CaptureAsync(displayArea.OuterBounds));

                if (!IsLoaded)
                {
                    return;
                }

                var picker = new CompactPositionPickerWindow(
                    displayArea,
                    screenshotSource,
                    ViewModel.CompactCenterHeightPercentage);
                screenshotSource = null; // The picker now owns the screenshot.
                picker.PositionSaved += percentage => ViewModel.CompactCenterHeightPercentage = percentage;
                picker.Closed += PickerClosedHandler;

                _compactPositionPickerWindow = picker;
                picker.Activate();

                void PickerClosedHandler(object sender, WindowEventArgs args)
                {
                    picker.Closed -= PickerClosedHandler;
                    if (ReferenceEquals(_compactPositionPickerWindow, picker))
                    {
                        _compactPositionPickerWindow = null;
                    }

                    if (IsLoaded)
                    {
                        _ = OpenCompactPositionPickerButton.Focus(FocusState.Programmatic);
                    }
                }
            }
            finally
            {
                screenshotSource?.Dispose();
                _isOpeningCompactPositionPicker = false;
                if (IsLoaded)
                {
                    OpenCompactPositionPickerButton.IsEnabled = true;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to open the compact position picker", ex);
        }
    }

    private static async Task<SoftwareBitmapSource?> CreateScreenshotSourceAsync(Task<SoftwareBitmap?> captureTask)
    {
        SoftwareBitmapSource? source = null;
        try
        {
            using var bitmap = await captureTask;
            if (bitmap is null)
            {
                return null;
            }

            source = new SoftwareBitmapSource();
            await source.SetBitmapAsync(bitmap);
            return source;
        }
        catch (Exception ex)
        {
            source?.Dispose();
            Logger.LogError("Failed to capture the desktop for the compact position picker", ex);
            return null;
        }
    }

    private async void PickBackgroundImage_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (XamlRoot?.ContentIslandEnvironment is null)
            {
                return;
            }

            var windowId = XamlRoot?.ContentIslandEnvironment?.AppWindowId ?? new WindowId(0);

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
                ViewModel.Appearance.BackgroundImagePath = file.Path ?? string.Empty;
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to pick background image file", ex);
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

    private void OpenSystemSettings_Click(object sender, RoutedEventArgs e)
    {
        // Hyperlink with NavigateUri won't work for this URI, so we have to do it manually.
        _ = global::Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:notifications"));
    }

    private void OpenCommandPalette_Click(object sender, RoutedEventArgs e)
    {
        WeakReferenceMessenger.Default.Send<HotkeySummonMessage>(new(string.Empty, HWND.Null));
    }

    private void OpenThemeBuilder_Click(object sender, RoutedEventArgs e)
    {
        ThemeBuilderWindow.ShowBuilder(
            SavedThemes.Target == ThemeTarget.All ? SavedThemes.Selection.Palette : SavedThemes.Selection.Get(SavedThemes.Target),
            SavedThemes.Target,
            SavedThemes.BuilderDark);
    }
}
