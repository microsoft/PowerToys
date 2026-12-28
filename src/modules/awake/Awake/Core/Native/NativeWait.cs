// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using System.Threading;

namespace Awake.Core.Native
{
    /// <summary>
    /// Turns "this handle got signaled" into a message for the main window.
    /// </summary>
    /// <remarks>
    /// Awake waits on a few kernel objects: the event the PowerToys runner uses to ask it to
    /// exit, the process it is bound to, and the change notification of the settings folder. A
    /// thread pool wait leaves the waiting to the kernel, so no thread of Awake's own sits blocked
    /// on any of them. When a handle is signaled, a pool thread runs the callback below, which
    /// does nothing but post a message; everything that follows happens on the main thread, in
    /// the same message loop as every other event Awake reacts to.
    /// </remarks>
    internal static unsafe class NativeWait
    {
        private static nint _window;

        // What the window knows Awake's own messages by.
        private static nint _key;

        // A message from before there was a window to post it to, or zero. Only the request to
        // exit can come that early.
        private static int _earlyMessage;

        /// <summary>
        /// Sets the window that receives the messages and what they are to carry for the window
        /// to accept them, and posts to it what was signaled before it existed.
        /// </summary>
        internal static void Initialize(nint window, nint key)
        {
            // Before the window: whoever sees the window sees the key.
            Volatile.Write(ref _key, key);

            // This and OnSignaled each write one of the two fields and then read the other. With
            // a full barrier after each write, one of them is certain to see what the other
            // wrote, and the exchange hands the message to exactly one of them.
            Interlocked.Exchange(ref _window, window);

            int early = Interlocked.Exchange(ref _earlyMessage, 0);
            if (early != 0)
            {
                _ = Bridge.PostMessageW(window, (uint)early, 0, key);
            }
        }

        /// <summary>
        /// Makes a wait that posts <paramref name="message"/>, with no handle to wait on yet:
        /// <see cref="Rearm"/> gives it one. For a handle that must be waited on from the
        /// moment it exists.
        /// </summary>
        /// <returns>The wait, or zero when it could not be created.</returns>
        internal static nint Create(uint message)
        {
            nint wait = Bridge.CreateThreadpoolWait(&OnSignaled, (void*)(nuint)message, null);
            if (wait != 0)
            {
                // A rehearsal: the wait takes an event that nobody can signal, and lets go of it
                // again. The first time a wait takes a handle costs twice what the next time
                // does, and the next time is the one that has to be quick: it then takes about
                // a microsecond, most of it the system call itself.
                nint rehearsal = Bridge.CreateEventW(null, 1, 0, null);
                if (rehearsal != 0)
                {
                    Rearm(wait, rehearsal);
                }

                Rearm(wait, 0);

                if (rehearsal != 0)
                {
                    _ = Bridge.CloseHandle(rehearsal);
                }
            }

            return wait;
        }

        /// <summary>
        /// Posts <paramref name="message"/> to the window once <paramref name="handle"/> is
        /// signaled. The wait fires once; <see cref="Rearm"/> sets it up again.
        /// </summary>
        /// <returns>The wait, or zero when it could not be created.</returns>
        internal static nint Register(nint handle, uint message)
        {
            nint wait = Bridge.CreateThreadpoolWait(&OnSignaled, (void*)(nuint)message, null);
            if (wait != 0)
            {
                Bridge.SetThreadpoolWait(wait, handle, null);
            }

            return wait;
        }

        internal static void Rearm(nint wait, nint handle)
        {
            Bridge.SetThreadpoolWait(wait, handle, null);
        }

        [UnmanagedCallersOnly]
        private static void OnSignaled(nint instance, nint context, nint wait, uint waitResult)
        {
            uint message = (uint)context;

            nint window = Volatile.Read(ref _window);
            if (window == 0)
            {
                // No window yet: Initialize posts the message. Unless the window has appeared
                // in the meantime, in which case whoever takes the message out posts it.
                Interlocked.Exchange(ref _earlyMessage, (int)message);

                window = Volatile.Read(ref _window);
                if (window == 0 || Interlocked.Exchange(ref _earlyMessage, 0) == 0)
                {
                    return;
                }
            }

            _ = Bridge.PostMessageW(window, message, 0, Volatile.Read(ref _key));
        }
    }
}
