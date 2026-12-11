// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace KeyboardManagerEditorUI.Helpers
{
    internal sealed class SingleInstanceHelper : IDisposable
    {
        internal const string DefaultMutexName = @"Local\PowerToys_KeyboardManagerEditorUI_InstanceMutex";
        internal const string DefaultActivateEventName = @"Local\PowerToys_KeyboardManagerEditorUI_ActivateEvent";

        private const int AsfwAny = -1;

        private readonly object _syncLock = new();
        private Mutex? _instanceMutex;
        private EventWaitHandle? _activateEvent;
        private RegisteredWaitHandle? _registeredWait;
        private bool _activationStopped;
        private bool _disposed;

        private SingleInstanceHelper(Mutex instanceMutex, EventWaitHandle activateEvent)
        {
            _instanceMutex = instanceMutex;
            _activateEvent = activateEvent;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AllowSetForegroundWindow(int dwProcessId);

        internal static SingleInstanceHelper? TryAcquire(
            string mutexName = DefaultMutexName,
            string activateEventName = DefaultActivateEventName)
        {
            Mutex instanceMutex;
            bool createdNew;

            try
            {
                instanceMutex = new Mutex(initiallyOwned: true, mutexName, out createdNew);
            }
            catch (UnauthorizedAccessException)
            {
                // Another instance is already running at a higher integrity level.
                TrySignalExistingInstance(activateEventName);
                return null;
            }

            if (!createdNew)
            {
                instanceMutex.Dispose();
                TrySignalExistingInstance(activateEventName);
                return null;
            }

            EventWaitHandle activateEvent;
            try
            {
                activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, activateEventName);
            }
            catch
            {
                try
                {
                    instanceMutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                }

                instanceMutex.Dispose();
                throw;
            }

            return new SingleInstanceHelper(instanceMutex, activateEvent);
        }

        internal static bool TrySignalExistingInstance(string activateEventName = DefaultActivateEventName)
        {
            try
            {
                if (!EventWaitHandle.TryOpenExisting(activateEventName, out EventWaitHandle? activateEvent))
                {
                    return false;
                }

                using (activateEvent)
                {
                    AllowSetForegroundWindow(AsfwAny);
                    return activateEvent.Set();
                }
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        internal void RegisterActivationCallback(Action onActivate)
        {
            ArgumentNullException.ThrowIfNull(onActivate);

            RegisteredWaitHandle? previousWait;
            lock (_syncLock)
            {
                if (_disposed || _activateEvent is null)
                {
                    return;
                }

                previousWait = _registeredWait;
                _registeredWait = ThreadPool.RegisterWaitForSingleObject(
                    _activateEvent,
                    (_, timedOut) =>
                    {
                        if (!timedOut && !Volatile.Read(ref _activationStopped))
                        {
                            onActivate();
                        }
                    },
                    state: null,
                    millisecondsTimeOutInterval: Timeout.Infinite,
                    executeOnlyOnce: false);
            }

            previousWait?.Unregister(null);
        }

        internal void StopListeningForActivation()
        {
            RegisteredWaitHandle? registeredWait;
            EventWaitHandle? activateEvent;

            lock (_syncLock)
            {
                Volatile.Write(ref _activationStopped, true);
                registeredWait = _registeredWait;
                _registeredWait = null;
                activateEvent = _activateEvent;
                _activateEvent = null;
            }

            if (registeredWait is not null)
            {
                using var unregistered = new ManualResetEvent(false);
                if (registeredWait.Unregister(unregistered))
                {
                    unregistered.WaitOne();
                }
            }

            activateEvent?.Dispose();
        }

        public void Dispose()
        {
            StopListeningForActivation();

            Mutex? instanceMutex;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                instanceMutex = _instanceMutex;
                _instanceMutex = null;
            }

            if (instanceMutex is not null)
            {
                try
                {
                    instanceMutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // Mutex may be disposed on a different thread than the one that acquired it.
                }

                instanceMutex.Dispose();
            }
        }
    }
}
