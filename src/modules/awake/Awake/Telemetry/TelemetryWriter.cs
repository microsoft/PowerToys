// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.CompilerServices;

using Awake.Core;
using Awake.Core.Native;
using Microsoft.PowerToys.Telemetry;
using Microsoft.PowerToys.Telemetry.Events;

namespace Awake.Telemetry
{
    /// <summary>
    /// Writes Awake's telemetry events.
    /// </summary>
    /// <remarks>
    /// <para>The events, and the conditions under which they are written, are unchanged: they go
    /// through the shared PowerToys telemetry class, which writes them only when the user has
    /// turned diagnostic data on.</para>
    /// <para>What this class adds is that it looks at that setting first. With diagnostic data
    /// off, which is the default, Awake then never loads the telemetry library or the event
    /// tracing machinery behind it. Events that arise while Awake starts are noted and written
    /// once it is up, in the order in which they arose.</para>
    /// </remarks>
    internal static unsafe class TelemetryWriter
    {
        private const string DataDiagnosticsRegistryKey = @"Software\Classes\PowerToys";
        private const string DataDiagnosticsRegistryValueName = "AllowDataDiagnostics";

        private static readonly TelemetryEventKind[] _pending = new TelemetryEventKind[16];
        private static int _pendingCount;
        private static bool _started;

        // The ETWTrace that records events for the PowerToys diagnostic data viewer. Typed as
        // IDisposable so that this class can be loaded without the telemetry library.
        private static IDisposable? _trace;

        private static string _bindingMember = string.Empty;
        private static uint _bindingProcessId;

        /// <summary>
        /// Writes an event, or notes it for later while Awake is starting.
        /// </summary>
        internal static void Write(TelemetryEventKind kind)
        {
            if (!_started)
            {
                if (_pendingCount < _pending.Length)
                {
                    _pending[_pendingCount++] = kind;
                }

                return;
            }

            if (!IsDataDiagnosticsEnabled())
            {
                return;
            }

            try
            {
                WriteCore(kind);
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to log telemetry: " + ex.Message);
            }
        }

        /// <summary>
        /// Writes the events that tell that Awake waits for, or was notified of, the end of the
        /// process it is bound to.
        /// </summary>
        internal static void WriteProcessBinding(TelemetryEventKind kind, string memberName, uint processId)
        {
            _bindingMember = memberName;
            _bindingProcessId = processId;
            Write(kind);
        }

        /// <summary>
        /// Writes the events noted so far; from here on events are written as they arise.
        /// </summary>
        internal static void Start()
        {
            _started = true;

            for (int i = 0; i < _pendingCount; i++)
            {
                Write(_pending[i]);
            }

            _pendingCount = 0;
        }

        internal static void Dispose()
        {
            IDisposable? trace = _trace;
            _trace = null;

            try
            {
                trace?.Dispose();
            }
            catch (Exception)
            {
                // Nothing to be done about it this late.
            }
        }

        /// <summary>
        /// Returns whether the user allows diagnostic data, the same check
        /// DataDiagnosticsSettings.GetEnabledValue makes.
        /// </summary>
        internal static bool IsDataDiagnosticsEnabled()
        {
            uint value = 0;
            uint size = sizeof(uint);

            fixed (char* key = DataDiagnosticsRegistryKey, name = DataDiagnosticsRegistryValueName)
            {
                return Bridge.RegGetValueW(Core.Native.Constants.HKEY_CURRENT_USER, key, name, Core.Native.Constants.RRF_RT_REG_DWORD, null, &value, &size) == Core.Native.Constants.ERROR_SUCCESS && value == 1;
            }
        }

        // Kept out of line: compiling this method is what loads the telemetry library.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteCore(TelemetryEventKind kind)
        {
            _trace ??= new ETWTrace();

            switch (kind)
            {
                case TelemetryEventKind.NoKeepAwake:
                    PowerToysTelemetry.Log.WriteEvent(new AwakeNoKeepAwakeEvent());
                    break;

                case TelemetryEventKind.IndefiniteKeepAwake:
                    PowerToysTelemetry.Log.WriteEvent(new AwakeIndefinitelyKeepAwakeEvent());
                    break;

                case TelemetryEventKind.TimedKeepAwake:
                    PowerToysTelemetry.Log.WriteEvent(new AwakeTimedKeepAwakeEvent());
                    break;

                case TelemetryEventKind.ExpirableKeepAwake:
                    PowerToysTelemetry.Log.WriteEvent(new AwakeExpirableKeepAwakeEvent());
                    break;

                case TelemetryEventKind.CliCommandSucceeded:
                case TelemetryEventKind.CliCommandFailed:
                    PowerToysTelemetry.Log.WriteEvent(new AwakeCLICommandEvent
                    {
                        CommandName = "awake",
                        Successful = kind == TelemetryEventKind.CliCommandSucceeded,
                    });
                    break;

                case TelemetryEventKind.ProcessBindingWaiting:
                case TelemetryEventKind.ProcessBindingNotified:
                    string what = kind == TelemetryEventKind.ProcessBindingWaiting ? "waiting for Event" : "Event Notified";
                    PowerToysTelemetry.Log.WriteEvent(new DebugEvent
                    {
                        Message = "[" + typeof(TelemetryWriter).Assembly.GetName() + "][" + _bindingMember + "]WaitForPowerToysRunner " + what + " powerToysPID=" + _bindingProcessId,
                    });
                    break;
            }
        }
    }
}
