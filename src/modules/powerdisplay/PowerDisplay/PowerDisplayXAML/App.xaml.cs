// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.PowerToys.Common.UI.Controls.Window;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PowerDisplay.Common;
using PowerDisplay.Common.Services;
using PowerDisplay.Helpers;
using PowerDisplay.Ipc;
using PowerDisplay.ViewModels;
using PowerToys.Interop;
using WinUIEx;

namespace PowerDisplay
{
    public sealed partial class App : Application, IDisposable
    {
        private const uint WmDisplayChange = 0x007E;

        private readonly SettingsUtils _settingsUtils = SettingsUtils.Default;
        private readonly DispatcherQueue _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        private readonly CancellationTokenSource _lifetime = new();
        private readonly int _powerToysRunnerPid;
        private readonly string? _pipeName;

        private WindowEx? _lifetimeWindow;
        private WindowMessageHook? _messageHook;
        private MainViewModel? _viewModel;
        private PowerDisplayFlyoutHost? _flyoutHost;
        private HotkeyService? _hotkeyService;
        private TrayIconService? _trayIconService;
        private bool _toggleOnStartup;
        private bool _displayModeRefreshPending;
        private bool _cliServerStarted;
        private bool _shuttingDown;

        public App(int runnerPid, string? pipeName)
        {
            _powerToysRunnerPid = runnerPid;
            _pipeName = pipeName;

            InitializeComponent();
            TypePreservation.PreserveTypes();

            try
            {
                PowerToysTelemetry.Log.WriteEvent(new Telemetry.Events.PowerDisplayStartEvent());
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"App constructor: Telemetry failed: {ex.Message}");
            }

            string appLanguage = LanguageHelper.LoadLanguage();
            if (!string.IsNullOrEmpty(appLanguage))
            {
                Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = appLanguage;
            }

            UnhandledException += (_, e) => Logger.LogError("Unhandled exception", e.Exception);
        }

        public void Dispose()
        {
            if (_shuttingDown)
            {
                return;
            }

            _shuttingDown = true;
            _lifetime.Cancel();
            _flyoutHost?.Dispose();
            _trayIconService?.Destroy();
            _hotkeyService?.Dispose();
            _messageHook?.Dispose();
            if (_viewModel is { } viewModel)
            {
                viewModel.InitializationCompleted -= OnViewModelInitializationCompleted;
                viewModel.Dispose();
            }

            _lifetimeWindow?.Close();
            _lifetime.Dispose();
            GC.SuppressFinalize(this);
        }

        protected override async void OnLaunched(LaunchActivatedEventArgs args)
        {
            // Phase 0: Must run before any DDC/CI initialization.
            try
            {
                if (CrashRecovery.CreateDefault().DetectOrphanAndDisable())
                {
                    Logger.LogWarning("Phase 0: orphan discovery.lock detected; auto-disable sequence executed; exiting");
                    Environment.Exit(0);
                }
            }
            catch (Exception ex)
            {
                Logger.LogError($"Phase 0: auto-disable sequence failed: {ex}");
                Environment.Exit(1);
            }

            try
            {
                if (_powerToysRunnerPid > 0)
                {
                    RunnerHelper.WaitForPowerToysRunner(_powerToysRunnerPid, RequestShutdown);
                }

                var lifetimeWindow = await InitializeLifetimeWindowAsync();
                if (_shuttingDown)
                {
                    return;
                }

                var viewModel = new MainViewModel();
                _viewModel = viewModel;
                viewModel.InitializationCompleted += OnViewModelInitializationCompleted;
                if (viewModel.IsInitialized)
                {
                    StartCliServer(viewModel);
                }

                var flyoutHost = new PowerDisplayFlyoutHost(viewModel);
                _flyoutHost = flyoutHost;
                var hotkeyService = new HotkeyService(_settingsUtils, RequestToggleFlyout);
                _hotkeyService = hotkeyService;
                _messageHook = new WindowMessageHook(lifetimeWindow, HandleWindowMessage);
                hotkeyService.Initialize(lifetimeWindow.GetWindowHandle());

                var trayIconService = new TrayIconService(
                    _settingsUtils,
                    () => flyoutHost.IsVisibleOrTransitioning,
                    OnTrayIconClicked,
                    RequestShutdown,
                    () => SettingsDeepLink.OpenSettings(true));
                _trayIconService = trayIconService;
                trayIconService.MouseWheelScrolled += viewModel.AdjustBrightnessFromTrayWheel;
                trayIconService.CanProcessMouseWheel = () => viewModel.CanAdjustBrightnessFromTrayWheel;
                trayIconService.SetupTrayIcon();

                RegisterEvent(Constants.TogglePowerDisplayEvent(), ToggleFlyout);
                RegisterEvent(Constants.TerminatePowerDisplayEvent(), () => Shutdown());
                RegisterEvent(Constants.SettingsUpdatedPowerDisplayEvent(), () =>
                {
                    viewModel.ApplySettingsFromUI();
                    trayIconService.SetupTrayIcon();
                });
                RegisterEvent(Constants.HotkeyUpdatedPowerDisplayEvent(), hotkeyService.ReloadSettings);
                RegisterEvent(Constants.PowerDisplaySendSettingsTelemetryEvent(), viewModel.SendSettingsTelemetry);
                RegisterEvent(Constants.RescanPowerDisplayMonitorsEvent(), () => _ = viewModel.RefreshMonitorsAsync());
                RegisterEvent(PathConstants.LightSwitchLightThemeEventName, () => viewModel.ApplyLightSwitchProfile(isLightMode: true));
                RegisterEvent(PathConstants.LightSwitchDarkThemeEventName, () => viewModel.ApplyLightSwitchProfile(isLightMode: false));

                if (!string.IsNullOrEmpty(_pipeName))
                {
                    ProcessNamedPipe(_pipeName);
                }

                bool showOnLaunch = _powerToysRunnerPid <= 0;
                if (showOnLaunch != _toggleOnStartup)
                {
                    flyoutHost.Show();
                }
            }
            catch (OperationCanceledException) when (_shuttingDown)
            {
                // The runner can exit while the XAML host is warming up.
            }
            catch (Exception ex)
            {
                Logger.LogError("PowerDisplay startup failed.", ex);
                Shutdown(1);
            }
        }

        internal void RequestToggleFlyout()
        {
            _dispatcherQueue.TryEnqueue(ToggleFlyout);
        }

        private async Task<WindowEx> InitializeLifetimeWindowAsync()
        {
            // Keep a hidden top-level HWND for hotkeys and display broadcasts even without a tray icon.
            // DesktopFlyouts 4.0.0 also needs WinUI to load XAML before the first Show (upstream #39).
            var content = new Grid();
            var contentLoaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            content.Loaded += OnLoaded;
            var window = new WindowEx();
            _lifetimeWindow = window;
            try
            {
                window.Content = content;
                await contentLoaded.Task.WaitAsync(_lifetime.Token);
                return window;
            }
            finally
            {
                content.Loaded -= OnLoaded;
            }

            void OnLoaded(object sender, RoutedEventArgs args) => contentLoaded.TrySetResult();
        }

        private bool HandleWindowMessage(uint message, nuint wParam, nint lParam)
        {
            if (_shuttingDown)
            {
                return false;
            }

            if (message == WmDisplayChange && !_displayModeRefreshPending)
            {
                // Defer the mode read until the display-setting change that sent the message unwinds.
                _displayModeRefreshPending = _dispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    _displayModeRefreshPending = false;
                    if (!_shuttingDown)
                    {
                        _viewModel?.RefreshDisplayModes();
                    }
                });
            }

            return _hotkeyService?.HandleMessage(message, wParam) == true;
        }

        private void OnViewModelInitializationCompleted(object? sender, EventArgs e)
        {
            if (!_shuttingDown && sender is MainViewModel viewModel)
            {
                StartCliServer(viewModel);
            }
        }

        private void StartCliServer(MainViewModel viewModel)
        {
            if (!_cliServerStarted)
            {
                var handler = new CliRequestHandler(viewModel, _dispatcherQueue);
                new CliPipeServer(handler, new ManagedCliLogger()).Start(_lifetime.Token);
                _cliServerStarted = true;
            }
        }

        private void RegisterEvent(string eventName, Action action)
        {
            NativeEventWaiter.WaitForEventLoop(
                eventName,
                () =>
                {
                    if (!_shuttingDown)
                    {
                        action();
                    }
                },
                _lifetime.Token);
        }

        private void ToggleFlyout()
        {
            if (_shuttingDown)
            {
                return;
            }

            if (_flyoutHost is null)
            {
                _toggleOnStartup = !_toggleOnStartup;
                return;
            }

            try
            {
                _flyoutHost.Toggle();
            }
            catch (Exception ex)
            {
                Logger.LogError("PowerDisplay could not toggle its flyout.", ex);
            }
        }

        private void OnTrayIconClicked(bool dismiss, TrayIconBounds? anchor)
        {
            if (_shuttingDown)
            {
                return;
            }

            try
            {
                if (dismiss)
                {
                    _flyoutHost?.Hide();
                }
                else
                {
                    _flyoutHost?.Show(anchor);
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("PowerDisplay could not handle the tray click.", ex);
            }
        }

        private void RequestShutdown()
        {
            if (!_dispatcherQueue.TryEnqueue(() => Shutdown()))
            {
                Environment.Exit(0);
            }
        }

        private void Shutdown(int exitCode = 0)
        {
            if (_shuttingDown)
            {
                return;
            }

            try
            {
                Dispose();
            }
            catch (Exception ex)
            {
                Logger.LogError("PowerDisplay shutdown failed.", ex);
            }
            finally
            {
                Environment.Exit(exitCode);
            }
        }

        private void ProcessNamedPipe(string pipeName)
        {
            var token = _lifetime.Token;
            void OnMessage(string message) => _dispatcherQueue.TryEnqueue(async () => await OnNamedPipeMessage(message));

            _ = Task.Run(() => NamedPipeProcessor.ProcessNamedPipeAsync(pipeName, TimeSpan.FromSeconds(10), OnMessage, token));
        }

        private async Task OnNamedPipeMessage(string message)
        {
            if (_shuttingDown)
            {
                return;
            }

            var messageParts = message.Split(' ', 2);
            var messageType = messageParts[0];
            if (messageType == Constants.PowerDisplayToggleMessage())
            {
                ToggleFlyout();
            }
            else if (messageType == Constants.PowerDisplayApplyProfileMessage())
            {
                if (messageParts.Length <= 1
                    || !int.TryParse(messageParts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var profileId)
                    || profileId < 1)
                {
                    Logger.LogWarning("[NamedPipe] ApplyProfile message is missing a valid positive profile id");
                    return;
                }

                if (_viewModel is { } viewModel)
                {
                    await viewModel.ApplyProfileByIdAsync(profileId);
                }
            }
            else if (messageType == Constants.PowerDisplayTerminateAppMessage())
            {
                Shutdown();
            }
            else
            {
                Logger.LogWarning($"[NamedPipe] Unknown message type: {messageType}");
            }
        }
    }
}
