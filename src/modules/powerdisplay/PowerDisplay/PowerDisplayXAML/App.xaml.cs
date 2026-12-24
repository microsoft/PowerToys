// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PowerDisplay.Common;
using PowerDisplay.Common.Services;
using PowerDisplay.Helpers;
using PowerDisplay.Services;
using PowerToys.Interop;
using WinUIEx;

namespace PowerDisplay
{
    /// <summary>
    /// PowerDisplay application main class
    /// </summary>
    public sealed partial class App : Application, IDisposable
    {
        private readonly SettingsUtils _settingsUtils = SettingsUtils.Default;
        private readonly DispatcherQueue _dispatcherQueue;
        private readonly int _powerToysRunnerPid;
        private readonly string? _pipeName;

        private WindowEx? _messageWindow;
        private PowerDisplayFlyoutHost? _flyoutHost;
        private TrayIconService? _trayIconService;
        private List<Action>? _deferredStartupEvents = [];
        private bool _pendingStartupToggle;
        private bool _isExiting;
        private bool _disposed;

        public App(int runnerPid, string? pipeName)
        {
            Logger.LogInfo($"App constructor: Starting with runnerPid={runnerPid}, pipeName={pipeName ?? "null"}");
            _powerToysRunnerPid = runnerPid;
            _pipeName = pipeName;
            _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

            Logger.LogTrace("App constructor: Calling InitializeComponent");
            this.InitializeComponent();

            // Ensure types used in XAML are preserved for AOT compilation
            TypePreservation.PreserveTypes();

            // Note: Logger is already initialized in Program.cs before App constructor
            Logger.LogTrace("App constructor: InitializeComponent completed");

            // Initialize PowerToys telemetry
            try
            {
                PowerToysTelemetry.Log.WriteEvent(new Telemetry.Events.PowerDisplayStartEvent());
                Logger.LogTrace("App constructor: Telemetry event sent");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"App constructor: Telemetry failed: {ex.Message}");
            }

            // Initialize language settings
            string appLanguage = LanguageHelper.LoadLanguage();
            if (!string.IsNullOrEmpty(appLanguage))
            {
                Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = appLanguage;
                Logger.LogTrace($"App constructor: Language set to {appLanguage}");
            }

            // Handle unhandled exceptions
            this.UnhandledException += OnUnhandledException;
            Logger.LogInfo("App constructor: Completed");
        }

        /// <summary>
        /// Handle unhandled exceptions
        /// </summary>
        private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            Logger.LogError("Unhandled exception", e.Exception);
        }

        /// <summary>
        /// Called when the application is launched
        /// </summary>
        /// <param name="args">Launch arguments</param>
        protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            Logger.LogInfo("OnLaunched: Application launching");

            if (_messageWindow is not null || _disposed)
            {
                return;
            }

            // Phase 0: must run before any DDC/CI initialization.
            try
            {
                if (CrashRecovery.CreateDefault().DetectOrphanAndDisable())
                {
                    Logger.LogWarning("Phase 0: orphan discovery.lock detected; auto-disable sequence executed; exiting");
                    Environment.Exit(0);
                }
            }
            catch (Exception phaseZeroEx)
            {
                Logger.LogError($"Phase 0: auto-disable sequence failed: {phaseZeroEx}");
                Environment.Exit(1);
            }

            try
            {
                // Single instance is already ensured by AppInstance.FindOrRegisterForKey() in Program.cs.
                // Register termination paths immediately so shutdown works even while WinUI finishes initializing.
                RegisterEvent(Constants.TerminatePowerDisplayEvent(), Shutdown, "Terminate");

                if (_powerToysRunnerPid > 0)
                {
                    Logger.LogInfo($"OnLaunched: PowerDisplay started from PowerToys Runner. Runner pid={_powerToysRunnerPid}");

                    RunnerHelper.WaitForPowerToysRunner(_powerToysRunnerPid, () =>
                    {
                        Logger.LogInfo("OnLaunched: PowerToys Runner exited. Exiting PowerDisplay");
                        Environment.Exit(0);
                    });
                }
                else
                {
                    Logger.LogInfo("OnLaunched: PowerDisplay started in standalone mode (no runner PID)");
                }

                // Connect to the Runner's Named Pipe immediately (before WinUI bootstrap and flyout
                // host initialization) because PowerToys Runner only waits 15 seconds for the pipe
                // connection before terminating PowerDisplay. UI/ViewModel commands that arrive
                // before startup completes are deferred until the flyout host is ready.
                if (!string.IsNullOrEmpty(_pipeName))
                {
                    Logger.LogInfo($"OnLaunched: Starting Named Pipe processing for pipe: {_pipeName}");
                    ProcessNamedPipe(_pipeName);
                }
                else
                {
                    Logger.LogInfo("OnLaunched: No pipe name provided, skipping Named Pipe setup");
                }

                // Keep a hidden message window alive to initialize WinUI default styles for the
                // DesktopFlyout XAML island and to host WM_HOTKEY and WM_DISPLAYCHANGE messages.
                var bootstrapContent = new Grid();
                var contentLoaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bootstrapContent.Loaded += OnBootstrapContentLoaded;
                _messageWindow = new WindowEx
                {
                    Content = bootstrapContent,
                };
                _messageWindow.AppWindow.IsShownInSwitchers = false;

                await contentLoaded.Task;

                void OnBootstrapContentLoaded(object sender, RoutedEventArgs e)
                {
                    bootstrapContent.Loaded -= OnBootstrapContentLoaded;
                    contentLoaded.TrySetResult();
                }

                if (_disposed)
                {
                    return;
                }

                // Register Windows Events before creating the flyout host and tray icon so every
                // named event handle is open before any initial settings.json read (shortcut,
                // tray icon, and flyout UI settings). Callbacks marshal to this UI thread and
                // defer until both the host and tray icon are initialized.
                // Note: PowerDisplay.exe should NOT listen to RefreshMonitorsEvent
                // That event is sent BY PowerDisplay TO Settings UI for one-way notification
                Logger.LogInfo("OnLaunched: Registering Windows Events for IPC...");
                RegisterEvent(
                    Constants.TogglePowerDisplayEvent(),
                    () => HandleToggleRequest("ToggleEvent"),
                    "Toggle");
                RegisterHostEvent(
                    Constants.SettingsUpdatedPowerDisplayEvent(),
                    host =>
                    {
                        host.ViewModel.ApplySettingsFromUI();

                        // Refresh tray icon based on updated settings
                        _trayIconService?.SetupTrayIcon();
                    },
                    "SettingsUpdated");
                RegisterHostEvent(
                    Constants.HotkeyUpdatedPowerDisplayEvent(),
                    host => host.ReloadHotkeySettings(),
                    "HotkeyUpdated");
                RegisterViewModelEvent(
                    Constants.PowerDisplaySendSettingsTelemetryEvent(),
                    vm => vm.SendSettingsTelemetry(),
                    "SendSettingsTelemetry");
                RegisterViewModelEvent(
                    Constants.RescanPowerDisplayMonitorsEvent(),
                    vm => _ = vm.RefreshMonitorsAsync(),
                    "RescanMonitors");

                // LightSwitch integration - apply profiles when theme changes
                RegisterViewModelEvent(PathConstants.LightSwitchLightThemeEventName, vm => vm.ApplyLightSwitchProfile(isLightMode: true), "LightSwitch-Light");
                RegisterViewModelEvent(PathConstants.LightSwitchDarkThemeEventName, vm => vm.ApplyLightSwitchProfile(isLightMode: false), "LightSwitch-Dark");
                Logger.LogInfo("OnLaunched: All Windows Events registered");

                Logger.LogInfo("OnLaunched: Creating PowerDisplayFlyoutHost");
                _flyoutHost = new PowerDisplayFlyoutHost(_messageWindow, _settingsUtils);
                Logger.LogInfo("OnLaunched: PowerDisplayFlyoutHost created");

                // Initialize tray icon service
                Logger.LogTrace("OnLaunched: Initializing TrayIconService");
                _trayIconService = new TrayIconService(
                    _settingsUtils,
                    _flyoutHost.HandleTrayLeftButtonDown,
                    () => _flyoutHost.ToggleFlyout(PowerDisplayFlyoutState.TriggerSource.TrayIcon),
                    Shutdown,
                    OpenSettings);
                _flyoutHost.SetTrayIconProviders(
                    _trayIconService.TryGetTrayIconBounds,
                    _trayIconService.TryGetActiveTrayPressBounds);
                _trayIconService.MouseWheelScrolled +=
                    notches => _flyoutHost.ViewModel.AdjustBrightnessFromTrayWheel(notches);
                _trayIconService.CanProcessMouseWheel =
                    () => _flyoutHost.ViewModel.CanAdjustBrightnessFromTrayWheel;
                _trayIconService.SetupTrayIcon();
                Logger.LogTrace("OnLaunched: TrayIconService initialized");

                CompleteStartup(isStandaloneMode: _powerToysRunnerPid <= 0);

                Logger.LogInfo("OnLaunched: Application launch completed");
            }
            catch (Exception ex)
            {
                Logger.LogError($"OnLaunched: PowerDisplay startup failed: {ex.Message}\n{ex.StackTrace}");
            }
        }

        /// <summary>
        /// Toggles the flyout from an external activation source (e.g., single-instance redirect).
        /// Safe to call from any thread.
        /// </summary>
        public void RequestExternalToggle()
        {
            if (_disposed)
            {
                return;
            }

            _dispatcherQueue.TryEnqueue(() => HandleToggleRequest("RedirectActivation"));
        }

        private void HandleToggleRequest(string source)
        {
            if (_disposed)
            {
                return;
            }

            if (_deferredStartupEvents is not null)
            {
                _pendingStartupToggle = !_pendingStartupToggle;
                Logger.LogTrace($"HandleToggleRequest ({source}): Startup not complete yet, pendingStartupToggle={_pendingStartupToggle}");
                return;
            }

            if (_flyoutHost is PowerDisplayFlyoutHost host)
            {
                Logger.LogTrace($"HandleToggleRequest ({source}): Toggling flyout");
                host.ToggleFlyout(PowerDisplayFlyoutState.TriggerSource.CursorWorkArea);
            }
            else
            {
                Logger.LogError($"HandleToggleRequest ({source}): _flyoutHost is null");
            }
        }

        /// <summary>
        /// Register a simple event handler (no flyout host access needed)
        /// </summary>
        private void RegisterEvent(string eventName, Action action, string logName)
        {
            Logger.LogTrace($"RegisterEvent: Setting up event listener for '{logName}' on event '{eventName}'");
            NativeEventWaiter.WaitForEventLoop(
                eventName,
                () =>
                {
                    Logger.LogInfo($"[EVENT] {logName} event received from event '{eventName}'");
                    try
                    {
                        action();
                        Logger.LogTrace($"[EVENT] {logName} action completed");
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError($"[EVENT] {logName} action failed: {ex.Message}");
                    }
                },
                CancellationToken.None);
        }

        private void CompleteStartup(bool isStandaloneMode)
        {
            if (_disposed || _flyoutHost is null)
            {
                _deferredStartupEvents = null;
                _pendingStartupToggle = false;
                return;
            }

            while (_deferredStartupEvents is { Count: > 0 })
            {
                var batch = _deferredStartupEvents;
                _deferredStartupEvents = [];

                foreach (var deferredEvent in batch)
                {
                    if (_disposed)
                    {
                        _deferredStartupEvents = null;
                        _pendingStartupToggle = false;
                        return;
                    }

                    deferredEvent();
                }
            }

            bool shouldShowInitially = isStandaloneMode ^ _pendingStartupToggle;
            Logger.LogInfo($"OnLaunched: isStandaloneMode={isStandaloneMode}, pendingStartupToggle={_pendingStartupToggle}, shouldShowInitially={shouldShowInitially}");
            _pendingStartupToggle = false;
            _deferredStartupEvents = null;

            if (shouldShowInitially)
            {
                _flyoutHost.ShowFlyout(PowerDisplayFlyoutState.TriggerSource.CursorWorkArea);
            }
            else
            {
                // PowerToys mode (or even number of toggles during startup) - flyout remains closed until toggled.
                // Background monitor discovery runs automatically via MainViewModel.
                Logger.LogInfo("OnLaunched: Flyout host created and hidden, waiting for show/toggle event");
            }
        }

        /// <summary>
        /// Register an event handler that operates on PowerDisplayFlyoutHost directly.
        /// NativeEventWaiter already marshals to the UI thread.
        /// </summary>
        private void RegisterHostEvent(string eventName, Action<PowerDisplayFlyoutHost> action, string logName)
        {
            Logger.LogTrace($"RegisterHostEvent: Setting up host event listener for '{logName}' on event '{eventName}'");
            NativeEventWaiter.WaitForEventLoop(
                eventName,
                () =>
                {
                    if (_deferredStartupEvents is not null)
                    {
                        Logger.LogTrace($"[EVENT] {logName}: Deferring host event until startup completes");
                        _deferredStartupEvents.Add(() => InvokeHostEvent(action, logName, eventName));
                        return;
                    }

                    InvokeHostEvent(action, logName, eventName);
                },
                CancellationToken.None);
        }

        private void InvokeHostEvent(Action<PowerDisplayFlyoutHost> action, string logName, string eventName)
        {
            Logger.LogInfo($"[EVENT] {logName} host event received from event '{eventName}'");
            if (_flyoutHost is PowerDisplayFlyoutHost host)
            {
                try
                {
                    action(host);
                    Logger.LogTrace($"[EVENT] {logName}: Host action completed");
                }
                catch (Exception ex)
                {
                    Logger.LogError($"[EVENT] {logName}: Host action failed: {ex.Message}");
                }
            }
            else
            {
                Logger.LogError($"[EVENT] {logName}: _flyoutHost is null");
            }
        }

        /// <summary>
        /// Register an event handler that operates on ViewModel on the UI thread.
        /// Used for Settings UI IPC events that need ViewModel access.
        /// </summary>
        private void RegisterViewModelEvent(string eventName, Action<ViewModels.MainViewModel> action, string logName)
        {
            NativeEventWaiter.WaitForEventLoop(
                eventName,
                () =>
                {
                    if (_deferredStartupEvents is not null)
                    {
                        Logger.LogTrace($"[EVENT] {logName}: Deferring ViewModel event until startup completes");
                        _deferredStartupEvents.Add(() => InvokeViewModelEvent(action, logName));
                        return;
                    }

                    InvokeViewModelEvent(action, logName);
                },
                CancellationToken.None);
        }

        private void InvokeViewModelEvent(Action<ViewModels.MainViewModel> action, string logName)
        {
            Logger.LogInfo($"[EVENT] {logName} event received");
            if (_flyoutHost is PowerDisplayFlyoutHost host)
            {
                action(host.ViewModel);
            }
        }

        /// <summary>
        /// Open PowerDisplay settings in PowerToys Settings UI
        /// </summary>
        private void OpenSettings()
        {
            // mainExecutableIsOnTheParentFolder = true because PowerDisplay is a WinUI 3 app
            // deployed in a subfolder (WinUI3Apps\) while PowerToys.exe is in the parent folder
            SettingsDeepLink.OpenSettings(true);
        }

        /// <summary>
        /// Refresh tray icon based on current settings
        /// </summary>
        public void RefreshTrayIcon()
        {
            _trayIconService?.SetupTrayIcon();
        }

        /// <summary>
        /// Check if running standalone (not launched from PowerToys Runner)
        /// </summary>
        public bool IsRunningDetachedFromPowerToys()
        {
            return _powerToysRunnerPid == -1;
        }

        /// <summary>
        /// Shutdown application (Awake pattern - simple and clean)
        /// </summary>
        public void Shutdown()
        {
            if (_isExiting)
            {
                return;
            }

            _isExiting = true;
            Logger.LogInfo("PowerDisplay shutting down");
            Dispose();
            Environment.Exit(0);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _deferredStartupEvents = null;
            _pendingStartupToggle = false;
            _trayIconService?.Destroy();
            _trayIconService = null;
            _flyoutHost?.Dispose();
            _flyoutHost = null;
            _messageWindow?.Close();
            _messageWindow = null;
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Connect to Named Pipe and process messages from module DLL
        /// </summary>
        private void ProcessNamedPipe(string pipeName)
        {
            void OnMessage(string message) => _dispatcherQueue.TryEnqueue(async () =>
            {
                if (!_disposed)
                {
                    await OnNamedPipeMessage(message);
                }
            });

            Task.Run(async () => await NamedPipeProcessor.ProcessNamedPipeAsync(
                pipeName,
                connectTimeout: TimeSpan.FromSeconds(10),
                OnMessage,
                CancellationToken.None));
        }

        /// <summary>
        /// Handle messages received from the module DLL via Named Pipe
        /// </summary>
        private async Task OnNamedPipeMessage(string message)
        {
            var messageParts = message.Split(' ', 2);
            var messageType = messageParts[0];

            Logger.LogInfo($"[NamedPipe] Processing message type: {messageType}");

            if (messageType == Constants.PowerDisplayToggleMessage())
            {
                HandleToggleRequest("NamedPipe");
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

                if (_deferredStartupEvents is not null)
                {
                    Logger.LogTrace($"[NamedPipe] Deferring ApplyProfile id={profileId} until startup completes");
                    _deferredStartupEvents.Add(() => _ = ApplyProfileFromNamedPipeAsync(profileId));
                    return;
                }

                await ApplyProfileFromNamedPipeAsync(profileId);
            }
            else if (messageType == Constants.PowerDisplayTerminateAppMessage())
            {
                // Terminate the application
                Logger.LogInfo("[NamedPipe] Received terminate message");
                Shutdown();
            }
            else
            {
                Logger.LogWarning($"[NamedPipe] Unknown message type: {messageType}");
            }
        }

        private async Task ApplyProfileFromNamedPipeAsync(int profileId)
        {
            if (_disposed || _flyoutHost is not PowerDisplayFlyoutHost host)
            {
                return;
            }

            Logger.LogInfo($"[NamedPipe] Applying profile id: {profileId}");
            await host.ViewModel.ApplyProfileByIdAsync(profileId);
        }
    }
}
