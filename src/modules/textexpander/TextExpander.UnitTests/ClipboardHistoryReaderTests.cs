// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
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
        Assert.AreSame(fresh, ClipboardHistoryReader.Read(static () => true, () => Task.FromResult(fresh), TimeSpan.FromSeconds(5)));
    }

    [TestMethod]
    public void AFailedReadDoesNotBlockTheNextRead()
    {
        Assert.AreSame(
            ClipboardHistory.NotRead,
            ClipboardHistoryReader.Read(static () => true, static () => Task.FromException<ClipboardHistory>(new InvalidOperationException()), TimeSpan.FromSeconds(5)));

        var fresh = new ClipboardHistory(ClipboardHistoryState.Read, ["new copy"]);
        Assert.AreSame(fresh, ClipboardHistoryReader.Read(static () => true, () => Task.FromResult(fresh), TimeSpan.FromSeconds(5)));
    }

    [TestMethod]
    public void ReadSupportsCancellationAndUnexpectedExceptionsWithoutBlockingSubsequentReads()
    {
        Assert.AreEqual(TimeSpan.FromSeconds(2), ClipboardHistoryReader.DefaultTimeout);

        // Pre-cancelled token throws OperationCanceledException immediately without starting a read.
        using var preCanceled = new CancellationTokenSource();
        preCanceled.Cancel();
        int started = 0;
        Assert.ThrowsException<OperationCanceledException>(() => ClipboardHistoryReader.Read(
            static () => true,
            () =>
            {
                Interlocked.Increment(ref started);
                return Task.FromResult(new ClipboardHistory(ClipboardHistoryState.Read, ["copy"]));
            },
            TimeSpan.FromSeconds(5),
            preCanceled.Token));
        Assert.AreEqual(0, Volatile.Read(ref started));

        // Cancelling an in-flight read throws OperationCanceledException and releases the reader once the task completes.
        using var inFlightCancel = new CancellationTokenSource();
        using var taskStarted = new ManualResetEventSlim();
        var pending = new TaskCompletionSource<ClipboardHistory>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            Task<ClipboardHistory> readTask = Task.Run(() => ClipboardHistoryReader.Read(
                static () => true,
                () =>
                {
                    taskStarted.Set();
                    return pending.Task;
                },
                TimeSpan.FromSeconds(5),
                inFlightCancel.Token));
            Assert.IsTrue(taskStarted.Wait(TimeSpan.FromSeconds(5)));
            inFlightCancel.Cancel();
            Assert.ThrowsException<TaskCanceledException>(() => readTask.GetAwaiter().GetResult());
        }
        finally
        {
            pending.TrySetResult(new ClipboardHistory(ClipboardHistoryState.Read, ["late"]));
        }

        // Wait for the guarded read to clear _reading, then verify unexpected exceptions and COMException in isEnabled return NotRead.
        var recovered = new ClipboardHistory(ClipboardHistoryState.Read, ["after cancel"]);
        Assert.IsTrue(SpinWait.SpinUntil(
            () => ReferenceEquals(ClipboardHistoryReader.Read(static () => true, () => Task.FromResult(recovered), TimeSpan.FromSeconds(5)), recovered),
            TimeSpan.FromSeconds(5)));

        Assert.AreSame(
            ClipboardHistory.NotRead,
            ClipboardHistoryReader.Read(static () => throw Marshal.GetExceptionForHR(unchecked((int)0x80004005))!, () => Task.FromResult(recovered), TimeSpan.FromSeconds(5)));

        Assert.AreSame(
            ClipboardHistory.NotRead,
            ClipboardHistoryReader.Read(static () => true, static () => Task.FromException<ClipboardHistory>(new ArgumentException("Unexpected")), TimeSpan.FromSeconds(5)));

        // StartReadAsync reports TurnedOff when disabled and works cleanly afterwards.
        Assert.AreSame(
            ClipboardHistory.TurnedOff,
            ClipboardHistoryReader.StartReadAsync(static () => false, () => Task.FromResult(recovered)).GetAwaiter().GetResult());
        Assert.AreSame(
            recovered,
            ClipboardHistoryReader.StartReadAsync(static () => true, () => Task.FromResult(recovered)).GetAwaiter().GetResult());
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference ReadAndReleaseCopies(bool timesOut)
    {
        var history = new ClipboardHistory(ClipboardHistoryState.Read, [new string('x', 1024)]);
        var weak = new WeakReference(history);
        if (!timesOut)
        {
            Assert.AreSame(history, ClipboardHistoryReader.Read(static () => true, () => Task.FromResult(history), TimeSpan.FromSeconds(5)));
            return weak;
        }

        using var started = new ManualResetEventSlim();
        var completion = new TaskCompletionSource<ClipboardHistory>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            Assert.AreSame(
                ClipboardHistory.NotRead,
                ClipboardHistoryReader.Read(
                    static () => true,
                    () =>
                    {
                        started.Set();
                        return completion.Task;
                    },
                    TimeSpan.Zero));
            Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(5)), "The read must start before its late completion is tested.");
        }
        finally
        {
            completion.TrySetResult(history);
        }

        return weak;
    }
}
