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

    private Timer? _updateTimer;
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

    // Environment.TickCount64 leaves out the time the PC was asleep, which is a gap too.
    private static long GetMilliseconds() => (long)Stopwatch.GetElapsedTime(0).TotalMilliseconds;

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
        // A queued tick may belong to a visit that already ended.
        if (Volatile.Read(ref _updateTimer) != timer)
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

            if (Volatile.Read(ref _updateTimer) == timer)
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

            if (Interlocked.CompareExchange(ref _updateTimer, null, timer) == timer)
            {
                timer.Dispose();
            }

            if (!_updateFailureLogged)
            {
                _updateFailureLogged = true;
                Microsoft.CmdPal.Common.CoreLogger.LogError($"Unexpected exception while updating performance monitor data for {_dataType}. Timer stopped.", ex);
            }
        }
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

        var timer = new Timer(_interval);
        timer.Elapsed += (_, _) => Update(timer);
        if (Interlocked.CompareExchange(ref _updateTimer, timer, null) is not null)
        {
            timer.Dispose();
            return;
        }

        timer.Start();
        ThreadPool.QueueUserWorkItem(Update, timer, preferLocal: false);
    }

    public void Stop()
    {
        Interlocked.Exchange(ref _updateTimer, null)?.Dispose();
    }

    public void Dispose()
    {
        Stop();
    }

    // A read can fail without an exception, so the last attempt isn't always the last sample.
    private sealed class SampleTimes
    {
        public long? LastAttempt { get; set; }

        public long? LastSample { get; set; }
    }
}
