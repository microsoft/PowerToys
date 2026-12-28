// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Counts context switches of a process over a period by sampling its threads. A thread that
    /// starts and exits between two samples is missed, so sample about once per second.
    /// </summary>
    internal sealed class ContextSwitchCounter
    {
        private readonly uint _processId;
        private readonly Dictionary<ulong, uint> _last = new Dictionary<ulong, uint>();
        private bool _primed;

        internal ContextSwitchCounter(uint processId)
        {
            _processId = processId;
        }

        internal ulong Total { get; private set; }

        internal void Sample()
        {
            SystemProcessInfo? info = SystemProcessInfo.Capture(_processId);
            if (info is null)
            {
                return;
            }

            foreach (KeyValuePair<ulong, uint> thread in info.ContextSwitches)
            {
                if (_last.TryGetValue(thread.Key, out uint previous))
                {
                    // The per-thread counter is 32 bits wide; unchecked subtraction handles a wrap.
                    Total += unchecked(thread.Value - previous);
                }
                else if (_primed)
                {
                    // A thread created since the last sample: everything it did belongs to the period.
                    Total += thread.Value;
                }

                _last[thread.Key] = thread.Value;
            }

            _primed = true;
        }
    }
}
