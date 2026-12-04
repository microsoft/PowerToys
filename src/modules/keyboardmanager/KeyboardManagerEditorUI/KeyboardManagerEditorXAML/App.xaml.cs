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
        private DispatcherQueue? _dispatcherQueue;
        private volatile bool _shutdownRequested;
        private bool _shuttingDown;
        private int _disposed;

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

        internal void AttachLifecycle(
            ref EventWaitHandle? activationEvent,
            ref EventWaitHandle? shutdownEvent,
            ref ETWTrace? etwTrace,
            DispatcherQueue dispatcherQueue,
            int parentPid)
        {
            _dispatcherQueue = dispatcherQueue;
            _activationEvent = activationEvent;
            activationEvent = null;
            _shutdownEvent = shutdownEvent;
            shutdownEvent = null;
            _etwTrace = etwTrace;
            etwTrace = null;

            if (_shutdownEvent is not null)
            {
                _shutdownWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                    _shutdownEvent,
                    (_, _) => RequestShutdown(),
                    null,
                    Timeout.Infinite,
                    executeOnlyOnce: true);
            }

            if (_activationEvent is not null)
            {
                _activationWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                    _activationEvent,
                    (_, _) => dispatcherQueue.TryEnqueue(ActivateWindowOnUiThread),
                    null,
                    Timeout.Infinite,
                    executeOnlyOnce: false);
            }

            if (parentPid > 0)
            {
                Logger.LogInfo($"KeyboardManagerEditorUI started from PowerToys Runner (pid={parentPid}).");
                if (!RunnerHelper.TryWaitForProcessExit(parentPid, () =>
                {
                    Logger.LogInfo("PowerToys Runner exited. Exiting KeyboardManagerEditorUI.");
                    RequestShutdown();
                }))
                {
                    Logger.LogInfo("PowerToys Runner already exited. Exiting KeyboardManagerEditorUI.");
                    RequestShutdown();
                }
            }
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            if (IsShutdownPending())
            {
                Shutdown();
                return;
            }

            Logger.LogInfo("keyboard-manager WinUI3 editor is creating its main window");

            MainWindow = new MainWindow();

            if (IsShutdownPending())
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
            if (!IsShutdownPending() && window is not null)
            {
                window.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    if (!IsShutdownPending() && MainWindow is not null)
                    {
                        (MainWindow.Content as FrameworkElement)?.UpdateLayout();
                    }
                });
            }

            Logger.LogInfo("keyboard-manager WinUI3 editor window is launched");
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
            Program.BeginProcessClosing();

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
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            Program.BeginProcessClosing();

            try
            {
                // Synchronously release the threadpool wait registration and immediately close the named
                // activation event so a quick relaunch during WinUI/ETW teardown does not signal a dying process.
                UnregisterWaitHandle(ref _activationWaitHandle);
                _activationEvent?.Dispose();
                _activationEvent = null;
                Program.MarkActivationEventReleased();
            }
            finally
            {
                try
                {
                    UnregisterWaitHandle(ref _shutdownWaitHandle);

                    // Close only this process's handle to the Runner-owned shutdown event; never Set() it.
                    _shutdownEvent?.Dispose();
                    _shutdownEvent = null;
                }
                finally
                {
                    ETWTrace? etwTrace = _etwTrace;
                    _etwTrace = null;
                    if (etwTrace is not null)
                    {
                        try
                        {
                            etwTrace.Dispose();
                        }
                        catch (Exception ex)
                        {
                            Logger.LogWarning($"Failed to flush local Keyboard Manager editor telemetry trace: {ex.Message}");
                        }
                    }
                }
            }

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

        private bool IsShutdownPending()
        {
            if (_shutdownRequested)
            {
                return true;
            }

            try
            {
                return _shutdownEvent?.WaitOne(0) == true;
            }
            catch (ObjectDisposedException)
            {
                return true;
            }
        }

        private void RequestShutdown()
        {
            _shutdownRequested = true;
            _dispatcherQueue?.TryEnqueue(Shutdown);
        }

        private void ActivateWindowOnUiThread()
        {
            if (IsShutdownPending() || Volatile.Read(ref _disposed) != 0 || MainWindow is null)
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
                Dispose();
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to clean up lifecycle resources on unhandled exception: {ex.Message}");
            }
        }
    }
}
