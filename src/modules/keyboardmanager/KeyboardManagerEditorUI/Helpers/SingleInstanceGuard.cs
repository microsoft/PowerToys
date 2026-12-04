// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;

namespace KeyboardManagerEditorUI.Helpers
{
    /// <summary>
    /// Enforces a single running instance of the Keyboard Manager editor per user session
    /// and signals the active instance to come to the foreground when a duplicate starts.
    /// </summary>
    internal sealed class SingleInstanceGuard : IDisposable
    {
        private readonly Mutex _mutex;
        private readonly EventWaitHandle? _activationEvent;
        private bool _disposed;

        private SingleInstanceGuard(Mutex mutex, EventWaitHandle? activationEvent)
        {
            _mutex = mutex;
            _activationEvent = activationEvent;
        }

        internal EventWaitHandle? ActivationEvent => _activationEvent;

        internal static bool TryAcquire(
            string mutexName,
            string activateEventName,
            [NotNullWhen(true)] out SingleInstanceGuard? guard)
        {
            Mutex mutex;
            bool createdNew;

            try
            {
                mutex = new Mutex(initiallyOwned: true, mutexName, out createdNew);
            }
            catch (UnauthorizedAccessException)
            {
                // An elevated instance in the same session already owns this mutex.
                TrySignalExistingInstance(activateEventName);
                guard = null;
                return false;
            }

            if (!createdNew)
            {
                mutex.Dispose();
                TrySignalExistingInstance(activateEventName);
                guard = null;
                return false;
            }

            EventWaitHandle? activationEvent = null;
            try
            {
                activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, activateEventName);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
            {
                // Proceed without foreground-activation signaling rather than failing startup before logging initializes.
                activationEvent = null;
            }
            catch
            {
                ReleaseAndDisposeMutex(mutex);
                throw;
            }

            guard = new SingleInstanceGuard(mutex, activationEvent);
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _activationEvent?.Dispose();
            ReleaseAndDisposeMutex(_mutex);
        }

        private static void TrySignalExistingInstance(string activateEventName)
        {
            NativeMethods.AllowSetForegroundWindow(NativeMethods.AsfwAny);

            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    if (EventWaitHandle.TryOpenExisting(activateEventName, out EventWaitHandle? existingEvent))
                    {
                        using (existingEvent)
                        {
                            existingEvent.Set();
                        }

                        return;
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
                {
                    return;
                }

                if (attempt == 0)
                {
                    // Primary instance may have just acquired the mutex and is creating the event.
                    Thread.Sleep(50);
                }
            }
        }

        private static void ReleaseAndDisposeMutex(Mutex mutex)
        {
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }

            mutex.Dispose();
        }
    }
}
