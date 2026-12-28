// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Telemetry
{
    /// <summary>
    /// The telemetry events Awake writes.
    /// </summary>
    internal enum TelemetryEventKind : byte
    {
        NoKeepAwake,
        IndefiniteKeepAwake,
        TimedKeepAwake,
        ExpirableKeepAwake,
        CliCommandSucceeded,
        CliCommandFailed,
        ProcessBindingWaiting,
        ProcessBindingNotified,
    }
}
