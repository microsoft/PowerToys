// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// What only the system process list knows about a process: its threads (with their context
    /// switch counts), its private working set and its hard page faults.
    /// </summary>
    internal sealed unsafe class SystemProcessInfo
    {
        // Offsets into SYSTEM_PROCESS_INFORMATION / SYSTEM_THREAD_INFORMATION on 64-bit Windows.
        private const int OffsetNextEntry = 0x00;
        private const int OffsetThreadCount = 0x04;
        private const int OffsetPrivateWorkingSet = 0x08;
        private const int OffsetHardFaults = 0x10;
        private const int OffsetProcessId = 0x50;
        private const int OffsetThreads = 0x100;
        private const int ThreadEntrySize = 0x50;
        private const int ThreadOffsetThreadId = 0x30;
        private const int ThreadOffsetContextSwitches = 0x40;

        private static byte[] _buffer = new byte[1024 * 1024];

        internal uint ThreadCount { get; private set; }

        internal ulong PrivateWorkingSet { get; private set; }

        internal uint HardFaults { get; private set; }

        /// <summary>Gets the context switch count of each live thread, by thread ID.</summary>
        internal Dictionary<ulong, uint> ContextSwitches { get; } = new Dictionary<ulong, uint>();

        /// <summary>
        /// Reads the entry of one process from the system process list.
        /// </summary>
        /// <returns>The entry, or null when the process is no longer listed.</returns>
        internal static SystemProcessInfo? Capture(uint processId)
        {
            if (sizeof(nint) != 8)
            {
                throw new PlatformNotSupportedException("The harness reads 64-bit system structures.");
            }

            while (true)
            {
                fixed (byte* buffer = _buffer)
                {
                    uint needed;
                    int status = Native.NtQuerySystemInformation(Native.SystemProcessInformation, buffer, (uint)_buffer.Length, &needed);
                    if (status == 0)
                    {
                        return Find(buffer, _buffer.Length, processId);
                    }

                    if (status != Native.StatusInfoLengthMismatch)
                    {
                        return null;
                    }

                    // The list grew; retry with room to spare (outside the fixed block).
                    _ = needed;
                }

                _buffer = new byte[_buffer.Length * 2];
            }
        }

        private static SystemProcessInfo? Find(byte* buffer, int length, uint processId)
        {
            byte* entry = buffer;
            byte* end = buffer + length;
            while (entry + OffsetThreads <= end)
            {
                uint next = *(uint*)(entry + OffsetNextEntry);
                ulong id = *(ulong*)(entry + OffsetProcessId);
                if (id == processId)
                {
                    SystemProcessInfo info = new SystemProcessInfo
                    {
                        ThreadCount = *(uint*)(entry + OffsetThreadCount),
                        PrivateWorkingSet = *(ulong*)(entry + OffsetPrivateWorkingSet),
                        HardFaults = *(uint*)(entry + OffsetHardFaults),
                    };

                    byte* thread = entry + OffsetThreads;
                    for (uint i = 0; i < info.ThreadCount && thread + ThreadEntrySize <= end; i++, thread += ThreadEntrySize)
                    {
                        ulong threadId = *(ulong*)(thread + ThreadOffsetThreadId);
                        info.ContextSwitches[threadId] = *(uint*)(thread + ThreadOffsetContextSwitches);
                    }

                    return info;
                }

                if (next == 0)
                {
                    break;
                }

                entry += next;
            }

            return null;
        }
    }
}
