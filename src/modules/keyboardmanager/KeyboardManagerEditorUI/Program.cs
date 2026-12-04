// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Threading;
using global::PowerToys.GPOWrapper;
using global::PowerToys.Interop;
using KeyboardManagerEditorUI.Helpers;
using ManagedCommon;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace KeyboardManagerEditorUI
{
    public static class Program
    {
        private static readonly object ClosingMarkerLock = new();
        private static EventWaitHandle? _closingMarkerEvent;

        [STAThread]
        public static int Main(string[] args)
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();

            if (GPOWrapper.GetConfiguredKeyboardManagerEnabledValue() == GpoRuleConfigured.Disabled)
            {
                Logger.InitializeLogger("\\Keyboard Manager\\WinUI3Editor\\Logs");
                Logger.LogWarning("Tried to start with a GPO policy setting the utility to always be disabled. Please contact your systems administrator.");
                return 0;
            }

            EventWaitHandle? activationEvent = null;
            EventWaitHandle? shutdownEvent = null;
            ETWTrace? etwTrace = null;
            App? app = null;

            try
            {
                if (!TryAcquireSingleInstance(Constants.KeyboardManagerEditorUIActivateEvent(), out activationEvent))
                {
                    return 0;
                }

                // Initialize the logger synchronously, before anything else can log. Doing this on a
                // background task races window creation, so a failure during startup leaves no trace
                // at all - which is exactly what happened in #49399.
                Logger.InitializeLogger("\\Keyboard Manager\\WinUI3Editor\\Logs");

                int parentPid = args.Length > 0 &&
                                int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out int parsedPid) &&
                                parsedPid > 0
                    ? parsedPid
                    : -1;

                if (parentPid > 0)
                {
                    shutdownEvent = TryOpenShutdownEvent(Constants.KeyboardManagerEditorUIShutdownEvent());
                    if (shutdownEvent is not null && shutdownEvent.WaitOne(0))
                    {
                        Logger.LogInfo("Shutdown event was already signaled before UI startup; exiting.");
                        return 0;
                    }
                }

                // Local recording session ownership transfers into App.AttachLifecycle and is flushed on App.Dispose().
                etwTrace = TryStartLocalRecording();

                Application.Start((p) =>
                {
                    DispatcherQueue dispatcherQueue = DispatcherQueue.GetForCurrentThread();
                    var context = new DispatcherQueueSynchronizationContext(dispatcherQueue);
                    SynchronizationContext.SetSynchronizationContext(context);

                    var createdApp = new App();
                    app = createdApp;
                    createdApp.AttachLifecycle(ref activationEvent, ref shutdownEvent, ref etwTrace, dispatcherQueue, parentPid);
                });
            }
            finally
            {
                app?.Dispose();

                if (activationEvent is not null)
                {
                    BeginProcessClosing();
                    activationEvent.Dispose();
                    MarkActivationEventReleased();
                }

                shutdownEvent?.Dispose();

                if (etwTrace is not null)
                {
                    try
                    {
                        etwTrace.Dispose();
                    }
                    catch (Exception ex)
                    {
                        Logger.LogWarning($"Failed to dispose local Keyboard Manager editor telemetry recording: {ex.Message}");
                    }
                }
            }

            return 0;
        }

        internal static bool TryAcquireSingleInstance(
            string activateEventName,
            [NotNullWhen(true)] out EventWaitHandle? activationEvent)
        {
            activationEvent = null;
            EventWaitHandle? candidate = null;
            try
            {
                candidate = new EventWaitHandle(false, EventResetMode.AutoReset, activateEventName, out bool createdNew);
                if (!createdNew)
                {
                    NativeMethods.AllowSetForegroundWindow(NativeMethods.AsfwAny);
                    candidate.Set();
                    return false;
                }

                activationEvent = candidate;
                candidate = null;
                return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
            {
                return false;
            }
            finally
            {
                candidate?.Dispose();
            }
        }

        internal static void BeginProcessClosing()
        {
            string closingEventName = Constants.KeyboardManagerEditorUIClosingEventPrefix() +
                                      Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            lock (ClosingMarkerLock)
            {
                EnsureClosingMarker(ref _closingMarkerEvent, closingEventName, signaled: false);
            }
        }

        internal static void MarkActivationEventReleased()
        {
            string closingEventName = Constants.KeyboardManagerEditorUIClosingEventPrefix() +
                                      Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            lock (ClosingMarkerLock)
            {
                EnsureClosingMarker(ref _closingMarkerEvent, closingEventName, signaled: true);
            }
        }

        internal static void EnsureClosingMarker(ref EventWaitHandle? marker, string closingEventName, bool signaled)
        {
            if (marker is null)
            {
                try
                {
                    marker = new EventWaitHandle(signaled, EventResetMode.ManualReset, closingEventName);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
                {
                }

                return;
            }

            if (signaled)
            {
                try
                {
                    marker.Set();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        private static EventWaitHandle? TryOpenShutdownEvent(string shutdownEventName)
        {
            try
            {
                return EventWaitHandle.TryOpenExisting(shutdownEventName, out EventWaitHandle? handle)
                    ? handle
                    : null;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
            {
                Logger.LogWarning($"Unable to open Keyboard Manager editor shutdown event: {ex.Message}");
                return null;
            }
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
