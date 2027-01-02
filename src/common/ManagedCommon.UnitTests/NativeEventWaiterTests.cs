// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using ManagedCommon.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ManagedCommon.UnitTests;

[TestClass]
public sealed class NativeEventWaiterTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    [TestMethod]
    public void WaitForEventLoopThrowsOnInvalidArguments()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => NativeEventWaiter.WaitForEventLoop(null, () => { }, action => action(), CancellationToken.None));
        Assert.ThrowsExactly<ArgumentException>(() => NativeEventWaiter.WaitForEventLoop(string.Empty, () => { }, action => action(), CancellationToken.None));
        Assert.ThrowsExactly<ArgumentNullException>(() => NativeEventWaiter.WaitForEventLoop("TestEvent", null, action => action(), CancellationToken.None));
        Assert.ThrowsExactly<ArgumentNullException>(() => NativeEventWaiter.WaitForEventLoop("TestEvent", () => { }, null, CancellationToken.None));
    }

    [TestMethod]
    public void WaitForEventLoopDispatchesCallbackOnMultipleSignals()
    {
        string eventName = $"Local\\PowerToys_NativeEventWaiterTest_{Guid.NewGuid():N}";
        using var cts = new CancellationTokenSource();
        using var signalEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
        using var callbackReceived = new AutoResetEvent(false);

        int dispatchCount = 0;
        int callbackCount = 0;

        Thread worker = NativeEventWaiter.StartEventLoop(
            eventName,
            () =>
            {
                Interlocked.Increment(ref callbackCount);
                callbackReceived.Set();
            },
            action =>
            {
                Interlocked.Increment(ref dispatchCount);
                action();
            },
            cts.Token);

        Assert.IsNotNull(worker);

        bool exited = false;
        try
        {
            Assert.IsTrue(worker.IsBackground);

            for (int i = 1; i <= 3; i++)
            {
                signalEvent.Set();
                Assert.IsTrue(callbackReceived.WaitOne(Deadline), $"Callback {i} was not invoked before timeout.");
            }

            Assert.AreEqual(3, Volatile.Read(ref dispatchCount));
            Assert.AreEqual(3, Volatile.Read(ref callbackCount));
        }
        finally
        {
            cts.Cancel();
            exited = worker.Join(Deadline);
        }

        Assert.IsTrue(exited, "Worker thread did not exit cleanly after cancellation.");
    }

    [TestMethod]
    public void WaitForEventLoopReturnsImmediatelyWhenAlreadyCanceled()
    {
        string eventName = $"Local\\PowerToys_NativeEventWaiterTest_{Guid.NewGuid():N}";
        CancellationToken canceledToken;
        using (var cts = new CancellationTokenSource())
        {
            canceledToken = cts.Token;
            cts.Cancel();
        }

        int callbackCount = 0;
        Thread worker = NativeEventWaiter.StartEventLoop(
            eventName,
            () => Interlocked.Increment(ref callbackCount),
            action => action(),
            canceledToken);

        Assert.IsNull(worker);
        Assert.AreEqual(0, callbackCount);
    }

    [TestMethod]
    public void WaitForEventLoopExitsCleanlyOnCancellation()
    {
        string eventName = $"Local\\PowerToys_NativeEventWaiterTest_{Guid.NewGuid():N}";
        using var cts = new CancellationTokenSource();
        using var signalEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
        using var callbackReceived = new AutoResetEvent(false);

        int callbackCount = 0;

        Thread worker = NativeEventWaiter.StartEventLoop(
            eventName,
            () =>
            {
                Interlocked.Increment(ref callbackCount);
                callbackReceived.Set();
            },
            action => action(),
            cts.Token);

        Assert.IsNotNull(worker);

        bool exited = false;
        try
        {
            signalEvent.Set();
            Assert.IsTrue(callbackReceived.WaitOne(Deadline), "Initial callback was not invoked.");
            Assert.AreEqual(1, Volatile.Read(ref callbackCount));
        }
        finally
        {
            cts.Cancel();
            exited = worker.Join(Deadline);
        }

        Assert.IsTrue(exited, "Worker thread did not exit after cancellation.");

        signalEvent.Set();
        Assert.IsFalse(callbackReceived.WaitOne(TimeSpan.FromMilliseconds(200)), "Callback should not fire after cancellation.");
        Assert.AreEqual(1, Volatile.Read(ref callbackCount));
    }

    [TestMethod]
    public void WaitForEventLoopExitsCleanlyWhenCancellationTokenSourceIsDisposedBeforeStart()
    {
        string eventName = $"Local\\PowerToys_NativeEventWaiterTest_{Guid.NewGuid():N}";
        CancellationToken disposedToken;
        using (var cts = new CancellationTokenSource())
        {
            disposedToken = cts.Token;
        }

        int callbackCount = 0;
        Thread worker = NativeEventWaiter.StartEventLoop(
            eventName,
            () => Interlocked.Increment(ref callbackCount),
            action => action(),
            disposedToken);

        Assert.IsNotNull(worker);
        Assert.IsTrue(worker.Join(Deadline), "Worker thread did not exit cleanly for a disposed CancellationTokenSource.");
        Assert.AreEqual(0, Volatile.Read(ref callbackCount));
    }

    [TestMethod]
    public void WaitForEventLoopContinuesAfterDispatchThrows()
    {
        string eventName = $"Local\\PowerToys_NativeEventWaiterTest_{Guid.NewGuid():N}";
        using var cts = new CancellationTokenSource();
        using var signalEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
        using var dispatchCompleted = new AutoResetEvent(false);
        using var callbackReceived = new AutoResetEvent(false);

        int dispatchCount = 0;
        int callbackCount = 0;
        int errorCount = 0;
        Exception firstError = null;
        Exception secondError = null;

        Thread worker = NativeEventWaiter.StartEventLoop(
            eventName,
            () =>
            {
                Interlocked.Increment(ref callbackCount);
                callbackReceived.Set();
            },
            action =>
            {
                int attempt = Interlocked.Increment(ref dispatchCount);
                try
                {
                    ObjectDisposedException.ThrowIf(attempt == 1, "SimulatedDisposedTarget");

                    if (attempt == 2)
                    {
                        throw new InvalidOperationException("Simulated dispatch failure.");
                    }

                    action();
                }
                finally
                {
                    dispatchCompleted.Set();
                }
            },
            cts.Token,
            (message, exception) =>
            {
                if (Interlocked.Increment(ref errorCount) == 1)
                {
                    firstError = exception;
                }
                else
                {
                    secondError = exception;
                }
            });

        Assert.IsNotNull(worker);

        bool exited = false;
        try
        {
            for (int i = 1; i <= 3; i++)
            {
                signalEvent.Set();
                Assert.IsTrue(dispatchCompleted.WaitOne(Deadline), $"Dispatch attempt {i} did not run before timeout.");
            }

            Assert.IsTrue(callbackReceived.WaitOne(Deadline), "Callback was not invoked after prior dispatch failures.");
            Assert.AreEqual(3, Volatile.Read(ref dispatchCount));
            Assert.AreEqual(1, Volatile.Read(ref callbackCount));
            Assert.AreEqual(2, Volatile.Read(ref errorCount));
            Assert.IsInstanceOfType<ObjectDisposedException>(firstError);
            Assert.IsInstanceOfType<InvalidOperationException>(secondError);
        }
        finally
        {
            cts.Cancel();
            exited = worker.Join(Deadline);
        }

        Assert.IsTrue(exited, "Worker thread did not exit cleanly after cancellation.");
    }
}
