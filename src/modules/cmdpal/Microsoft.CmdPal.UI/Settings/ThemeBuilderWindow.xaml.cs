// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIEx;

using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Settings;

public sealed partial class ThemeBuilderWindow : WindowEx
{
    private static ThemeBuilderWindow? _activeWindow;
    private bool _allowClose;
    private bool _hasInitialActivation;
    private bool _isConfirmingClose;

    public ThemeBuilderWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.Title = RS_.GetString("Settings_ThemeBuilder_Title/Text");

        AppTitleBar.Title = AppWindow.Title;
        var workArea = (DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest) ?? DisplayArea.Primary).WorkArea;
        var scale = this.GetDpiForWindow() / 96d;
        Width = Math.Min(Width, workArea.Width / scale);
        Height = Math.Min(Height, workArea.Height / scale);
        this.CenterOnScreen();
        AppWindow.Closing += AppWindow_Closing;
        Activated += ThemeBuilderWindow_Activated;
        Closed += ThemeBuilderWindow_Closed;
    }

    public static void ShowBuilder(string? themeId = null, ThemeTarget target = ThemeTarget.All, bool? dark = null)
    {
        var existing = _activeWindow is not null;
        var window = _activeWindow ??= new ThemeBuilderWindow();
        var page = window.BuilderPage;
        if (!page.ViewModel.IsDirty && !page.IsConfirming && !window._isConfirmingClose)
        {
            page.ViewModel.RefreshActiveTheme();
            if (themeId is not null)
            {
                var themes = page.ViewModel.Themes;
                var theme = themes.FirstOrDefault(item => string.Equals(item.Id, themeId, StringComparison.OrdinalIgnoreCase));
                if (theme is not null)
                {
                    page.ViewModel.SelectTheme(themes.IndexOf(theme));
                }
            }

            if (dark.HasValue)
            {
                page.ViewModel.SetVariant(dark.Value ? 1 : 0);
            }
            else
            {
                page.ViewModel.SetPreviewMode((int)UserTheme.Default);
            }

            page.ViewModel.SetSurface(target switch
            {
                ThemeTarget.Dock => 1,
                ThemeTarget.Flyout => 2,
                _ => 0,
            });
        }

        window.Activate();
        if (existing)
        {
            window.BringToFront();
        }
    }

    private async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (BuilderPage.IsConfirming)
        {
            args.Cancel = true;
            return;
        }

        if (_allowClose || !BuilderPage.ViewModel.IsDirty)
        {
            return;
        }

        args.Cancel = true;
        if (_isConfirmingClose)
        {
            return;
        }

        _isConfirmingClose = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = RS_.GetString("Settings_ThemeBuilder_Close_Title"),
                Content = RS_.GetString("Settings_ThemeBuilder_Close_Message"),
                PrimaryButtonText = RS_.GetString("Settings_ThemeBuilder_Close_Save"),
                SecondaryButtonText = RS_.GetString("Settings_ThemeBuilder_Close_Discard"),
                CloseButtonText = RS_.GetString("Settings_ThemeBuilder_Close_KeepEditing"),
                IsPrimaryButtonEnabled = BuilderPage.ViewModel.CanSave,
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = BuilderPage.XamlRoot,
            };

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                if (!BuilderPage.ViewModel.TrySave())
                {
                    return;
                }
            }
            else if (result == ContentDialogResult.Secondary)
            {
                BuilderPage.ViewModel.CancelChanges();
            }
            else
            {
                return;
            }

            _allowClose = true;
            Close();
        }
        finally
        {
            _isConfirmingClose = false;
        }
    }

    private void ThemeBuilderWindow_Closed(object sender, WindowEventArgs args)
    {
        AppWindow.Closing -= AppWindow_Closing;
        Activated -= ThemeBuilderWindow_Activated;
        BuilderPage.Dispose();
        if (ReferenceEquals(_activeWindow, this))
        {
            _activeWindow = null;
        }
    }

    private void ThemeBuilderWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            return;
        }

        if (_hasInitialActivation)
        {
            _ = DispatcherQueue.TryEnqueue(BuilderPage.RefreshPreviewWallpaper);
        }

        _hasInitialActivation = true;
    }
}
