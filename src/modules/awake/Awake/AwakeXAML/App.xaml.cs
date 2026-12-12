// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading.Tasks;
using Awake.Core;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Awake
{
    /// <summary>
    /// WinUI application host for Awake. Owns the tray icon service and the flyout window, which is
    /// created on first use so an idle Awake doesn't pay for a XAML window it may never show.
    /// </summary>
    public partial class AwakeApp : Application, IDisposable
    {
        private readonly bool _startedFromPowerToys;

        private DispatcherQueue? _dispatcherQueue;
        private MainWindow? _mainWindow;
        private TrayIconService? _trayIconService;
        private volatile bool _shuttingDown;
        private bool _disposed;

        public static new AwakeApp? Current { get; private set; }

        public MainWindow? MainWindow => _mainWindow;

        /// <summary>
        /// Gets a value indicating whether Awake was launched by PowerToys (or bound to another
        /// process). The flyout only offers Exit when this is false.
        /// </summary>
        public bool StartedFromPowerToys => _startedFromPowerToys;

        public AwakeApp(bool startedFromPowerToys)
        {
            _startedFromPowerToys = startedFromPowerToys;
            Current = this;

            this.InitializeComponent();
            this.UnhandledException += OnUnhandledException;

            // Use the PowerToys UI language for the flyout's x:Uid resources (Program already applies
            // it to the .NET UI culture used by the tray tooltip).
            try
            {
                string appLanguage = LanguageHelper.LoadLanguage();
                if (!string.IsNullOrEmpty(appLanguage))
                {
                    Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = appLanguage;
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"AwakeApp: failed to apply the PowerToys language: {ex.Message}");
            }
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            try
            {
                _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

                Logger.LogInfo("AwakeApp.OnLaunched: creating TrayIconService");
                _trayIconService = new TrayIconService(toggleWindow: ToggleFlyout);
                _trayIconService.SetupTrayIcon(Constants.FullAppName, TrayIconService.DefaultIcon);

                // Apply the current Awake mode (this also updates the tray icon to match).
                Manager.SetModeShellIcon(forceAdd: true);

                // Nothing else happens until the tray icon is clicked; let startup pages go.
                MemoryTrimmer.Schedule(TimeSpan.FromSeconds(3));
            }
            catch (Exception ex)
            {
                Logger.LogError($"AwakeApp.OnLaunched failed: {ex}");
            }
        }

        public void UpdateTrayIcon(System.Drawing.Icon icon, string tooltip)
        {
            if (_shuttingDown)
            {
                return;
            }

            // Manager updates the icon from timer and settings-watcher threads; the tray window
            // belongs to the UI thread.
            if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
            {
                _trayIconService?.UpdateIcon(icon, tooltip);
            }
            else
            {
                _dispatcherQueue.TryEnqueue(() => _trayIconService?.UpdateIcon(icon, tooltip));
            }
        }

        /// <summary>
        /// Sets the shortcut that opens the flyout (empty removes it). May be called from any thread.
        /// </summary>
        public void SetActivationShortcut(HotkeySettings? shortcut)
        {
            if (_shuttingDown)
            {
                return;
            }

            // Settings changes arrive on the file watcher's thread; the hotkey belongs to the tray
            // window on the UI thread.
            if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
            {
                _trayIconService?.SetActivationShortcut(shortcut);
            }
            else
            {
                _dispatcherQueue.TryEnqueue(() => _trayIconService?.SetActivationShortcut(shortcut));
            }
        }

        /// <summary>
        /// Returns true while the Awake tray icon is being clicked.
        /// </summary>
        internal bool IsTrayIconBeingClicked() => _trayIconService?.IsIconBeingClicked() ?? false;

        /// <summary>
        /// Exits a standalone Awake instance from the flyout. Ignored when PowerToys owns the process.
        /// </summary>
        internal void RequestExit()
        {
            if (_startedFromPowerToys)
            {
                return;
            }

            Logger.LogInfo("Exit requested from the Awake flyout.");
            Manager.CompleteExit(Environment.ExitCode);
        }

        /// <summary>
        /// Removes the tray icon before the process exits. Called from whichever thread ends Awake
        /// (exit event, runner exit, timer completion, console close, or the flyout).
        /// </summary>
        public void Shutdown()
        {
            Logger.LogInfo("AwakeApp.Shutdown");

            // Stop icon updates first so a queued update can't re-add the icon after it's removed.
            _shuttingDown = true;

            TrayIconService? trayIconService = _trayIconService;
            if (trayIconService is null)
            {
                return;
            }

            if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
            {
                trayIconService.Dispose();
                return;
            }

            // The tray window belongs to the UI thread; destroy it there, but don't let a busy or
            // stuck UI thread keep a ghost icon in the notification area.
            // A TaskCompletionSource rather than an event: the queued callback may still run after the
            // wait times out, and must not touch a disposed object then.
            var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool queued = _dispatcherQueue.TryEnqueue(() =>
            {
                trayIconService.Dispose();
                disposed.TrySetResult();
            });

            if (!queued || !disposed.Task.Wait(TimeSpan.FromSeconds(1)))
            {
                trayIconService.RemoveIcon();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _mainWindow?.Dispose();
            _mainWindow = null;
            _trayIconService?.Dispose();
            _trayIconService = null;
            GC.SuppressFinalize(this);
        }

        private void ToggleFlyout()
        {
            try
            {
                if (_mainWindow is null)
                {
                    Logger.LogInfo("AwakeApp: creating the flyout window on first use");
                    _mainWindow = new MainWindow();
                }

                _mainWindow.ToggleWindow();
            }
            catch (Exception ex)
            {
                Logger.LogError($"AwakeApp: failed to toggle the flyout: {ex}");
            }
        }

        private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            Logger.LogError($"AwakeApp unhandled exception: {e.Exception}");
        }
    }
}
