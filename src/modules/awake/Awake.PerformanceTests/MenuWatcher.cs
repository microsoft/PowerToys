// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// Tells when a popup menu of one process is displayed. Windows says so itself, with the event
    /// that screen readers go by, so nobody has to keep looking through the windows on the desktop
    /// while the target is busy putting one there.
    /// </summary>
    internal sealed unsafe class MenuWatcher : IDisposable
    {
        // The event arrives on the thread that asked for it, so one watcher is at work at a time.
        private static long _displayedAt;
        private static uint _threadId;

        private nint _hook;

        internal MenuWatcher(uint processId)
        {
            _threadId = Native.GetCurrentThreadId();
            Volatile.Write(ref _displayedAt, 0);

            // Whatever is still waiting for this thread belongs to something earlier.
            Native.MSG message;
            while (Native.PeekMessageW(&message, 0, 0, 0, Native.PmRemove))
            {
            }

            _hook = Native.SetWinEventHook(Native.EventSystemMenuPopupStart, Native.EventSystemMenuPopupStart, 0, &OnMenuDisplayed, processId, 0, Native.WinEventOutOfContext);
            if (_hook == 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not ask Windows to report menus");
            }
        }

        /// <summary>
        /// Waits for the menu.
        /// </summary>
        /// <returns>The moment the event of the menu arrived, or 0 when none did in time.</returns>
        internal long Wait(int timeoutMs)
        {
            nuint timer = Native.SetTimer(0, 0, (uint)timeoutMs, 0);
            Native.MSG message;

            // The event is handed over inside GetMessageW. The message its handler posts is what
            // makes the call return.
            while (Volatile.Read(ref _displayedAt) == 0 && Native.GetMessageW(&message, 0, 0, 0) > 0)
            {
                if (message.Hwnd == 0 && message.Message == Native.WmTimer && message.WParam == timer)
                {
                    break;
                }

                _ = Native.DispatchMessageW(&message);
            }

            _ = Native.KillTimer(0, timer);
            return Volatile.Read(ref _displayedAt);
        }

        public void Dispose()
        {
            if (_hook != 0)
            {
                _ = Native.UnhookWinEvent(_hook);
                _hook = 0;
            }

            GC.SuppressFinalize(this);
        }

        [UnmanagedCallersOnly]
        private static void OnMenuDisplayed(nint hook, uint eventId, nint window, int objectId, int childId, uint threadId, uint time)
        {
            if (Volatile.Read(ref _displayedAt) == 0)
            {
                Volatile.Write(ref _displayedAt, Clock.Now);
                _ = Native.PostThreadMessageW(_threadId, Native.WmNull, 0, 0);
            }
        }
    }
}
