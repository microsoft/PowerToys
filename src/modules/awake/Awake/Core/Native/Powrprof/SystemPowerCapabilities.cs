// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Awake.Core.Native.Powrprof
{
    /// <summary>
    /// SYSTEM_POWER_CAPABILITIES: the power features of the computer.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SystemPowerCapabilities
    {
        public bool PowerButtonPresent;
        public bool SleepButtonPresent;
        public bool LidPresent;
        public bool SystemS1;
        public bool SystemS2;
        public bool SystemS3;
        public bool SystemS4;
        public bool SystemS5;
        public bool HiberFilePresent;
        public bool FullWake;
        public bool VideoDimPresent;
        public bool ApmPresent;
        public bool UpsPresent;
        public bool ThermalControl;
        public bool ProcessorThrottle;
        public byte ProcessorMinThrottle;
        public byte ProcessorMaxThrottle;
        public bool FastSystemS4;
        public bool Hiberboot;
        public bool WakeAlarmPresent;
        public bool AoAc;
        public bool DiskSpinDown;
        public byte HiberFileType;
        public bool AoAcConnectivitySupported;
        private readonly uint _spare1;
        private readonly ushort _spare2;
        public bool SystemBatteriesPresent;
        public bool BatteriesAreShortTerm;
        public BatteryReportingScale BatteryScale1;
        public BatteryReportingScale BatteryScale2;
        public BatteryReportingScale BatteryScale3;
        public SystemPowerState AcOnLineWake;
        public SystemPowerState SoftLidWake;
        public SystemPowerState RtcWake;
        public SystemPowerState MinDeviceWakeState;
        public SystemPowerState DefaultLowLatencyWake;
    }
}
