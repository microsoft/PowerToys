// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Settings;
using KeyboardManagerEditorUI.Telemetry;
using ManagedCommon;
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
        private DispatcherQueue? _dispatcherQueue;
        private int _shutdownRequested;
        private int _shutdownExecuted;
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

        internal void RegisterLifecycleEvents(
            EventWaitHandle? activationEvent,
            EventWaitHandle? shutdownEvent,
            DispatcherQueue dispatcherQueue)
        {
            _dispatcherQueue = dispatcherQueue;
            _activationEvent = activationEvent;

            if (shutdownEvent is not null)
            {
                _shutdownWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                    shutdownEvent,
                    (_, _) => RequestShutdown(dispatcherQueue),
                    null,
                    Timeout.Infinite,
                    executeOnlyOnce: true);
            }
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            if (Volatile.Read(ref _shutdownRequested) != 0)
            {
                ShutdownOnUiThread();
                return;
            }

            _dispatcherQueue ??= DispatcherQueue.GetForCurrentThread();

            SettingsManager.CorrelateServiceAndEditorMappings();

            Logger.LogInfo("keyboard-manager WinUI3 editor is creating its main window");

            MainWindow = new MainWindow();

            if (_activationEvent is not null &&
                Volatile.Read(ref _shutdownRequested) == 0 &&
                Volatile.Read(ref _disposed) == 0)
            {
                _activationWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                    _activationEvent,
                    OnActivationSignaled,
                    null,
                    Timeout.Infinite,
                    executeOnlyOnce: false);
            }

            MainWindow.DispatcherQueue.TryEnqueue(() =>
            {
                MainWindow? window = MainWindow;
                if (Volatile.Read(ref _shutdownRequested) != 0 || window is null)
                {
                    return;
                }

                try
                {
                    window.RestoreAndBringToFront();
                }
                catch (COMException)
                {
                }

                window.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    MainWindow? currentWindow = MainWindow;
                    if (Volatile.Read(ref _shutdownRequested) == 0 && currentWindow is not null)
                    {
                        (currentWindow.Content as FrameworkElement)?.UpdateLayout();
                    }
                });
            });

            Logger.LogInfo("keyboard-manager WinUI3 editor window is launched");
        }

        internal void RequestShutdown(DispatcherQueue? dispatcherQueue)
        {
            if (Volatile.Read(ref _disposed) != 0 || Interlocked.Exchange(ref _shutdownRequested, 1) != 0)
            {
                return;
            }

            DispatcherQueue? queue = dispatcherQueue ?? _dispatcherQueue;
            queue?.TryEnqueue(ShutdownOnUiThread);
        }

        internal void OnMainWindowClosed()
        {
            Interlocked.Exchange(ref _shutdownRequested, 1);
            MainWindow = null!;
            Dispose();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            RegisteredWaitHandle? activationWaitHandle = Interlocked.Exchange(ref _activationWaitHandle, null);
            activationWaitHandle?.Unregister(null);

            RegisteredWaitHandle? shutdownWaitHandle = Interlocked.Exchange(ref _shutdownWaitHandle, null);
            shutdownWaitHandle?.Unregister(null);

            GC.SuppressFinalize(this);
        }

        private void OnActivationSignaled(object? state, bool timedOut)
        {
            if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _shutdownRequested) != 0)
            {
                return;
            }

            _dispatcherQueue?.TryEnqueue(() =>
            {
                if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _shutdownRequested) != 0 || MainWindow is null)
                {
                    return;
                }

                try
                {
                    MainWindow.RestoreAndBringToFront();
                }
                catch (COMException)
                {
                }
            });
        }

        private void ShutdownOnUiThread()
        {
            if (Interlocked.Exchange(ref _shutdownExecuted, 1) != 0)
            {
                return;
            }

            MainWindow? window = MainWindow;
            MainWindow = null!;

            try
            {
                window?.Close();
            }
            catch (COMException)
            {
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

        /// <summary>
        /// Log the unhandled exception for the editor.
        /// </summary>
        private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            Logger.LogError("Unhandled exception", e.Exception);
            KeyboardManagerTelemetryHelper.LogError("App.UnhandledException", e.Exception);
        }
    }
}
