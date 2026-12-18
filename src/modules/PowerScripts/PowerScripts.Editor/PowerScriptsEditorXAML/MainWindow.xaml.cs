// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PowerScripts.Editor.Helpers;
using PowerScripts.Editor.Views;
using PowerScripts.UI.ViewModels;
using Windows.Graphics;

namespace PowerScripts.Editor;

public sealed partial class MainWindow : Window
{
    private readonly Frame[] _frames = { new(), new(), new() };
    private readonly Type[] _pages = { typeof(MyScriptsPage), typeof(PowerScriptsActivityPage), typeof(ConsumerModulesPage) };
    private readonly PowerScriptsViewModel _viewModel;
    private readonly SettingsRepository<GeneralSettings> _generalSettings;
    private bool _isClosed;

    public MainWindow()
    {
        _generalSettings = SettingsRepository<GeneralSettings>.GetInstance(SettingsUtils.Default);
        _viewModel = new PowerScriptsViewModel(_generalSettings, null);
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(EditorTitleBar);
        Root.ActualThemeChanged += Root_ActualThemeChanged;
        _generalSettings.SettingsChanged += GeneralSettings_Changed;
        ApplyTheme(_generalSettings.SettingsConfig.Theme);
        Root_ActualThemeChanged(Root, null);
        Closed += MainWindow_Closed;
        AppWindow.Resize(new SizeInt32(1400, 920));
        foreach (var frame in _frames)
        {
            frame.Navigated += (_, _) => UpdateBackButton();
        }

        Navigation.SelectedItem = MyScriptsTab;
        Activated += async (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated && _frames[0].Content is MyScriptsPage page)
            {
                await page.RefreshConfigurationAsync();
            }

            if (args.WindowActivationState != WindowActivationState.Deactivated && ReferenceEquals(TabContent.Content, _frames[2]) && _frames[2].Content is ConsumerModulesPage consumers)
            {
                await consumers.RefreshConsumersAsync();
            }
        };
    }

    private void ApplyTheme(string theme)
    {
        Root.RequestedTheme = theme?.ToLowerInvariant() switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
    }

    private void GeneralSettings_Changed(GeneralSettings settings) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_isClosed)
        {
            ApplyTheme(settings.Theme);
        }
    });

    private void Root_ActualThemeChanged(FrameworkElement sender, object args)
    {
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            AppWindow.TitleBar.PreferredTheme = sender.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        }
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _generalSettings.SettingsChanged -= GeneralSettings_Changed;
        Root.ActualThemeChanged -= Root_ActualThemeChanged;
        Closed -= MainWindow_Closed;
    }

    private void Navigation_Loaded(object sender, RoutedEventArgs args)
    {
        if (Navigation.SettingsItem is NavigationViewItem settingsItem)
        {
            settingsItem.Content = PowerScriptsViewModel.GetResourceString("PowerScripts_WorkspaceSettings.Content");
            settingsItem.SelectsOnInvoked = false;
            settingsItem.Style = (Style)Application.Current.Resources["MainNavigationViewItemStyle"];
            AutomationProperties.SetAutomationId(settingsItem, "PowerScriptsGlobalSettings");
        }
    }

    private void Navigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is not string tag)
        {
            return;
        }

        var index = int.Parse(tag, CultureInfo.InvariantCulture);
        var frame = _frames[index];
        if (frame.Content is null && !frame.Navigate(_pages[index], _viewModel))
        {
            throw new InvalidOperationException("Unable to open the PowerScripts editor page.");
        }

        TabContent.Content = frame;
        UpdateBackButton();
    }

    internal void ShowActivity() => Navigation.SelectedItem = ActivityTab;

    internal void UpdateBackButton()
    {
        var frame = TabContent.Content as Frame;
        EditorTitleBar.IsBackButtonVisible = frame is { CanGoBack: true };
        EditorTitleBar.IsBackButtonEnabled = frame is { CanGoBack: true } &&
            frame.Content is not PowerScriptTemplatesPage { IsCreating: true };
        EditorSearch.IsEnabled = _frames[0].Content is not PowerScriptTemplatesPage;
    }

    private void TitleBar_BackRequested(TitleBar sender, object args)
    {
        if (TabContent.Content is Frame { CanGoBack: true } frame)
        {
            EditorNavigation.GoBack(frame);
        }
    }

    private void SearchAccelerator_Invoked(Microsoft.UI.Xaml.Input.KeyboardAccelerator sender, Microsoft.UI.Xaml.Input.KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = EditorSearch.IsEnabled && EditorSearch.Focus(FocusState.Keyboard);
    }

    private void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput && TabContent is not null &&
            _frames[0].Content is not PowerScriptTemplatesPage)
        {
            Navigation.SelectedItem = MyScriptsTab;
            if (_frames[0].Content is not MyScriptsPage)
            {
                _frames[0].Navigate(typeof(MyScriptsPage), _viewModel);
            }
        }
    }

    private void Navigation_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.IsSettingsInvoked)
        {
            try
            {
                EditorNavigation.OpenGlobalSettings();
            }
            catch (Exception exception)
            {
                Logger.LogError("Unable to open PowerScripts Settings.", exception);
                ShellError.Message = exception.Message;
                ShellError.IsOpen = true;
            }
        }
    }
}
