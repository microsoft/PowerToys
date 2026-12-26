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
using Microsoft.UI.Xaml.Controls;

namespace Awake
{
    /// <summary>
    /// WinUI application host for Awake. Owns the tray icon service and the flyout, which is created
    /// on first use so an idle Awake doesn't pay for XAML it may never show.
    /// </summary>
    public partial class AwakeApp : Application, IDisposable
    {
        private readonly bool _startedFromPowerToys;

        private DispatcherQueue? _dispatcherQueue;
        private AwakeFlyoutHost? _flyoutHost;
        private bool _creatingFlyout;
        private Window? _xamlWindow;
        private TrayIconService? _trayIconService;
        private volatile bool _shuttingDown;
        private bool _disposed;

        public static new AwakeApp? Current { get; private set; }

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
        /// Returns where the Awake tray icon is on screen (physical pixels), or null when unknown.
        /// </summary>
        internal System.Drawing.Rectangle? GetTrayIconBounds() => _trayIconService?.GetIconBounds();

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
        /// Closes the flyout and removes the tray icon before the process exits. Called from whichever
        /// thread ends Awake (exit event, runner exit, timer completion, console close, or the flyout).
        /// </summary>
        public void Shutdown()
        {
            Logger.LogInfo("AwakeApp.Shutdown");

            // Stop icon updates first so a queued update can't re-add the icon after it's removed.
            _shuttingDown = true;

            TrayIconService? trayIconService = _trayIconService;
            AwakeFlyoutHost? flyoutHost = _flyoutHost;
            if (trayIconService is null && flyoutHost is null)
            {
                return;
            }

            if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
            {
                Release();
                return;
            }

            // The tray window and the flyout belong to the UI thread; release them there, but don't
            // let a busy or stuck UI thread keep a ghost icon in the notification area.
            // A TaskCompletionSource rather than an event: the queued callback may still run after the
            // wait times out, and must not touch a disposed object then.
            var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool queued = _dispatcherQueue.TryEnqueue(() =>
            {
                Release();
                disposed.TrySetResult();
            });

            if (!queued || !disposed.Task.Wait(TimeSpan.FromSeconds(1)))
            {
                trayIconService?.RemoveIcon();
            }

            void Release()
            {
                // An open flyout keeps an auto-hide taskbar shown; disposing it gives the taskbar back.
                try
                {
                    flyoutHost?.Dispose();
                }
                catch (Exception ex)
                {
                    Logger.LogWarning($"AwakeApp.Shutdown: failed to close the flyout: {ex.Message}");
                }

                trayIconService?.Dispose();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _flyoutHost?.Dispose();
            _flyoutHost = null;
            _xamlWindow?.Close();
            _xamlWindow = null;
            _trayIconService?.Dispose();
            _trayIconService = null;
            GC.SuppressFinalize(this);
        }

        private async void ToggleFlyout()
        {
            if (_shuttingDown || _disposed)
            {
                return;
            }

            try
            {
                if (_flyoutHost is null)
                {
                    // Ignore clicks while the flyout is still being created; the first one opens it.
                    if (_creatingFlyout)
                    {
                        return;
                    }

                    _creatingFlyout = true;
                    try
                    {
                        await CreateFlyoutAsync();
                    }
                    finally
                    {
                        _creatingFlyout = false;
                    }
                }

                _flyoutHost?.Toggle();
            }
            catch (Exception ex)
            {
                Logger.LogError($"AwakeApp: failed to toggle the flyout: {ex}");
            }
        }

        private async Task CreateFlyoutAsync()
        {
            Logger.LogInfo("AwakeApp: creating the flyout on first use");

            // The flyout applies its template as soon as it creates its host, which fails until
            // WinUI has loaded its default styles. Like Quick Access, first load XAML content in a
            // window that is never shown. It stays until Awake exits: closing the last window
            // can shut down the UI thread's dispatcher (DispatcherShutdownMode.OnLastWindowClose).
            // A retry after a failed attempt reuses it.
            if (_xamlWindow is null)
            {
                var content = new Grid();
                var contentLoaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                content.Loaded += OnContentLoaded;
                _xamlWindow = new Window { Content = content };
                await contentLoaded.Task;

                void OnContentLoaded(object sender, RoutedEventArgs e)
                {
                    content.Loaded -= OnContentLoaded;
                    contentLoaded.TrySetResult();
                }
            }

            if (!_shuttingDown && !_disposed)
            {
                _flyoutHost = new AwakeFlyoutHost();
            }
        }

        private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            Logger.LogError($"AwakeApp unhandled exception: {e.Exception}");
        }
    }
}
