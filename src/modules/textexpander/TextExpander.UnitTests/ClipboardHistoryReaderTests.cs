// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
[DoNotParallelize]
public sealed class ClipboardHistoryReaderTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void CompletedCopiesAreReleasedWithoutStartingAnotherRead(bool timesOut)
    {
        WeakReference history = ReadAndReleaseCopies(timesOut);
        Assert.IsTrue(
            SpinWait.SpinUntil(
                () =>
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    return !history.IsAlive;
                },
                TimeSpan.FromSeconds(5)),
            "A completed read must not keep the copies alive, including one that finishes after its caller timed out.");

        // Only after collection: starting this sooner could hide retention by replacing the previous task.
        var fresh = new ClipboardHistory(ClipboardHistoryState.Read, ["new copy"]);
        Task<ClipboardHistory> next = ClipboardHistoryReader.StartRead(static () => true, () => Task.FromResult(fresh));
        Assert.AreSame(fresh, ClipboardHistoryReader.WaitForResult(next, TimeSpan.FromSeconds(5)));
    }

    [TestMethod]
    public void FailedReadLogsRealHResultAndDoesNotBlockTheNextRead()
    {
        const int clipboardCantOpen = unchecked((int)0x800401D0);
        using var log = new StringWriter();
        using var listener = new TextWriterTraceListener(log);
        Trace.Listeners.Add(listener);
        try
        {
            Task<ClipboardHistory> failedAsync = ClipboardHistoryReader.StartRead(
                static () => true,
                static () => Task.FromException<ClipboardHistory>(Marshal.GetExceptionForHR(clipboardCantOpen)!));
            Assert.AreSame(ClipboardHistory.NotRead, ClipboardHistoryReader.WaitForResult(failedAsync, TimeSpan.FromSeconds(5)));

            Task<ClipboardHistory> failedCheck = ClipboardHistoryReader.StartRead(
                static () =>
                {
                    Marshal.ThrowExceptionForHR(clipboardCantOpen);
                    return true;
                },
                static () => throw new AssertFailedException("Read must not start when the enabled check threw."));
            Assert.AreSame(ClipboardHistory.NotRead, ClipboardHistoryReader.WaitForResult(failedCheck, TimeSpan.FromSeconds(5)));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        string warnings = log.ToString();
        StringAssert.Contains(warnings, "0x800401D0", "The logged HResult must come from the real COMException.");
        Assert.IsFalse(warnings.Contains("0x80131500", StringComparison.Ordinal), "The exception must not be wrapped in AggregateException.");

        var fresh = new ClipboardHistory(ClipboardHistoryState.Read, ["new copy"]);
        Task<ClipboardHistory> next = ClipboardHistoryReader.StartRead(static () => true, () => Task.FromResult(fresh));
        Assert.AreSame(fresh, ClipboardHistoryReader.WaitForResult(next, TimeSpan.FromSeconds(5)));
    }

    [TestMethod]
    public void WaitForResultDoesNotSwallowUnexpectedExceptions()
    {
        Task<ClipboardHistory> faulted = ClipboardHistoryReader.StartRead(
            static () => true,
            static () => Task.FromException<ClipboardHistory>(new ArgumentException("Unexpected failure.")));

        AggregateException error = Assert.ThrowsException<AggregateException>(
            () => ClipboardHistoryReader.WaitForResult(faulted, TimeSpan.FromSeconds(5)));
        Assert.IsInstanceOfType<ArgumentException>(error.InnerException);

        var fresh = new ClipboardHistory(ClipboardHistoryState.Read, ["after unexpected"]);
        Task<ClipboardHistory> next = ClipboardHistoryReader.StartRead(static () => true, () => Task.FromResult(fresh));
        Assert.AreSame(fresh, ClipboardHistoryReader.WaitForResult(next, TimeSpan.FromSeconds(5)));
    }

    [TestMethod]
    public void SingleFlightRejectsConcurrentReadUntilFirstCompletes()
    {
        using var started = new ManualResetEventSlim();
        var completion = new TaskCompletionSource<ClipboardHistory>(TaskCreationOptions.RunContinuationsAsynchronously);
        int secondStarted = 0;

        Task<ClipboardHistory> first = ClipboardHistoryReader.StartRead(
            static () => true,
            () =>
            {
                started.Set();
                return completion.Task;
            });

        try
        {
            Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(5)));

            Task<ClipboardHistory> overlapping = ClipboardHistoryReader.StartRead(
                static () => true,
                () =>
                {
                    Interlocked.Increment(ref secondStarted);
                    return Task.FromResult(new ClipboardHistory(ClipboardHistoryState.Read, ["should not run"]));
                });
            Assert.IsTrue(overlapping.IsCompleted);
            Assert.AreSame(ClipboardHistory.NotRead, ClipboardHistoryReader.WaitForResult(overlapping, TimeSpan.FromSeconds(5)));
            Assert.AreEqual(0, Volatile.Read(ref secondStarted));

            // Single-flight short-circuits before calling isEnabled() so a hung clipboard service cannot stall the worker.
            int enabledChecks = 0;
            Task<ClipboardHistory> disabledWhileBusy = ClipboardHistoryReader.StartRead(
                () =>
                {
                    Interlocked.Increment(ref enabledChecks);
                    return false;
                },
                () =>
                {
                    Interlocked.Increment(ref secondStarted);
                    return Task.FromResult(new ClipboardHistory(ClipboardHistoryState.Read, ["disabled"]));
                });
            Assert.IsTrue(disabledWhileBusy.IsCompleted);
            Assert.AreSame(ClipboardHistory.NotRead, ClipboardHistoryReader.WaitForResult(disabledWhileBusy, TimeSpan.FromSeconds(5)));
            Assert.AreEqual(0, Volatile.Read(ref enabledChecks));
            Assert.AreEqual(0, Volatile.Read(ref secondStarted));
        }
        finally
        {
            completion.TrySetResult(new ClipboardHistory(ClipboardHistoryState.Read, ["first"]));
        }

        Assert.AreEqual("first", ClipboardHistoryReader.WaitForResult(first, TimeSpan.FromSeconds(5)).Copies.Single());

        Task<ClipboardHistory> disabled = ClipboardHistoryReader.StartRead(
            static () => false,
            () =>
            {
                Interlocked.Increment(ref secondStarted);
                return Task.FromResult(new ClipboardHistory(ClipboardHistoryState.Read, ["disabled"]));
            });
        Assert.AreSame(ClipboardHistory.TurnedOff, ClipboardHistoryReader.WaitForResult(disabled, TimeSpan.FromSeconds(5)));
        Assert.AreEqual(0, Volatile.Read(ref secondStarted));

        var fresh = new ClipboardHistory(ClipboardHistoryState.Read, ["next"]);
        Task<ClipboardHistory> next = ClipboardHistoryReader.StartRead(static () => true, () => Task.FromResult(fresh));
        Assert.AreSame(fresh, ClipboardHistoryReader.WaitForResult(next, TimeSpan.FromSeconds(5)));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference ReadAndReleaseCopies(bool timesOut)
    {
        var history = new ClipboardHistory(ClipboardHistoryState.Read, [new string('x', 1024)]);
        var weak = new WeakReference(history);
        if (!timesOut)
        {
            Task<ClipboardHistory> task = ClipboardHistoryReader.StartRead(static () => true, () => Task.FromResult(history));
            Assert.AreSame(history, ClipboardHistoryReader.WaitForResult(task, TimeSpan.FromSeconds(5)));
            return weak;
        }

        using var started = new ManualResetEventSlim();
        var completion = new TaskCompletionSource<ClipboardHistory>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            Task<ClipboardHistory> task = ClipboardHistoryReader.StartRead(
                static () => true,
                () =>
                {
                    started.Set();
                    return completion.Task;
                });
            Assert.AreSame(ClipboardHistory.NotRead, ClipboardHistoryReader.WaitForResult(task, TimeSpan.Zero));
            Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(5)), "The read must start before its late completion is tested.");
        }
        finally
        {
            completion.TrySetResult(history);
        }

        return weak;
    }
}
