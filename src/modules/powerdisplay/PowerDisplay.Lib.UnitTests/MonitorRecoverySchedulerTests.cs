// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Common.Services;

namespace PowerDisplay.UnitTests;

[TestClass]
public class MonitorRecoverySchedulerTests
{
    [TestMethod]
    public void DefaultRetryDelays_SumToTenSeconds()
    {
        var total = MonitorRecoveryScheduler.Sum(MonitorRecoveryScheduler.DefaultRetryDelays);
        Assert.AreEqual(TimeSpan.FromSeconds(10), total);
        Assert.AreEqual(TimeSpan.FromSeconds(10), MonitorRecoveryScheduler.MaxRetryBudget);
        var expectedSeconds = new[] { 1d, 2d, 3d, 4d };
        CollectionAssert.AreEqual(
            expectedSeconds,
            MonitorRecoveryScheduler.DefaultRetryDelays.Select(d => d.TotalSeconds).ToArray());
    }

    [TestMethod]
    public void Constructor_ThrowsWhenDelaysExceedBudget()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            new MonitorRecoveryScheduler(
                (_, _) => Task.FromResult(true),
                new[] { TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(5) }));
    }

    [TestMethod]
    public async Task Start_StopsWhenAttemptResolves()
    {
        var delays = new List<TimeSpan>();
        var attempts = new List<int>();
        var scheduler = new MonitorRecoveryScheduler(
            (attempt, _) =>
            {
                attempts.Add(attempt);
                return Task.FromResult(attempt >= 2);
            },
            retryDelays: new[] { TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(30) },
            delayAsync: (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            },
            log: _ => { });

        await scheduler.Start();

        var expectedAttempts = new[] { 1, 2 };
        var expectedDelays = new[] { TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20) };
        CollectionAssert.AreEqual(expectedAttempts, attempts);
        CollectionAssert.AreEqual(expectedDelays, delays);
        Assert.IsFalse(scheduler.IsRunning);
    }

    [TestMethod]
    public async Task Start_ExhaustsBudgetWhenNeverResolved()
    {
        var attempts = 0;
        var logs = new List<string>();
        var scheduler = new MonitorRecoveryScheduler(
            (_, _) =>
            {
                attempts++;
                return Task.FromResult(false);
            },
            retryDelays: new[] { TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(2), TimeSpan.FromMilliseconds(3) },
            delayAsync: (_, _) => Task.CompletedTask,
            log: logs.Add);

        await scheduler.Start();

        Assert.AreEqual(3, attempts);
        Assert.IsTrue(logs.Exists(l => l.Contains("exhausted", StringComparison.OrdinalIgnoreCase)));
        Assert.IsFalse(scheduler.IsRunning);
    }

    [TestMethod]
    public async Task Cancel_DuringDelay_StopsFurtherAttempts()
    {
        var attempts = 0;
        var delayStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = new MonitorRecoveryScheduler(
            (_, _) =>
            {
                attempts++;
                return Task.FromResult(false);
            },
            retryDelays: new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2) },
            delayAsync: async (_, token) =>
            {
                delayStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            },
            log: _ => { });

        var run = scheduler.Start();
        await delayStarted.Task;
        scheduler.Cancel();
        await run;

        Assert.AreEqual(0, attempts);
        Assert.IsFalse(scheduler.IsRunning);
    }

    [TestMethod]
    public async Task Start_Again_CancelsPreviousSeries()
    {
        var firstDelay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var startCount = 0;
        var scheduler = new MonitorRecoveryScheduler(
            (_, _) =>
            {
                Interlocked.Increment(ref attempts);
                return Task.FromResult(true);
            },
            retryDelays: new[] { TimeSpan.FromMilliseconds(10) },
            delayAsync: async (_, token) =>
            {
                var index = Interlocked.Increment(ref startCount);
                if (index == 1)
                {
                    firstDelay.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, token);
                    }
                    catch (OperationCanceledException)
                    {
                        firstCancelled.TrySetResult();
                        throw;
                    }
                }
            },
            log: _ => { });

        var first = scheduler.Start();
        await firstDelay.Task;
        var second = scheduler.Start();
        await firstCancelled.Task;
        await first;
        await second;

        Assert.AreEqual(1, attempts);
    }

    [TestMethod]
    public async Task Dispose_CancelsRunningSeries()
    {
        var delayStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var scheduler = new MonitorRecoveryScheduler(
            (_, _) =>
            {
                attempts++;
                return Task.FromResult(false);
            },
            retryDelays: new[] { TimeSpan.FromSeconds(1) },
            delayAsync: async (_, token) =>
            {
                delayStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            },
            log: _ => { });

        var run = scheduler.Start();
        await delayStarted.Task;
        scheduler.Dispose();
        await run;

        Assert.AreEqual(0, attempts);
        Assert.ThrowsException<ObjectDisposedException>(() => scheduler.Start());
    }

    [TestMethod]
    public void DelayOrder_MatchesConfiguredSchedule()
    {
        var observed = new List<TimeSpan>();
        using var scheduler = new MonitorRecoveryScheduler(
            (_, _) => Task.FromResult(false),
            retryDelays: new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4) },
            delayAsync: (delay, _) =>
            {
                observed.Add(delay);
                return Task.CompletedTask;
            },
            log: _ => { });

        scheduler.Start().GetAwaiter().GetResult();

        var expectedOrder = new[] { 1d, 2d, 3d, 4d };
        CollectionAssert.AreEqual(
            expectedOrder,
            observed.Select(d => d.TotalSeconds).ToArray());
    }
}
