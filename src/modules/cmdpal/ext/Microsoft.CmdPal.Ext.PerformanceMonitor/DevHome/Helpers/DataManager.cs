// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.CmdPal.Ext.PerformanceMonitor;
using Timer = System.Timers.Timer;

namespace CoreWidgetProvider.Helpers;

internal sealed partial class DataManager : IDisposable
{
    // Pages and dock bands that show the same metric share its stats, so it's sampled at most once
    // per interval to keep one sample per second. The interval leaves room for timer jitter.
    internal const long MinimumSampleIntervalMilliseconds = 750;

    // The charts show the last minute. Sampling goes on for as long after the metric is hidden, so
    // a brief switch to another window doesn't leave a hole in the history.
    internal const long StopDelayMilliseconds = 60_000;

    // The charts can't show a hole, so a new sample would look as if it directly followed the old
    // ones. The limit leaves room for late samples on a busy system.
    internal const long MaximumHistoryGapMilliseconds = 5_000;

    private static readonly ConditionalWeakTable<object, SampleTimes> LastSampleTimes = new();

    private readonly SystemData _systemData = SystemData.Shared;
    private readonly DataType _dataType;
    private readonly Action _updateAction;

    // Shared with every other view of the metric. The first sample creates it.
    private readonly Lazy<ISampledStats> _stats;
    private readonly Func<long> _clock;
    private readonly double _interval;

    // Guards the timer and its stop time.
    private readonly Lock _timerLock = new();
    private Timer? _updateTimer;

    // Null while the metric is visible.
    private long? _stopTime;
    private bool _updateFailureLogged;

    private const int OneSecondInMilliseconds = 1000;

    public DataManager(DataType type, Action updateWidget)
        : this(type, updateWidget, SystemData.Shared.GetStats(type), GetMilliseconds, OneSecondInMilliseconds)
    {
    }

    internal DataManager(DataType type, Action updateWidget, Lazy<ISampledStats> stats, Func<long> clock, double interval)
    {
        _dataType = type;
        _updateAction = updateWidget;
        _stats = stats;
        _clock = clock;
        _interval = interval;
    }

    internal bool IsSampling
    {
        get
        {
            lock (_timerLock)
            {
                return _updateTimer is not null;
            }
        }
    }

    // Environment.TickCount64 leaves out the time the PC was asleep, which is a gap too.
    internal static long GetMilliseconds() => (long)Stopwatch.GetElapsedTime(0).TotalMilliseconds;

    /// <summary>Samples <paramref name="stats"/> if it's due. Call it under the stats lock.</summary>
    internal static void Sample(ISampledStats stats, long nowMilliseconds)
    {
        // A failed read adds nothing to the history, so it's part of the gap.
        if (!ShouldSample(stats, nowMilliseconds) || !stats.GetData())
        {
            return;
        }

        // Rates in a sample after a gap are averages over the whole gap. Keep it only as the
        // baseline for the next one.
        ClearStaleHistory(stats, nowMilliseconds);
        GetSampleTimes(stats).LastSample = nowMilliseconds;
    }

    /// <summary>
    /// Clears the history if <paramref name="stats"/> has had no new sample for a while. Call it
    /// under the stats lock.
    /// </summary>
    private static void ClearStaleHistory(ISampledStats stats, long nowMilliseconds)
    {
        // Pages and dock bands share the sample time, so one that kept sampling also keeps the history.
        if (GetSampleTimes(stats).LastSample is { } lastSample
            && nowMilliseconds - lastSample > MaximumHistoryGapMilliseconds)
        {
            stats.ClearHistory();
        }
    }

    /// <summary>
    /// Returns whether <paramref name="stats"/> is due for a sample, and if so records
    /// <paramref name="nowMilliseconds"/> as the time of the attempt. Call it under the stats lock.
    /// </summary>
    internal static bool ShouldSample(object stats, long nowMilliseconds)
    {
        var times = GetSampleTimes(stats);
        if (nowMilliseconds - times.LastAttempt < MinimumSampleIntervalMilliseconds)
        {
            return false;
        }

        times.LastAttempt = nowMilliseconds;
        return true;
    }

    private static SampleTimes GetSampleTimes(object stats) => LastSampleTimes.GetValue(stats, static _ => new SampleTimes());

    private void Update(Timer timer)
    {
        if (!ShouldContinue(timer))
        {
            return;
        }

        var firstUpdateBlockSuffix = GetFirstUpdateBlockSuffix();
        var isTracked = firstUpdateBlockSuffix is not null && PerformanceMonitorCommandsProvider.CrashSentinel.BeginBlock(firstUpdateBlockSuffix);

        try
        {
            var stats = _stats.Value;
            lock (stats)
            {
                Sample(stats, _clock());
            }

            if (isTracked)
            {
                PerformanceMonitorCommandsProvider.CrashSentinel.CompleteBlock(firstUpdateBlockSuffix!);
            }

            if (IsVisible(timer))
            {
                _updateAction();
            }
        }
        catch (Exception ex)
        {
            if (isTracked)
            {
                PerformanceMonitorCommandsProvider.CrashSentinel.CancelBlock(firstUpdateBlockSuffix!);
            }

            lock (_timerLock)
            {
                if (_updateTimer == timer)
                {
                    StopTimer();
                }
            }

            if (!_updateFailureLogged)
            {
                _updateFailureLogged = true;
                Microsoft.CmdPal.Common.CoreLogger.LogError($"Unexpected exception while updating performance monitor data for {_dataType}. Timer stopped.", ex);
            }
        }
    }

    private bool ShouldContinue(Timer timer)
    {
        lock (_timerLock)
        {
            // A queued tick may belong to an earlier activation.
            if (_updateTimer != timer)
            {
                return false;
            }

            if (_stopTime is not { } stopTime || _clock() < stopTime)
            {
                return true;
            }

            StopTimer();
            return false;
        }
    }

    private bool IsVisible(Timer timer)
    {
        lock (_timerLock)
        {
            return _updateTimer == timer && _stopTime is null;
        }
    }

    // Call it under the timer lock.
    private void StopTimer()
    {
        _updateTimer?.Dispose();
        _updateTimer = null;
        _stopTime = null;
    }

    private string? GetFirstUpdateBlockSuffix()
    {
        return _dataType switch
        {
            DataType.CPU => "CPU.FirstUpdate",
            DataType.GPU => "GPU.FirstUpdate",
            DataType.Memory => "Memory.FirstUpdate",
            DataType.Network => "Network.FirstUpdate",
            DataType.Disk => "Disk.FirstUpdate",
            DataType.Battery => "Battery.FirstUpdate",
            _ => null,
        };
    }

    internal MemoryStats GetMemoryStats()
    {
        lock (_systemData.MemoryStats)
        {
            return _systemData.MemoryStats;
        }
    }

    internal NetworkStats GetNetworkStats()
    {
        lock (_systemData.NetworkStats)
        {
            return _systemData.NetworkStats;
        }
    }

    internal DiskStats GetDiskStats()
    {
        lock (_systemData.DiskStats)
        {
            return _systemData.DiskStats;
        }
    }

    internal GPUStats GetGPUStats()
    {
        lock (_systemData.GPUStats)
        {
            return _systemData.GPUStats;
        }
    }

    internal CPUStats GetCPUStats()
    {
        lock (_systemData.CpuStats)
        {
            return _systemData.CpuStats;
        }
    }

    internal BatteryStats GetBatteryStats()
    {
        lock (_systemData.BatteryStats)
        {
            return _systemData.BatteryStats;
        }
    }

    /// <summary>Starts sampling, or continues it if the metric was hidden only briefly.</summary>
    public void Start()
    {
        // The page publishes its chart right after this, so old samples have to go first. They can
        // be another view's. Creating the counters is slow, and new ones have nothing stale.
        if (_stats.IsValueCreated)
        {
            var stats = _stats.Value;
            lock (stats)
            {
                ClearStaleHistory(stats, _clock());
            }
        }

        Timer timer;
        lock (_timerLock)
        {
            // Each activation has its own timer, so an update that began before the metric was
            // hidden can't stop this one if it fails late.
            StopTimer();
            timer = _updateTimer = CreateTimer();
        }

        ThreadPool.QueueUserWorkItem(Update, timer, preferLocal: false);
    }

    private Timer CreateTimer()
    {
        var timer = new Timer(_interval);
        timer.Elapsed += (_, _) => Update(timer);
        timer.Start();
        return timer;
    }

    /// <summary>Stops updating the widget now, and stops sampling after <see cref="StopDelayMilliseconds"/>.</summary>
    public void Stop()
    {
        lock (_timerLock)
        {
            if (_updateTimer is not null)
            {
                _stopTime ??= _clock() + StopDelayMilliseconds;
            }
        }
    }

    /// <summary>Stops sampling now.</summary>
    public void Dispose()
    {
        lock (_timerLock)
        {
            StopTimer();
        }
    }

    // A read can fail without an exception, so the last attempt isn't always the last sample.
    private sealed class SampleTimes
    {
        public long? LastAttempt { get; set; }

        public long? LastSample { get; set; }
    }
}
