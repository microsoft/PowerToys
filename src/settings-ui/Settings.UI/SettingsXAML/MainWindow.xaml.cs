// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.PowerLauncher.Telemetry;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.Settings.UI.Views;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Data.Json;
using WinRT.Interop;

namespace Microsoft.PowerToys.Settings.UI
{
    public sealed partial class MainWindow : Window
    {
        private static readonly TimeSpan FirstShowTimeout = TimeSpan.FromSeconds(2);

        private bool _placementPending = true;
        private bool _showPending;
        private bool _bringToForegroundPending;
        private DispatcherQueueTimer _firstShowTimer;

        public MainWindow()
        {
            var bootTime = new System.Diagnostics.Stopwatch();
            bootTime.Start();

            this.Activated += Window_Activated_SetIcon;

            App.ThemeService.ThemeChanged += OnThemeChanged;
            App.ThemeService.ApplyTheme();

            this.ExtendsContentIntoTitleBar = true;

            ShellPage.SetElevationStatus(App.IsElevated);
            ShellPage.SetIsUserAnAdmin(App.IsUserAnAdmin);

            // Size and position the window while it is hidden, so the content is built before the
            // window is shown. ShowWithSavedPlacement shows it with its saved show state.
            var hWnd = WindowNative.GetWindowHandle(this);
            var placement = WindowHelper.DeserializePlacementOrDefault(hWnd);
            placement.ShowCmd = NativeMethods.SW_HIDE;
            NativeMethods.SetWindowPlacement(hWnd, ref placement);

            // Fallback in case the window gets activated without ShowWithSavedPlacement.
            this.Activated += Window_Activated;

            var loader = ResourceLoaderInstance.ResourceLoader;
            Title = App.IsElevated ? loader.GetString("SettingsWindow_AdminTitle") : loader.GetString("SettingsWindow_Title");

            // send IPC Message
            ShellPage.SetDefaultSndMessageCallback(msg =>
            {
                // IPC Manager is null when launching runner directly
                App.GetTwoWayIPCManager()?.Send(msg);
            });

            // send IPC Message
            ShellPage.SetRestartAdminSndMessageCallback(msg =>
            {
                App.GetTwoWayIPCManager()?.Send(msg);
                Environment.Exit(0); // close application
            });

            // send IPC Message
            ShellPage.SetCheckForUpdatesMessageCallback(msg =>
            {
                App.GetTwoWayIPCManager()?.Send(msg);
            });

            // open main window
            ShellPage.SetOpenMainWindowCallback(type =>
            {
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
                     App.OpenSettingsWindow(type));
            });

            // open main window
            ShellPage.SetUpdatingGeneralSettingsCallback((ModuleType moduleType, bool isEnabled) =>
            {
                SettingsRepository<GeneralSettings> repository = SettingsRepository<GeneralSettings>.GetInstance(SettingsUtils.Default);
                GeneralSettings generalSettingsConfig = repository.SettingsConfig;
                bool needToUpdate = ModuleHelper.GetIsModuleEnabled(generalSettingsConfig, moduleType) != isEnabled;

                if (needToUpdate)
                {
                    ModuleHelper.SetIsModuleEnabled(generalSettingsConfig, moduleType, isEnabled);
                    var outgoing = new OutGoingGeneralSettings(generalSettingsConfig);

                    // Save settings to file
                    SettingsUtils.Default.SaveSettings(generalSettingsConfig.ToJsonString());

                    // Send IPC message asynchronously to avoid blocking UI and potential recursive calls
                    Task.Run(() =>
                    {
                        ShellPage.SendDefaultIPCMessage(outgoing.ToString());
                    });

                    ShellPage.ShellHandler?.SignalGeneralDataUpdate();
                }

                return needToUpdate;
            });

            this.InitializeComponent();

            WindowHelper.SetSizeLimits(this, minWidth: 480, minHeight: 480);
            WindowHelper.SetTheme(this, App.ThemeService.Theme);
            SetTitleBar();

            // receive IPC Message
            App.IPCMessageReceivedCallback = (string msg) =>
            {
                if (ShellPage.ShellHandler.IPCResponseHandleList != null)
                {
                    var success = JsonObject.TryParse(msg, out JsonObject json);
                    if (success)
                    {
                        foreach (Action<JsonObject> handle in ShellPage.ShellHandler.IPCResponseHandleList)
                        {
                            handle(json);
                        }
                    }
                    else
                    {
                        Logger.LogError("Failed to parse JSON from IPC message.");
                    }
                }
            };

            bootTime.Stop();

            PowerToysTelemetry.Log.WriteEvent(new SettingsBootEvent() { BootTimeMs = bootTime.ElapsedMilliseconds });
        }

        private void SetTitleBar()
        {
            // We need to assign the window here so it can configure the custom title bar area correctly.
            shellPage.TitleBar.Window = this;
            this.ExtendsContentIntoTitleBar = true;
            WindowHelpers.ForceTopBorder1PixelInsetOnWindows10(WindowNative.GetWindowHandle(this));
        }

        public void NavigateToSection(Type type)
        {
            ShellPage.Navigate(type);
        }

        /// <summary>
        /// Shows and activates the window. The first time, it waits for the content to load in the hidden window,
        /// then shows it with its saved size, position and show state (normal or maximized).
        /// </summary>
        public void ShowWithSavedPlacement(bool bringToForeground = false)
        {
            _bringToForegroundPending |= bringToForeground;

            // Loading the content in a window that is already shown and activated is slower.
            if (_placementPending && Content is FrameworkElement { IsLoaded: false } root)
            {
                if (!_showPending)
                {
                    _showPending = true;
                    root.Loaded += Content_Loaded;

                    _firstShowTimer = DispatcherQueue.CreateTimer();
                    _firstShowTimer.Interval = FirstShowTimeout;
                    _firstShowTimer.IsRepeating = false;
                    _firstShowTimer.Tick += (_, _) => ShowNow();
                    _firstShowTimer.Start();
                }

                return;
            }

            ShowNow();
        }

        private void Content_Loaded(object sender, RoutedEventArgs e)
        {
            ShowNow();
        }

        private void CancelPendingShow()
        {
            if (!_showPending)
            {
                return;
            }

            _showPending = false;
            ((FrameworkElement)Content).Loaded -= Content_Loaded;
            _firstShowTimer.Stop();
        }

        private void ShowNow()
        {
            CancelPendingShow();

            // Cloaking is turned off for now.
            // if (_placementPending)
            // {
            //     WindowHelper.CloakUntilContentRendered(this);
            // }
            RestorePlacement();
            Activate();

            if (_bringToForegroundPending)
            {
                _bringToForegroundPending = false;

                // https://github.com/microsoft/microsoft-ui-xaml/issues/7595 - Activate doesn't bring window to the foreground
                // Need to call SetForegroundWindow to actually gain focus.
                WindowHelpers.BringToForeground(WindowNative.GetWindowHandle(this));
            }
        }

        public void BeginWindowSession()
        {
            shellPage.BeginWindowSession();
        }

        public void CloseHiddenWindow()
        {
            var hWnd = WindowNative.GetWindowHandle(this);
            if (!_showPending && !NativeMethods.IsWindowVisible(hWnd))
            {
                Close();
            }
        }

        private void Window_Closed(object sender, WindowEventArgs args)
        {
            CancelPendingShow();

            var hWnd = WindowNative.GetWindowHandle(this);
            WindowHelper.SerializePlacement(hWnd);

            if (!App.IsSecondaryWindowOpen())
            {
                shellPage.Dispose();
                App.ClearSettingsWindow();
                App.ThemeService.ThemeChanged -= OnThemeChanged;
            }
            else
            {
                args.Handled = true;
                NativeMethods.ShowWindow(hWnd, NativeMethods.SW_HIDE);
            }
        }

        private void Window_Activated_SetIcon(object sender, WindowActivatedEventArgs args)
        {
            // Set window icon
            AppWindow.SetIcon("Assets\\Settings\\icon.ico");
        }

        private void Window_Activated(object sender, WindowActivatedEventArgs args)
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated)
            {
                RestorePlacement();
            }
        }

        private void RestorePlacement()
        {
            if (!_placementPending)
            {
                return;
            }

            _placementPending = false;
            this.Activated -= Window_Activated;

            var hWnd = WindowNative.GetWindowHandle(this);
            var placement = WindowHelper.DeserializePlacementOrDefault(hWnd);

            // Without a saved placement the current (hidden) placement is returned, so don't keep SW_HIDE.
            placement.ShowCmd = placement.ShowCmd == NativeMethods.SW_SHOWMAXIMIZED ? NativeMethods.SW_SHOWMAXIMIZED : NativeMethods.SW_SHOWNORMAL;
            NativeMethods.SetWindowPlacement(hWnd, ref placement);
        }

        private void OnThemeChanged(object sender, ElementTheme theme)
        {
            WindowHelper.SetTheme(this, theme);
        }

        internal void EnsurePageIsSelected()
        {
            ShellPage.EnsurePageIsSelected();
        }
    }
}
