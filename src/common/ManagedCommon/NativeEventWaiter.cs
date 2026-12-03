// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using ManagedCommon;

namespace Common.UI
{
    public static class NativeEventWaiter
    {
        public static void WaitForEventLoop(string eventName, Action callback, Action<Action> dispatch, CancellationToken cancel)
        {
            _ = StartEventLoop(eventName, callback, dispatch, cancel);
        }

        internal static Thread StartEventLoop(string eventName, Action callback, Action<Action> dispatch, CancellationToken cancel)
        {
            ArgumentException.ThrowIfNullOrEmpty(eventName);
            ArgumentNullException.ThrowIfNull(callback);
            ArgumentNullException.ThrowIfNull(dispatch);

            if (cancel.IsCancellationRequested)
            {
                return null;
            }

            var thread = new Thread(() =>
            {
                try
                {
                    using var eventHandle = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
                    var handles = new WaitHandle[] { cancel.WaitHandle, eventHandle };
                    while (WaitHandle.WaitAny(handles) == 1)
                    {
                        try
                        {
                            dispatch(callback);
                        }
                        catch (Exception ex)
                        {
                            Logger.LogError($"[NativeEventWaiter] Dispatch failed for {eventName}", ex);
                        }
                    }
                }
                catch (ObjectDisposedException)
                {
                    // CancellationTokenSource was disposed while starting or waiting.
                }
                catch (Exception ex)
                {
                    Logger.LogError($"[NativeEventWaiter] Event loop failed for {eventName}", ex);
                }
            })
            {
                IsBackground = true,
                Name = $"NativeEventWaiter_{eventName}",
            };

            thread.Start();
            return thread;
        }
    }
}
