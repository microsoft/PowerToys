// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.Powrprof
{
    /// <summary>
    /// SYSTEM_POWER_CAPABILITIES as defined by winnt.h. BOOLEAN members are single bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SystemPowerCapabilities
    {
        public byte PowerButtonPresent;
        public byte SleepButtonPresent;
        public byte LidPresent;
        public byte SystemS1;
        public byte SystemS2;
        public byte SystemS3;
        public byte SystemS4;
        public byte SystemS5;
        public byte HiberFilePresent;
        public byte FullWake;
        public byte VideoDimPresent;
        public byte ApmPresent;
        public byte UpsPresent;
        public byte ThermalControl;
        public byte ProcessorThrottle;
        public byte ProcessorMinThrottle;
        public byte ProcessorMaxThrottle;
        public byte FastSystemS4;
        public byte Hiberboot;
        public byte WakeAlarmPresent;
        public byte AoAc;
        public byte DiskSpinDown;
        public byte HiberFileType;
        public byte AoAcConnectivitySupported;
        public fixed byte Spare3[6];
        public byte SystemBatteriesPresent;
        public byte BatteriesAreShortTerm;
        public BatteryReportingScale BatteryScale0;
        public BatteryReportingScale BatteryScale1;
        public BatteryReportingScale BatteryScale2;
        public SystemPowerState AcOnLineWake;
        public SystemPowerState SoftLidWake;
        public SystemPowerState RtcWake;
        public SystemPowerState MinDeviceWakeState;
        public SystemPowerState DefaultLowLatencyWake;
    }
}
