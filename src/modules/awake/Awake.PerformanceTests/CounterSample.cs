// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Cumulative counters of a process, read through a process handle. They stay readable after the
    /// process has exited for as long as the handle is open.
    /// </summary>
    internal unsafe struct CounterSample
    {
        public ulong Cycles;
        public ulong ReadOperations;
        public ulong ReadBytes;
        public ulong WriteOperations;
        public ulong WriteBytes;
        public ulong OtherOperations;
        public uint PageFaults;
        public ulong WorkingSet;
        public ulong PeakWorkingSet;
        public ulong PrivateBytes;
        public ulong PeakPrivateBytes;
        public uint Handles;
        public uint GdiObjects;
        public uint UserObjects;

        internal static CounterSample Capture(nint process)
        {
            CounterSample sample = default;

            ulong cycles;
            if (Native.QueryProcessCycleTime(process, &cycles))
            {
                sample.Cycles = cycles;
            }

            Native.IO_COUNTERS io;
            if (Native.GetProcessIoCounters(process, &io))
            {
                sample.ReadOperations = io.ReadOperationCount;
                sample.ReadBytes = io.ReadTransferCount;
                sample.WriteOperations = io.WriteOperationCount;
                sample.WriteBytes = io.WriteTransferCount;
                sample.OtherOperations = io.OtherOperationCount;
            }

            Native.PROCESS_MEMORY_COUNTERS_EX memory;
            memory.Cb = (uint)sizeof(Native.PROCESS_MEMORY_COUNTERS_EX);
            if (Native.GetProcessMemoryInfo(process, &memory, memory.Cb))
            {
                sample.PageFaults = memory.PageFaultCount;
                sample.WorkingSet = memory.WorkingSetSize;
                sample.PeakWorkingSet = memory.PeakWorkingSetSize;
                sample.PrivateBytes = memory.PrivateUsage;
                sample.PeakPrivateBytes = memory.PeakPagefileUsage;
            }

            uint handles;
            if (Native.GetProcessHandleCount(process, &handles))
            {
                sample.Handles = handles;
            }

            sample.GdiObjects = Native.GetGuiResources(process, Native.GrGdiObjects);
            sample.UserObjects = Native.GetGuiResources(process, Native.GrUserObjects);
            return sample;
        }
    }
}
