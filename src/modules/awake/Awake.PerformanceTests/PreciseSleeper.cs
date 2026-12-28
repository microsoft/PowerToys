// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Sleeps with sub-millisecond precision without raising the system timer resolution.
    /// timeBeginPeriod would change the tick rate of the machine while we measure idle cost,
    /// so the harness uses a high-resolution waitable timer instead.
    /// </summary>
    internal sealed unsafe class PreciseSleeper : IDisposable
    {
        private nint _timer;

        internal PreciseSleeper()
        {
            _timer = Native.CreateWaitableTimerExW(0, 0, Native.CreateWaitableTimerHighResolution, Native.TimerAllAccess);
        }

        internal void Sleep(double milliseconds)
        {
            if (milliseconds <= 0)
            {
                return;
            }

            if (_timer != 0)
            {
                // Negative due time = relative, in 100 ns units.
                long due = -(long)(milliseconds * 10_000.0);
                if (Native.SetWaitableTimer(_timer, &due, 0, 0, 0, false))
                {
                    _ = Native.WaitForSingleObject(_timer, Native.Infinite);
                    return;
                }
            }

            Thread.Sleep(Math.Max(1, (int)Math.Round(milliseconds)));
        }

        public void Dispose()
        {
            if (_timer != 0)
            {
                _ = Native.CloseHandle(_timer);
                _timer = 0;
            }

            GC.SuppressFinalize(this);
        }
    }
}
