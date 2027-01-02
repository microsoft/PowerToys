// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using KeyboardManagerEditorUI.Helpers;
using ManagedCommon;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI.Dispatching;

namespace KeyboardManagerEditorUI
{
    public static class Program
    {
        internal const string LogPath = "\\Keyboard Manager\\WinUI3Editor\\Logs";

        [STAThread]
        public static int Main(string[] args)
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();

            using SingleInstanceHelper? singleInstance = SingleInstanceHelper.TryAcquire();
            if (singleInstance is null)
            {
                return 0;
            }

            // Initialize the logger synchronously after acquiring the single-instance lock, before
            // starting ETW recording or creating the application, so startup failures leave a trace
            // and duplicate launches never touch log files or ETW sessions.
            Logger.InitializeLogger(LogPath);

            using LocalTelemetrySession telemetrySession = LocalTelemetrySession.TryStart();

            Microsoft.UI.Xaml.Application.Start((p) =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App(singleInstance, telemetrySession.Dispose);
            });

            return 0;
        }

        private sealed class LocalTelemetrySession : IDisposable
        {
            private ETWTrace? _etwTrace;

            private LocalTelemetrySession(ETWTrace? etwTrace)
            {
                _etwTrace = etwTrace;
            }

            public static LocalTelemetrySession TryStart()
            {
                ETWTrace? etwTrace = null;
                try
                {
                    etwTrace = new ETWTrace();
                }
                catch (Exception ex)
                {
                    Logger.LogError("Failed to start local Keyboard Manager editor telemetry recording.", ex);
                }

                return new LocalTelemetrySession(etwTrace);
            }

            public void Dispose()
            {
                ETWTrace? etwTrace = Interlocked.Exchange(ref _etwTrace, null);
                if (etwTrace is null)
                {
                    return;
                }

                try
                {
                    etwTrace.Dispose();
                }
                catch (Exception ex)
                {
                    Logger.LogWarning($"Failed to stop local Keyboard Manager editor telemetry recording: {ex.Message}");
                }
            }
        }
    }
}
