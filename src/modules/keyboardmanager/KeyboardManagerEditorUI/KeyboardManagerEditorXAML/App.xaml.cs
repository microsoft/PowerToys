// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using KeyboardManagerEditorUI.Telemetry;
using ManagedCommon;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace KeyboardManagerEditorUI
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application, IDisposable
    {
        private EventWaitHandle? _activationEvent;
        private RegisteredWaitHandle? _activationWaitHandle;
        private RegisteredWaitHandle? _shutdownWaitHandle;
        private EventWaitHandle? _shutdownEvent;
        private ETWTrace? _etwTrace;
        private volatile bool _shutdownRequested;
        private bool _shuttingDown;
        private bool _isDisposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="App"/> class.
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            string appLanguage = LanguageHelper.LoadLanguage();
            if (!string.IsNullOrEmpty(appLanguage))
            {
                Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = appLanguage;
            }

            this.InitializeComponent();

            UnhandledException += App_UnhandledException;
        }

        internal static MainWindow MainWindow { get; private set; } = null!;

        internal void RegisterLifecycleEvents(
            EventWaitHandle? activationEvent,
            EventWaitHandle? shutdownEvent,
            ETWTrace? etwTrace,
            DispatcherQueue dispatcherQueue)
        {
            _activationEvent = activationEvent;
            _shutdownEvent = shutdownEvent;
            _etwTrace = etwTrace;

            if (shutdownEvent is not null)
            {
                _shutdownWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                    shutdownEvent,
                    (_, _) => RequestShutdown(dispatcherQueue),
                    null,
                    Timeout.Infinite,
                    executeOnlyOnce: true);
            }

            if (activationEvent is not null)
            {
                _activationWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                    activationEvent,
                    (_, _) => dispatcherQueue.TryEnqueue(ActivateWindowOnUiThread),
                    null,
                    Timeout.Infinite,
                    executeOnlyOnce: false);
            }
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            if (_shutdownRequested || _shuttingDown || _shutdownEvent?.WaitOne(0) == true)
            {
                Shutdown();
                return;
            }

            Logger.LogInfo("keyboard-manager WinUI3 editor is creating its main window");

            MainWindow = new MainWindow();

            if (_shutdownRequested || _shuttingDown || _shutdownEvent?.WaitOne(0) == true)
            {
                Shutdown();
                return;
            }

            try
            {
                MainWindow.RestoreAndBringToFront();
            }
            catch (COMException ex)
            {
                Logger.LogWarning($"Failed to activate Keyboard Manager editor window on launch: {ex.Message}");
            }

            MainWindow? window = MainWindow;
            if (!_shuttingDown && window is not null)
            {
                window.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    if (!_shuttingDown && MainWindow is not null)
                    {
                        (MainWindow.Content as FrameworkElement)?.UpdateLayout();
                    }
                });
            }

            Logger.LogInfo("keyboard-manager WinUI3 editor window is launched");
        }

        internal void RequestShutdown(DispatcherQueue dispatcherQueue)
        {
            _shutdownRequested = true;
            dispatcherQueue.TryEnqueue(Shutdown);
        }

        internal void OnMainWindowClosed()
        {
            MainWindow = null!;
            Shutdown();
        }

        internal void Shutdown()
        {
            if (_shuttingDown)
            {
                return;
            }

            _shuttingDown = true;
            _shutdownRequested = true;
            MainWindow? window = MainWindow;
            MainWindow = null!;

            try
            {
                window?.Close();
            }
            catch (COMException ex)
            {
                Logger.LogWarning($"Failed to close Keyboard Manager editor window during shutdown: {ex.Message}");
            }
            finally
            {
                try
                {
                    Dispose();
                }
                finally
                {
                    Exit();
                }
            }
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;

            // Synchronously release the threadpool wait registration and immediately close the named
            // activation event so a quick relaunch during WinUI/ETW teardown does not signal a dying process.
            UnregisterWaitHandle(ref _activationWaitHandle);
            _activationEvent?.Dispose();
            _activationEvent = null;

            UnregisterWaitHandle(ref _shutdownWaitHandle);
            _shutdownEvent = null;

            GC.SuppressFinalize(this);
        }

        private static void UnregisterWaitHandle(ref RegisteredWaitHandle? waitHandle)
        {
            RegisteredWaitHandle? handle = waitHandle;
            waitHandle = null;
            if (handle is null)
            {
                return;
            }

            using var unregistered = new ManualResetEvent(false);
            if (handle.Unregister(unregistered))
            {
                unregistered.WaitOne(TimeSpan.FromMilliseconds(500));
            }
        }

        private void ActivateWindowOnUiThread()
        {
            if (_shuttingDown || _isDisposed || MainWindow is null)
            {
                return;
            }

            try
            {
                MainWindow.RestoreAndBringToFront();
            }
            catch (COMException ex)
            {
                Logger.LogWarning($"Failed to foreground Keyboard Manager editor window: {ex.Message}");
            }
        }

        /// <summary>
        /// Log the unhandled exception for the editor.
        /// </summary>
        private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            Logger.LogError("Unhandled exception", e.Exception);
            KeyboardManagerTelemetryHelper.TryWriteEvent(new KeyboardManagerErrorEvent("App.UnhandledException", e.Exception));

            try
            {
                _etwTrace?.Dispose();
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to flush local telemetry trace on unhandled exception: {ex.Message}");
            }
        }
    }
}
