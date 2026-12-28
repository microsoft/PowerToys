// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.WinUI.Controls;
using Microsoft.PowerToys.Common.UI.Controls.Window;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.HotkeyConflicts;
using Microsoft.PowerToys.Settings.UI.Services;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.PowerToys.Settings.UI.Views;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using WinUIEx;

namespace Microsoft.PowerToys.Settings.UI.SettingsXAML.Controls.Dashboard
{
    public sealed partial class ShortcutConflictWindow : WindowEx
    {
        private readonly DeferredWindowIcon _windowIcon;

        public ShortcutConflictViewModel ViewModel { get; private set; }

        public ShortcutConflictWindow()
        {
            App.ThemeService.ThemeChanged += OnThemeChanged;
            App.ThemeService.ApplyTheme();

            var settingsUtils = SettingsUtils.Default;

            ViewModel = new ShortcutConflictViewModel(
                settingsUtils,
                SettingsRepository<GeneralSettings>.GetInstance(settingsUtils),
                ShellPage.SendDefaultIPCMessage,
                DispatcherQueue);

            InitializeComponent();

            // Set DataContext on the root Grid instead of the Window
            RootGrid.DataContext = ViewModel;

            _windowIcon = new DeferredWindowIcon(
                () => AppWindow.SetIcon("Assets\\Settings\\icon.ico"),
                () => this.Activated -= Window_Activated_SetIcon);
            this.Activated += Window_Activated_SetIcon;

            const string fallbackTitle = "PowerToys shortcut conflicts";
            this.Title = fallbackTitle;
            titleBar.Title = fallbackTitle;

            // Set localized window title
            var resourceLoader = ResourceLoaderInstance.ResourceLoader;
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(titleBar);
            TitleBarHelper.SetPreferredTheme(this);

            var windowTitle = resourceLoader.GetString("ShortcutConflictWindow_Title");

            // Guard against an empty title: ResourceLoader.GetString returns "" when the resource
            // map can't be resolved, and an empty native window title can fault the WinUI TitleBar
            // control while it reads AppWindow.Title during a deferred layout pass.
            if (string.IsNullOrEmpty(windowTitle))
            {
                windowTitle = fallbackTitle;
            }

            this.Title = windowTitle;
            titleBar.Title = windowTitle;
            this.CenterOnScreen();

            ViewModel.OnPageLoaded();
        }

        private void OnThemeChanged(object sender, ElementTheme theme)
        {
            WindowHelper.SetTheme(this, theme);
        }

        private void CenterOnScreen()
        {
            var displayArea = DisplayArea.GetFromWindowId(this.AppWindow.Id, DisplayAreaFallback.Nearest);
            if (displayArea != null)
            {
                var windowSize = this.AppWindow.Size;
                var centeredPosition = new PointInt32
                {
                    X = (displayArea.WorkArea.Width - windowSize.Width) / 2,
                    Y = (displayArea.WorkArea.Height - windowSize.Height) / 2,
                };
                this.AppWindow.Move(centeredPosition);
            }
        }

        private void SettingsCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is SettingsCard settingsCard &&
                settingsCard.DataContext is ModuleHotkeyData moduleData)
            {
                var moduleType = moduleData.ModuleType;
                NavigationService.Navigate(ModuleGpoHelper.GetModulePageType(moduleType));
                this.Close();
            }
        }

        private void OnIgnoreConflictClicked(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox checkBox && checkBox.DataContext is HotkeyConflictGroupData conflictGroup)
            {
                // The Click event only fires from user interaction, not programmatic changes
                if (checkBox.IsChecked == true)
                {
                    IgnoreConflictGroup(conflictGroup);
                }
                else
                {
                    UnignoreConflictGroup(conflictGroup);
                }
            }
        }

        private void IgnoreConflictGroup(HotkeyConflictGroupData conflictGroup)
        {
            try
            {
                // Ignore all hotkey settings in this conflict group
                if (conflictGroup.Modules != null)
                {
                    HotkeySettings hotkey = new(conflictGroup.Hotkey.Win, conflictGroup.Hotkey.Ctrl, conflictGroup.Hotkey.Alt, conflictGroup.Hotkey.Shift, conflictGroup.Hotkey.Key);
                    ViewModel.IgnoreShortcut(hotkey);
                }
            }
            catch
            {
            }
        }

        private void UnignoreConflictGroup(HotkeyConflictGroupData conflictGroup)
        {
            try
            {
                // Unignore all hotkey settings in this conflict group
                if (conflictGroup.Modules != null)
                {
                    HotkeySettings hotkey = new(conflictGroup.Hotkey.Win, conflictGroup.Hotkey.Ctrl, conflictGroup.Hotkey.Alt, conflictGroup.Hotkey.Shift, conflictGroup.Hotkey.Key);
                    ViewModel.UnignoreShortcut(hotkey);
                }
            }
            catch
            {
            }
        }

        private void WindowEx_Closed(object sender, WindowEventArgs args)
        {
            _windowIcon.OnWindowClosing();
            ViewModel?.Dispose();

            var mainWindow = App.GetSettingsWindow();
            if (mainWindow != null)
            {
                mainWindow.CloseHiddenWindow();
            }

            App.ThemeService.ThemeChanged -= OnThemeChanged;
        }

        private void Window_Activated_SetIcon(object sender, WindowActivatedEventArgs args)
        {
            _windowIcon.OnWindowActivated(args.WindowActivationState);
        }
    }
}
