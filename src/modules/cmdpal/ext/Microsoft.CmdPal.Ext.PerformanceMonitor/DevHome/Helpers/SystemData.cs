// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.CmdPal.Ext.PerformanceMonitor;

namespace CoreWidgetProvider.Helpers;

internal sealed partial class SystemData
{
    public static SystemData Shared { get; } = new();

    private readonly Lazy<ISampledStats> _memoryStats = new(() => CreateGuarded("Memory.Initialize", static () => new MemoryStats()));
    private readonly Lazy<ISampledStats> _networkStats = new(() => CreateGuarded("Network.Initialize", static () => new NetworkStats()));
    private readonly Lazy<ISampledStats> _diskStats = new(() => CreateGuarded("Disk.Initialize", static () => new DiskStats()));
    private readonly Lazy<ISampledStats> _gpuStats = new(() => CreateGuarded("GPU.Initialize", static () => new GPUStats()));
    private readonly Lazy<ISampledStats> _cpuStats = new(() => CreateGuarded("CPU.Initialize", static () => new CPUStats()));
    private readonly Lazy<ISampledStats> _batteryStats = new(() => CreateGuarded("Battery.Initialize", static () => new BatteryStats()));

    public MemoryStats MemoryStats => (MemoryStats)_memoryStats.Value;

    public NetworkStats NetworkStats => (NetworkStats)_networkStats.Value;

    public DiskStats DiskStats => (DiskStats)_diskStats.Value;

    public GPUStats GPUStats => (GPUStats)_gpuStats.Value;

    public CPUStats CpuStats => (CPUStats)_cpuStats.Value;

    public BatteryStats BatteryStats => (BatteryStats)_batteryStats.Value;

    private SystemData()
    {
    }

    /// <summary>Gets the stats of one metric, without creating its counters until they're needed.</summary>
    public Lazy<ISampledStats> GetStats(DataType type) => type switch
    {
        DataType.CPU => _cpuStats,
        DataType.GPU => _gpuStats,
        DataType.Memory => _memoryStats,
        DataType.Network => _networkStats,
        DataType.Disk => _diskStats,
        DataType.Battery => _batteryStats,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    private static T CreateGuarded<T>(string blockSuffix, Func<T> factory)
    {
        var isTracked = PerformanceMonitorCommandsProvider.CrashSentinel.BeginBlock(blockSuffix);

        try
        {
            var value = factory();
            if (isTracked)
            {
                PerformanceMonitorCommandsProvider.CrashSentinel.CompleteBlock(blockSuffix);
            }

            return value;
        }
        catch
        {
            if (isTracked)
            {
                PerformanceMonitorCommandsProvider.CrashSentinel.CancelBlock(blockSuffix);
            }

            throw;
        }
    }
}
