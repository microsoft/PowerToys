// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.Powrprof
{
    /// <summary>
    /// BATTERY_REPORTING_SCALE: the steps in which a battery reports its capacity.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct BatteryReportingScale
    {
        public uint Granularity;
        public uint Capacity;
    }
}
