// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using CoreWidgetProvider.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.Ext.PerformanceMonitor.UnitTests;

[TestClass]
public class GPUStatsTests
{
    [TestMethod]
    public void GetGPUDisplayInfo_PreservesTheFullNameAndCachesAShortName()
    {
        const string fullName = "NVIDIA RTX A3000 Laptop GPU";
        using var stats = new GPUStats(new() { [1] = new(fullName, IsSoftware: false) }, [1]);

        var info = stats.GetGPUDisplayInfo(0);

        Assert.AreEqual(fullName, info.Name);
        Assert.AreEqual("RTX A3000", info.ShortName);
        Assert.AreEqual(1, info.AdapterCount);
        Assert.AreSame(info.ShortName, stats.GetGPUDisplayInfo(0).ShortName);
    }

    [TestMethod]
    public void GetGPUDisplayInfo_CountsHardwareWithoutActiveCounters()
    {
        using var stats = new GPUStats(
            new()
            {
                [1] = new("NVIDIA RTX A3000 Laptop GPU", IsSoftware: false),
                [2] = new("Intel(R) Iris(R) Xe Graphics", IsSoftware: false),
                [3] = new("Microsoft Basic Render Driver", IsSoftware: true),
            },
            [1]);

        var info = stats.GetGPUDisplayInfo(0);

        Assert.AreEqual(2, info.AdapterCount);
        Assert.AreEqual("RTX A3000", info.ShortName);
        Assert.AreEqual(0, stats.GetNextGPUIndex(0));
    }

    [TestMethod]
    public void GetGPUDisplayInfo_SoftwareRendererDoesNotTurnASingleGpuIntoMultipleGpus()
    {
        using var stats = new GPUStats(
            new()
            {
                [1] = new("NVIDIA RTX A3000 Laptop GPU", IsSoftware: false),
                [2] = new("Microsoft Basic Render Driver", IsSoftware: true),
            },
            [2, 1]);

        Assert.AreEqual(1, stats.GetGPUDisplayInfo(0).AdapterCount);
        Assert.AreEqual("RTX A3000", stats.GetGPUDisplayInfo(0).ShortName);
        Assert.AreEqual(0, stats.GetNextGPUIndex(0));
    }

    [TestMethod]
    public void GetGPUDisplayInfo_SoftwareOnlySystemHasOneDisplayableAdapter()
    {
        using var stats = new GPUStats(new() { [1] = new("Microsoft Basic Render Driver", IsSoftware: true) }, [1]);

        Assert.AreEqual(1, stats.GetGPUDisplayInfo(0).AdapterCount);
        Assert.AreEqual("Microsoft Basic Render Driver", stats.GetGPUDisplayInfo(0).Name);
    }

    [TestMethod]
    public void GetGPUDisplayInfo_MissingDxgiNamesUseDiscoveredAdaptersAndIndexedFallbacks()
    {
        using var stats = new GPUStats([], [1, 2]);

        Assert.AreEqual(2, stats.GetGPUDisplayInfo(0).AdapterCount);
        Assert.AreEqual("GPU 0", stats.GetGPUDisplayInfo(0).ShortName);
        Assert.AreEqual("GPU 1", stats.GetGPUDisplayInfo(1).ShortName);
    }

    [TestMethod]
    public void GetGPUDisplayInfo_DisambiguatesNamesThatBecomeIdenticalAfterShortening()
    {
        const string laptop = "NVIDIA GeForce RTX 4070 Laptop GPU";
        const string desktop = "NVIDIA GeForce RTX 4070";
        using var stats = new GPUStats(
            new()
            {
                [1] = new(laptop, IsSoftware: false),
                [2] = new(desktop, IsSoftware: false),
            },
            [1, 2]);

        Assert.AreEqual("RTX 4070 (0)", stats.GetGPUDisplayInfo(0).ShortName);
        Assert.AreEqual("RTX 4070 (1)", stats.GetGPUDisplayInfo(1).ShortName);
        Assert.AreEqual(laptop, stats.GetGPUDisplayInfo(0).Name);
        Assert.AreEqual(desktop, stats.GetGPUDisplayInfo(1).Name);
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(1)]
    public void GetGPUDisplayInfo_InvalidIndexHasNoModelName(int index)
    {
        using var stats = new GPUStats(new() { [1] = new("NVIDIA RTX A3000 Laptop GPU", IsSoftware: false) }, [1]);

        var info = stats.GetGPUDisplayInfo(index);

        Assert.AreEqual(string.Empty, info.Name);
        Assert.AreEqual(string.Empty, info.ShortName);
        Assert.AreEqual(1, info.AdapterCount);
    }

    [TestMethod]
    [DataRow("pid_1_luid_0x00000000_0x0001766D_phys_0_eng_0_engtype_3D", 0)]
    [DataRow("pid_1_luid_0x00000000_0x0001766D_phys_0_eng_1_engtype_Copy", 1)]
    [DataRow("pid_1_luid_0x00000000_0x0001766D_phys_0_eng_2_engtype_VideoDecode", 2)]
    [DataRow("pid_1_luid_0x00000000_0x0001766D_phys_0_eng_3_engtype_VideoEncode", 3)]
    [DataRow("pid_1_luid_0x00000000_0x0001766D_phys_0_eng_4_engtype_Compute_0", -1)]
    public void GetEngineType_RecognizesTheEnginesTheCardShows(string instanceName, int expected)
    {
        Assert.AreEqual(expected, GPUStats.GetEngineType(instanceName));
    }

    [TestMethod]
    public void ReduceEngineUsage_TakesTheBusiestEngineOfEachType()
    {
        var reduced = GPUStats.ReduceEngineUsage(new()
        {
            [(1, "0", 0)] = 30f,
            [(1, "5", 0)] = 55f,
            [(1, "1", 1)] = 4f,
            [(2, "0", 0)] = 140f,
        });

        Assert.AreEqual(2, reduced[1].Length);
        Assert.AreEqual(new GPUStats.EngineUsage(0, 55f), reduced[1][0]);
        Assert.AreEqual(new GPUStats.EngineUsage(1, 4f), reduced[1][1]);
        Assert.AreEqual(new GPUStats.EngineUsage(0, 100f), reduced[2][0]);
    }

    [TestMethod]
    public void ReduceAdapterUsage_TakesTheBusiestEngineOfAnyType()
    {
        var compute = GPUStats.GetEngineType("pid_1_luid_0x00000000_0x0001766D_phys_0_eng_4_engtype_Compute_0");
        var perEngineUsage = new Dictionary<(long Luid, string EngineId, int Type), float>
        {
            [(1, "0", 0)] = 3f,
            [(1, "1", 1)] = 4f,
            [(1, "3", 3)] = 20f,
            [(1, "4", compute)] = 85f,
            [(2, "0", 0)] = 140f,
        };

        var usage = GPUStats.ReduceAdapterUsage(perEngineUsage);
        var engines = GPUStats.ReduceEngineUsage(perEngineUsage);

        // Compute isn't a tile, but it's the busiest engine, so it sets the adapter's utilization.
        Assert.AreEqual(85f, usage[1]);
        Assert.AreEqual(100f, usage[2]);
        Assert.AreEqual(3, engines[1].Length);
        Assert.AreEqual(new GPUStats.EngineUsage(3, 20f), engines[1][2]);
    }

    [TestMethod]
    public void TryGetAdapterLuid_ReadsAdapterMemoryInstanceNames()
    {
        Assert.IsTrue(GPUStats.TryGetAdapterLuid("luid_0x00000001_0x0001766D_phys_0", out var luid));
        Assert.AreEqual((1L << 32) | 0x0001766D, luid);
        Assert.IsFalse(GPUStats.TryGetAdapterLuid("pid_1_luid_0x00000000_0x0001766D_phys_0", out _));
        Assert.IsFalse(GPUStats.TryGetAdapterLuid("luid", out _));
    }

    [TestMethod]
    public void GetGPUMemory_ReportsTheAdapterSizes()
    {
        using var stats = new GPUStats(new() { [1] = new("GPU", IsSoftware: false, DedicatedVideoMemory: 8, SharedSystemMemory: 16) }, [1]);

        var memory = stats.GetGPUMemory(0);

        Assert.AreEqual(8UL, memory.DedicatedTotal);
        Assert.AreEqual(16UL, memory.SharedTotal);
        Assert.AreEqual(default, stats.GetGPUMemory(1));
        Assert.AreEqual(0, stats.GetGPUEngines(0).Length);
    }

    [TestMethod]
    public void GetGPUEngineHistory_IsEmptyBeforeTheFirstSampleAndForUnknownEngines()
    {
        using var stats = new GPUStats(new() { [1] = new("GPU", IsSoftware: false) }, [1]);

        Assert.AreEqual(0, stats.GetGPUEngineHistory(0, 0).Length);
        Assert.AreEqual(0, stats.GetGPUEngineHistory(1, 0).Length);
        Assert.AreEqual(0, stats.GetGPUEngineHistory(0, GPUStats.EngineTypes.Length).Length);
        Assert.AreEqual(0, stats.GetGPUEngineHistory(-1, -1).Length);
    }

    [TestMethod]
    public void GetGPUTemperature_IsNotReadUntilACardRequestsIt()
    {
        var reads = 0;
        using var stats = new GPUStats(
            new() { [1] = new("NVIDIA GeForce RTX 4090", IsSoftware: false) },
            [1],
            _ =>
            {
                reads++;
                return 44.4f;
            });

        stats.UpdateTemperatures();

        Assert.AreEqual(0, reads);
        Assert.AreEqual("--", stats.GetGPUTemperature(0));
    }

    [TestMethod]
    public void GetGPUTemperature_ShowsEachAdaptersTemperatureWhileACardIsOpen()
    {
        using var stats = new GPUStats(
            new()
            {
                [1] = new("NVIDIA GeForce RTX 4090", IsSoftware: false),
                [2] = new("AMD Radeon(TM) Graphics", IsSoftware: false),
            },
            [1, 2],
            luid => luid == 1 ? 44.4f : 56f);

        stats.RequestDetails(true);
        stats.UpdateTemperatures();

        Assert.AreEqual("44 °C", stats.GetGPUTemperature(0));
        Assert.AreEqual("56 °C", stats.GetGPUTemperature(1));
    }

    [TestMethod]
    public void GetGPUTemperature_OneAdapterFailingDoesNotHideTheOthers()
    {
        var failing = false;
        using var stats = new GPUStats(
            new()
            {
                [1] = new("NVIDIA GeForce RTX 4090", IsSoftware: false),
                [2] = new("AMD Radeon(TM) Graphics", IsSoftware: false),
            },
            [1, 2],
            luid => luid == 1 && failing ? throw new InvalidOperationException("Driver call failed.") : luid == 1 ? 44.4f : 56f);

        stats.RequestDetails(true);
        stats.UpdateTemperatures();
        failing = true;
        stats.UpdateTemperatures();

        Assert.AreEqual("--", stats.GetGPUTemperature(0));
        Assert.AreEqual("56 °C", stats.GetGPUTemperature(1));
    }

    [TestMethod]
    public void GetGPUTemperature_IsForgottenWhenTheLastCardCloses()
    {
        using var stats = new GPUStats(new() { [1] = new("NVIDIA GeForce RTX 4090", IsSoftware: false) }, [1], _ => 44.4f);

        stats.RequestDetails(true);
        stats.RequestDetails(true);
        stats.UpdateTemperatures();
        stats.RequestDetails(false);
        stats.UpdateTemperatures();

        Assert.AreEqual("44 °C", stats.GetGPUTemperature(0));

        stats.RequestDetails(false);
        stats.UpdateTemperatures();

        Assert.AreEqual("--", stats.GetGPUTemperature(0));
    }

    [TestMethod]
    [DataRow(44.4f, 44.4)]
    [DataRow(0f, 0.0)]
    [DataRow(105f, 100.0)]
    public void GetGPUTemperaturePercent_FillsTheBarOnAZeroToOneHundredDegreeScale(float temperature, double expected)
    {
        using var stats = new GPUStats(new() { [1] = new("NVIDIA GeForce RTX 4090", IsSoftware: false) }, [1], _ => temperature);

        stats.RequestDetails(true);
        stats.UpdateTemperatures();

        Assert.AreEqual(expected, stats.GetGPUTemperaturePercent(0), 1e-4);
        Assert.AreEqual(0.0, stats.GetGPUTemperaturePercent(1));
    }

    [TestMethod]
    public void GetGPUTemperature_AdapterWithoutATemperatureShowsUnavailable()
    {
        using var stats = new GPUStats(new() { [1] = new("Microsoft Basic Render Driver", IsSoftware: true) }, [1], _ => 0f);

        stats.RequestDetails(true);
        stats.UpdateTemperatures();

        Assert.AreEqual("--", stats.GetGPUTemperature(0));
    }
}
