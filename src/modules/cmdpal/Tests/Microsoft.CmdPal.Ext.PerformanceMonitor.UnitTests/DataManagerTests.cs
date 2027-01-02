// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CoreWidgetProvider.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.Ext.PerformanceMonitor.UnitTests;

[TestClass]
public class DataManagerTests
{
    [TestMethod]
    public void FirstRequestSamples()
    {
        Assert.IsTrue(DataManager.ShouldSample(new object(), 5_000));
    }

    [TestMethod]
    public void SecondTimerInTheSameSecondDoesNotSampleAgain()
    {
        var stats = new object();

        Assert.IsTrue(DataManager.ShouldSample(stats, 10_000));
        Assert.IsFalse(DataManager.ShouldSample(stats, 10_400));
        Assert.IsTrue(DataManager.ShouldSample(stats, 11_000));
        Assert.IsFalse(DataManager.ShouldSample(stats, 11_400));
    }

    [TestMethod]
    public void LateTimerTickStillSamples()
    {
        var stats = new object();

        Assert.IsTrue(DataManager.ShouldSample(stats, 20_000));
        Assert.IsTrue(DataManager.ShouldSample(stats, 21_200));
        Assert.IsTrue(DataManager.ShouldSample(stats, 22_000));
    }

    [TestMethod]
    public void EachStatsObjectHasItsOwnSchedule()
    {
        var cpu = new object();
        var memory = new object();

        Assert.IsTrue(DataManager.ShouldSample(cpu, 30_000));
        Assert.IsTrue(DataManager.ShouldSample(memory, 30_100));
    }

    [TestMethod]
    public void SampleAfterAGapIsOnlyTheBaselineForANewHistory()
    {
        var stats = new FakeStats();
        DataManager.Sample(stats, 1_000);
        DataManager.Sample(stats, 2_000);

        DataManager.Sample(stats, 600_000);
        Assert.AreEqual(0, stats.History.Length);

        DataManager.Sample(stats, 601_000);
        Assert.AreEqual(4, stats.History.Single());
    }

    [TestMethod]
    public void LateSampleKeepsTheHistory()
    {
        var stats = new FakeStats();
        DataManager.Sample(stats, 1_000);
        DataManager.Sample(stats, 1_000 + DataManager.MaximumHistoryGapMilliseconds);

        Assert.AreEqual(2, stats.History.Length);
    }

    [TestMethod]
    public void HiddenMetricIsSampledForOneMoreMinuteWithoutUpdatingTheWidget()
    {
        using var view = new TestView(new FakeStats());
        view.Manager.Start();
        view.WaitForSamples(1);
        WaitFor(() => view.Updates > 0);

        view.Manager.Stop();
        view.Advance(1_000);
        var updates = view.Updates;
        for (var second = 2; second < 60; second++)
        {
            view.Advance(1_000);
        }

        Assert.AreEqual(60, view.Stats.History.Length);
        Assert.AreEqual(updates, view.Updates);

        view.Clock = DataManager.StopDelayMilliseconds;
        WaitFor(() => !view.Manager.IsSampling);
    }

    [TestMethod]
    public void ReturningWithinTheDelayKeepsSamplingAndTheHistory()
    {
        using var view = new TestView(new FakeStats());
        view.Manager.Start();
        view.WaitForSamples(1);
        view.Manager.Stop();
        view.Advance(1_000);

        view.Manager.Start();
        var updates = view.Updates;
        WaitFor(() => view.Updates > updates);

        // Go past the time at which the earlier Stop would have ended the sampling.
        while (view.Clock <= DataManager.StopDelayMilliseconds + 4_000)
        {
            view.Advance(4_000);
        }

        Assert.IsTrue(view.Manager.IsSampling);
        Assert.AreEqual(view.Stats.Samples, view.Stats.History.Length);
    }

    [TestMethod]
    public void ReturningAfterTheDelayClearsTheHistoryBeforeTheNextSample()
    {
        using var view = new TestView(new FakeStats());
        view.Manager.Start();
        view.WaitForSamples(1);
        view.Manager.Stop();
        view.RunUntilStopped();
        var samples = view.Stats.Samples;

        // The page publishes its chart as soon as Start returns, even if the sample is slow.
        using var release = new ManualResetEventSlim();
        view.Stats.Sampling = () => release.Wait(TimeSpan.FromSeconds(10));
        view.Clock = 600_000;
        try
        {
            view.Manager.Start();
            Assert.AreEqual(0, view.Stats.History.Length);
        }
        finally
        {
            view.Stats.Sampling = null;
            release.Set();
        }

        WaitFor(() => view.Stats.Samples == samples + 1 && view.Stats.History.Length == 0);
        view.Advance(1_000);
        Assert.AreEqual(1, view.Stats.History.Length);
    }

    [TestMethod]
    public void HistoryThatADockBandKeptCurrentSurvivesAReturnToThePage()
    {
        var stats = new FakeStats();
        using var page = new TestView(stats);
        using var band = new TestView(stats);
        page.Manager.Start();
        page.WaitForSamples(1);
        page.Manager.Stop();
        page.RunUntilStopped();

        // The band samples the same metric until the page comes back.
        band.Clock = page.Clock;
        band.Manager.Start();
        while (band.Clock < 80_000)
        {
            band.Advance(2_000);
        }

        var history = stats.History.Length;
        page.Clock = band.Clock;
        page.Manager.Start();

        Assert.IsTrue(history > 1);
        Assert.AreEqual(history, stats.History.Length);
    }

    [TestMethod]
    public void FirstReturnOfAnotherViewClearsTheHistoryBeforeTheNextSample()
    {
        var stats = new FakeStats();
        using var band = new TestView(stats);
        band.Manager.Start();
        band.WaitForSamples(1);
        band.Manager.Dispose();

        // This view has never sampled, but the history it shows is the band's.
        using var page = new TestView(stats);
        using var release = new ManualResetEventSlim();
        stats.Sampling = () => release.Wait(TimeSpan.FromSeconds(10));
        page.Clock = 600_000;
        try
        {
            page.Manager.Start();
            Assert.AreEqual(0, stats.History.Length);
        }
        finally
        {
            stats.Sampling = null;
            release.Set();
        }
    }

    [TestMethod]
    public void StartDoesNotWaitForTheCounters()
    {
        using var release = new ManualResetEventSlim();
        var stats = new Lazy<ISampledStats>(() =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return new FakeStats();
        });
        using var manager = new DataManager((DataType)(-1), () => { }, stats, () => 0, interval: 5);
        manager.Start();
        Assert.IsFalse(stats.IsValueCreated);

        release.Set();
        WaitFor(() => stats.IsValueCreated && ((FakeStats)stats.Value).Samples > 0);
    }

    [TestMethod]
    public void FailedUpdateStopsSampling()
    {
        using var view = new TestView(new FakeStats());
        view.Updating = () => throw new InvalidOperationException();
        view.Manager.Start();

        WaitFor(() => view.Updates > 0 && !view.Manager.IsSampling);
    }

    [TestMethod]
    public void LateFailureFromBeforeAReturnDoesNotStopSampling()
    {
        using var view = new TestView(new FakeStats());
        using var blocked = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        view.Updating = () =>
        {
            view.Updating = null;
            blocked.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            throw new InvalidOperationException();
        };
        view.Manager.Start();
        Assert.IsTrue(blocked.Wait(TimeSpan.FromSeconds(10)));

        view.Manager.Stop();
        view.Manager.Start();
        var updates = view.Updates;
        WaitFor(() => view.Updates > updates);

        release.Set();
        Assert.IsFalse(SpinWait.SpinUntil(() => !view.Manager.IsSampling, TimeSpan.FromMilliseconds(250)));
        view.Advance(1_000);
    }

    [TestMethod]
    public void DisposeStopsSamplingWithoutTheDelay()
    {
        using var view = new TestView(new FakeStats());
        view.Manager.Start();
        view.WaitForSamples(1);
        view.Manager.Stop();
        Assert.IsTrue(view.Manager.IsSampling);

        view.Manager.Dispose();
        Assert.IsFalse(view.Manager.IsSampling);
    }

    private static void WaitFor(Func<bool> condition) =>
        Assert.IsTrue(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)));

    /// <summary>A view of a metric, with a fast timer and a clock that only the test moves.</summary>
    private sealed partial class TestView : IDisposable
    {
        private long _clock;
        private int _updates;

        public TestView(FakeStats stats)
        {
            Stats = stats;

            // An undefined type keeps these samples out of the crash sentinel's saved state.
            Manager = new DataManager((DataType)(-1), Update, new Lazy<ISampledStats>(stats), () => Clock, interval: 5);
        }

        public Action Updating { get; set; }

        public FakeStats Stats { get; }

        public DataManager Manager { get; }

        public int Updates => Volatile.Read(ref _updates);

        public long Clock
        {
            get => Volatile.Read(ref _clock);
            set => Volatile.Write(ref _clock, value);
        }

        public void Advance(long milliseconds)
        {
            var samples = Stats.Samples;
            Clock += milliseconds;
            WaitForSamples(samples + 1);
        }

        // Moves the clock in steps that leave no gap in the history.
        public void RunUntilStopped()
        {
            while (Clock < DataManager.StopDelayMilliseconds - 5_000)
            {
                Advance(5_000);
            }

            Clock = DataManager.StopDelayMilliseconds;
            WaitFor(() => !Manager.IsSampling);
        }

        public void WaitForSamples(int count) => WaitFor(() => Stats.Samples >= count);

        public void Dispose() => Manager.Dispose();

        private void Update()
        {
            Interlocked.Increment(ref _updates);
            Updating?.Invoke();
        }
    }

    private sealed class FakeStats : ISampledStats
    {
        private readonly Lock _lock = new();
        private readonly List<int> _history = [];
        private int _samples;

        public Action Sampling { get; set; }

        public int Samples
        {
            get
            {
                lock (_lock)
                {
                    return _samples;
                }
            }
        }

        public int[] History
        {
            get
            {
                lock (_lock)
                {
                    return [.. _history];
                }
            }
        }

        public bool GetData()
        {
            Sampling?.Invoke();
            lock (_lock)
            {
                _history.Add(++_samples);
            }

            return true;
        }

        public void ClearHistory()
        {
            lock (_lock)
            {
                _history.Clear();
            }
        }
    }
}
