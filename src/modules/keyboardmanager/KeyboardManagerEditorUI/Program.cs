// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using global::PowerToys.GPOWrapper;
using KeyboardManagerEditorUI.Helpers;
using ManagedCommon;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace KeyboardManagerEditorUI
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();

            if (EditorLifecycleHelper.IsDisabledByGpo(() => GPOWrapper.GetConfiguredKeyboardManagerEnabledValue()))
            {
                Logger.InitializeLogger("\\Keyboard Manager\\WinUI3Editor\\Logs");
                Logger.LogWarning("Tried to start with a GPO policy setting the utility to always be disabled. Please contact your systems administrator.");
                return 0;
            }

            if (!SingleInstanceGuard.TryAcquire(
                    EditorConstants.InstanceMutexName,
                    EditorConstants.ActivateEventName,
                    out SingleInstanceGuard? instanceGuard))
            {
                return 0;
            }

            using (instanceGuard)
            {
                // Initialize the logger synchronously, before anything else can log. Doing this on a
                // background task races window creation, so a failure during startup leaves no trace
                // at all - which is exactly what happened in #49399.
                Logger.InitializeLogger("\\Keyboard Manager\\WinUI3Editor\\Logs");

                bool hasParentRunner = EditorLifecycleHelper.TryParseLaunchArguments(args, out int parentPid, out string? shutdownEventName);

                using EventWaitHandle? shutdownEvent = EditorLifecycleHelper.TryOpenShutdownEvent(shutdownEventName);
                if (shutdownEvent is not null && shutdownEvent.WaitOne(0))
                {
                    Logger.LogInfo("Shutdown event was already signaled before UI startup; exiting.");
                    return 0;
                }

                // End the local recording session when the UI message loop exits, including Runner shutdown.
                using ETWTrace? etwTrace = TryStartLocalRecording();
                App? app = null;
                try
                {
                    Application.Start((p) =>
                    {
                        DispatcherQueue dispatcherQueue = DispatcherQueue.GetForCurrentThread();
                        var context = new DispatcherQueueSynchronizationContext(dispatcherQueue);
                        SynchronizationContext.SetSynchronizationContext(context);

                        var createdApp = new App();
                        app = createdApp;
                        createdApp.RegisterLifecycleEvents(instanceGuard.ActivationEvent, shutdownEvent, dispatcherQueue);

                        if (hasParentRunner)
                        {
                            Logger.LogInfo($"KeyboardManagerEditorUI started from PowerToys Runner (pid={parentPid}).");
                            if (!RunnerHelper.TryWaitForProcessExit(parentPid, () =>
                            {
                                Logger.LogInfo("PowerToys Runner exited. Exiting KeyboardManagerEditorUI.");
                                createdApp.RequestShutdown(dispatcherQueue);
                            }))
                            {
                                Logger.LogInfo("PowerToys Runner already exited. Exiting KeyboardManagerEditorUI.");
                                createdApp.RequestShutdown(dispatcherQueue);
                            }
                        }
                    });
                }
                finally
                {
                    app?.Dispose();
                }
            }

            return 0;
        }

        private static ETWTrace? TryStartLocalRecording()
        {
            try
            {
                return new ETWTrace();
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to start local Keyboard Manager editor telemetry recording.", ex);
                return null;
            }
        }
    }
}
