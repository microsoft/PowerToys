// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Common.Drivers;
using PowerDisplay.Common.Drivers.DDC;
using PowerDisplay.Common.Interfaces;
using PowerDisplay.Common.Models;
using PowerDisplay.Models;
using PHYSICAL_MONITOR = PowerDisplay.Common.Drivers.PhysicalMonitor;

namespace PowerDisplay.UnitTests;

/// <summary>
/// Covers duplicated-display physical-monitor matching (<see cref="PhysicalMonitorMatcher"/>) and
/// the end-to-end two-phase discovery pipeline in <see cref="DdcCiController.DiscoverMonitorsForSourceAsync"/>.
/// </summary>
[TestClass]
public sealed class PhysicalMonitorMatchingTests
{
    private const string InterfaceSuffix = "#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    private const string HpZ32Id = @"\\?\DISPLAY#HPN34F4#5&11111111&0&UID100";
    private const string NanoKvmId = @"\\?\DISPLAY#KVM0001#5&22222222&0&UID200";
    private const string DellU2722DId = @"\\?\DISPLAY#DELD1A8#5&33333333&0&UID300";
    private const string DellU3011Id = @"\\?\DISPLAY#DEL4061#5&44444444&0&UID400";
    private const string BuiltInPanelId = @"\\?\DISPLAY#BOE0900#4&55555555&0&UID500";
    private const string BlacklistedId = @"\\?\DISPLAY#GSM7714#5&66666666&0&UID600";
    private const string AsusUnit1Id = @"\\?\DISPLAY#AUS28A1#5&77777777&0&UID701";
    private const string AsusUnit2Id = @"\\?\DISPLAY#AUS28A1#5&77777777&0&UID702";

    [TestMethod]
    [DataRow("HP Z32", "HP Z32")]
    [DataRow("HPZ32", "HP Z32")]
    [DataRow("HP_Z32", "HP-Z32")]
    public void EvaluateModelMatch_ExactNormalizedCases(string model, string friendlyName)
    {
        Assert.AreEqual(ModelMatchQuality.ExactNormalized, PhysicalMonitorMatcher.EvaluateModelMatch(model, friendlyName));
    }

    [TestMethod]
    [DataRow("Z32", "HP Z32")]
    [DataRow("HP Z32 4k", "HP Z32")]
    [DataRow("U2722D", "DELL U2722D")]
    [DataRow("PD3220U", "BenQ PD3220U")]
    [DataRow("GIGABYTE", "Gigabyte M32U")]
    public void EvaluateModelMatch_TokenContainedCases(string model, string friendlyName)
    {
        Assert.AreEqual(ModelMatchQuality.TokenContained, PhysicalMonitorMatcher.EvaluateModelMatch(model, friendlyName));
    }

    [TestMethod]
    [DataRow("U2722D", "DELL U2722DE")]
    [DataRow("A", "ASUS VG28UQL1A")]
    [DataRow("Monitor", "Generic Monitor")]
    [DataRow("LCD", "LCD Display")]
    [DataRow("", "HP Z32")]
    [DataRow("HP Z32", "")]
    public void EvaluateModelMatch_RejectsPartialAndGenericCases(string model, string friendlyName)
    {
        Assert.AreEqual(ModelMatchQuality.None, PhysicalMonitorMatcher.EvaluateModelMatch(model, friendlyName));
    }

    [TestMethod]
    public void MatchBeforeProbe_UniqueDriverDescriptions_MatchesWithoutI2C()
    {
        var targets = new[]
        {
            Target(HpZ32Id, "HP Z32", @"\\.\DISPLAY2", 1),
            Target(NanoKvmId, "NanoKVM-Pro", @"\\.\DISPLAY2", 2),
        };
        var rawSlots = new[]
        {
            new PhysicalMonitorSlot(0, new IntPtr(202), "Generic PnP Monitor"),
            new PhysicalMonitorSlot(1, new IntPtr(101), "HP Z32"),
        };
        var gdiDevices = new[]
        {
            new GdiDisplayDeviceInfo(0, NanoKvmId, "Generic PnP Monitor"),
            new GdiDisplayDeviceInfo(1, HpZ32Id, "HP Z32"),
        };

        var result = PhysicalMonitorMatcher.MatchBeforeProbe(rawSlots, targets, gdiDevices, topologyComplete: true);

        Assert.IsFalse(result.BlockedByUnresolvedBlacklist);
        Assert.AreEqual(0, result.UnmatchedSlotIndices.Count);
        Assert.AreEqual(0, result.UnmatchedTargetIndices.Count);
        Assert.AreEqual(1, result.Matches.Single(m => m.TargetIndex == 0).SlotIndex);
        Assert.AreEqual(0, result.Matches.Single(m => m.TargetIndex == 1).SlotIndex);
    }

    [TestMethod]
    public void MatchBeforeProbe_NullSlot_DoesNotMatchGenericDescriptionInStage1()
    {
        var targets = new[]
        {
            Target(HpZ32Id, "HP Z32", @"\\.\DISPLAY2", 1),
            Target(NanoKvmId, "NanoKVM-Pro", @"\\.\DISPLAY2", 2),
        };
        var rawSlots = new[]
        {
            new PhysicalMonitorSlot(0, IntPtr.Zero, string.Empty),
            new PhysicalMonitorSlot(1, new IntPtr(101), "Generic PnP Monitor"),
        };
        var gdiDevices = new[]
        {
            new GdiDisplayDeviceInfo(0, HpZ32Id, "HP Z32"),
            new GdiDisplayDeviceInfo(1, NanoKvmId, "Generic PnP Monitor"),
        };

        var result = PhysicalMonitorMatcher.MatchBeforeProbe(rawSlots, targets, gdiDevices, topologyComplete: true);

        Assert.AreEqual(0, result.Matches.Count, "A NULL slot must prevent generic-description Stage 1 matches.");
        Assert.AreEqual(2, result.UnmatchedSlotIndices.Count);
    }

    [TestMethod]
    public void MatchBeforeProbe_UnresolvedBlacklistedTarget_SetsSafetyGate()
    {
        var targets = new[]
        {
            Target(HpZ32Id, "HP Z32", @"\\.\DISPLAY2", 1, DdcTargetDisposition.Eligible),
            Target(BlacklistedId, "LG Ultra", @"\\.\DISPLAY2", 2, DdcTargetDisposition.Blacklisted),
        };
        var rawSlots = new[]
        {
            new PhysicalMonitorSlot(0, new IntPtr(101), "Generic PnP Monitor"),
            new PhysicalMonitorSlot(1, new IntPtr(202), "Generic PnP Monitor"),
        };

        var result = PhysicalMonitorMatcher.MatchBeforeProbe(
            rawSlots,
            targets,
            Array.Empty<GdiDisplayDeviceInfo>(),
            topologyComplete: true);

        Assert.IsTrue(result.BlockedByUnresolvedBlacklist);
        Assert.AreEqual(0, result.Matches.Count);
    }

    [TestMethod]
    public void MatchBeforeProbe_BlacklistedTargetIsolatedByUniqueDescription_AllowsSafeTarget()
    {
        var targets = new[]
        {
            Target(HpZ32Id, "HP Z32", @"\\.\DISPLAY2", 1, DdcTargetDisposition.Eligible),
            Target(BlacklistedId, "LG Blacklisted", @"\\.\DISPLAY2", 2, DdcTargetDisposition.Blacklisted),
        };
        var rawSlots = new[]
        {
            new PhysicalMonitorSlot(0, new IntPtr(202), "LG Blacklisted"),
            new PhysicalMonitorSlot(1, new IntPtr(101), "Generic PnP Monitor"),
        };
        var gdiDevices = new[]
        {
            new GdiDisplayDeviceInfo(0, BlacklistedId, "LG Blacklisted"),
            new GdiDisplayDeviceInfo(1, HpZ32Id, "Generic PnP Monitor"),
        };

        var result = PhysicalMonitorMatcher.MatchBeforeProbe(rawSlots, targets, gdiDevices, topologyComplete: true);

        Assert.IsFalse(result.BlockedByUnresolvedBlacklist);
        Assert.AreEqual(1, result.Matches.Single(m => m.TargetIndex == 0).SlotIndex);
        Assert.AreEqual(0, result.Matches.Single(m => m.TargetIndex == 1).SlotIndex);
    }

    [TestMethod]
    public void MatchAfterProbe_ExactMatchUnblocksChainedTokenMatch()
    {
        var targets = new[]
        {
            Target(DellU2722DId, "DELL U2722D", @"\\.\DISPLAY2", 1),
            Target(DellU3011Id, "DELL U3011", @"\\.\DISPLAY2", 2),
        };
        var rawSlots = new[]
        {
            new PhysicalMonitorSlot(0, new IntPtr(101), "Generic PnP Monitor"),
            new PhysicalMonitorSlot(1, new IntPtr(202), "Generic PnP Monitor"),
        };
        var preProbe = PhysicalMonitorMatcher.MatchBeforeProbe(
            rawSlots,
            targets,
            Array.Empty<GdiDisplayDeviceInfo>(),
            topologyComplete: true);

        // Slot 1 matches Target 0 exactly; once Target 0 is claimed, Slot 0's brand-only "DELL"
        // uniquely matches remaining Target 1 without falling back to enumeration order.
        var probedModels = new Dictionary<int, string?>
        {
            [0] = "DELL",
            [1] = "DELL U2722D",
        };

        var result = PhysicalMonitorMatcher.MatchAfterProbe(
            preProbe,
            rawSlots,
            targets,
            probedModels,
            topologyComplete: true);

        Assert.IsFalse(result.UsedFallbackOrdering);
        var match0 = result.Matches.Single(m => m.SlotIndex == 1);
        Assert.AreEqual(0, match0.TargetIndex);
        Assert.AreEqual(PhysicalMonitorMatchReason.CapabilitiesModelExact, match0.Reason);

        var match1 = result.Matches.Single(m => m.SlotIndex == 0);
        Assert.AreEqual(1, match1.TargetIndex);
        Assert.AreEqual(PhysicalMonitorMatchReason.CapabilitiesModelTokens, match1.Reason);
    }

    [TestMethod]
    public void MatchAfterProbe_IdenticalModels_FallsBackToGdiEnumerationOrder()
    {
        var targets = new[]
        {
            Target(AsusUnit1Id, "VG28UQL1A", @"\\.\DISPLAY2", 1),
            Target(AsusUnit2Id, "VG28UQL1A", @"\\.\DISPLAY2", 2),
        };
        var rawSlots = new[]
        {
            new PhysicalMonitorSlot(0, new IntPtr(202), "Generic PnP Monitor"),
            new PhysicalMonitorSlot(1, new IntPtr(101), "Generic PnP Monitor"),
        };
        var gdiDevices = new[]
        {
            new GdiDisplayDeviceInfo(0, AsusUnit2Id, "Generic PnP Monitor"),
            new GdiDisplayDeviceInfo(1, AsusUnit1Id, "Generic PnP Monitor"),
        };

        var preProbe = PhysicalMonitorMatcher.MatchBeforeProbe(rawSlots, targets, gdiDevices, topologyComplete: true);
        var probedModels = new Dictionary<int, string?>
        {
            [0] = "VG28UQL1A",
            [1] = "VG28UQL1A",
        };

        var result = PhysicalMonitorMatcher.MatchAfterProbe(preProbe, rawSlots, targets, probedModels, topologyComplete: true);

        Assert.IsTrue(result.UsedFallbackOrdering);
        Assert.AreEqual(1, result.Matches.Single(m => m.SlotIndex == 0).TargetIndex);
        Assert.AreEqual(0, result.Matches.Single(m => m.SlotIndex == 1).TargetIndex);
        Assert.IsTrue(result.Matches.All(m => m.Reason == PhysicalMonitorMatchReason.FallbackGdiDeviceOrder));
    }

    [TestMethod]
    public void MatchBeforeProbe_PartialGdiDeviceList_DoesNotFalselyMatchDuplicateDescription()
    {
        var targets = new[]
        {
            Target(AsusUnit1Id, "VG28UQL1A", @"\\.\DISPLAY2", 1),
            Target(AsusUnit2Id, "VG28UQL1A", @"\\.\DISPLAY2", 2),
        };
        var rawSlots = new[]
        {
            new PhysicalMonitorSlot(0, new IntPtr(101), "VG28UQL1A"),
            new PhysicalMonitorSlot(1, new IntPtr(202), "Generic PnP Monitor"),
        };

        // Only one of the two identical targets appeared in EnumDisplayDevicesW; Stage 1a must
        // not treat that partial GDI list as a unique match.
        var partialGdiDevices = new[]
        {
            new GdiDisplayDeviceInfo(0, AsusUnit1Id, "VG28UQL1A"),
        };

        var result = PhysicalMonitorMatcher.MatchBeforeProbe(
            rawSlots,
            targets,
            partialGdiDevices,
            topologyComplete: true);

        Assert.AreEqual(0, result.Matches.Count);
    }

    [TestMethod]
    public void MatchAfterProbe_IncompleteTopology_SkipsEliminationAndMarksFallback()
    {
        var targets = new[]
        {
            Target(HpZ32Id, "HP Z32", @"\\.\DISPLAY2", 1),
            Target(NanoKvmId, "NanoKVM-Pro", @"\\.\DISPLAY2", 2),
        };
        var rawSlots = new[]
        {
            new PhysicalMonitorSlot(0, new IntPtr(202), "Generic PnP Monitor"),
            new PhysicalMonitorSlot(1, new IntPtr(101), "Generic PnP Monitor"),
        };

        var preProbe = PhysicalMonitorMatcher.MatchBeforeProbe(
            rawSlots,
            targets,
            Array.Empty<GdiDisplayDeviceInfo>(),
            topologyComplete: false);

        var probedModels = new Dictionary<int, string?>
        {
            [0] = null,
            [1] = "HP Z32",
        };

        var result = PhysicalMonitorMatcher.MatchAfterProbe(
            preProbe,
            rawSlots,
            targets,
            probedModels,
            topologyComplete: false);

        Assert.AreEqual(PhysicalMonitorMatchReason.CapabilitiesModelExact, result.Matches.Single(m => m.SlotIndex == 1).Reason);
        Assert.AreEqual(0, result.Matches.Single(m => m.SlotIndex == 1).TargetIndex);
        Assert.AreNotEqual(PhysicalMonitorMatchReason.Elimination, result.Matches.Single(m => m.SlotIndex == 0).Reason);
        Assert.IsTrue(result.UsedFallbackOrdering);
    }

    [TestMethod]
    public async Task DiscoverMonitorsForSource_DuplicateReversedOrder_Issue53039_ListsZ32AndIgnoresNanoKvm()
    {
        var store = new PerMonitorKnownGoodStore();
        var hpHandle = new IntPtr(101);
        var kvmHandle = new IntPtr(202);
        var destroyedHandles = new List<IntPtr>();

        var reader = new HandleScriptedVcpReader
        {
            [(hpHandle, NativeConstants.VcpCodeBrightness)] = VcpReadAttempt.Success(72, 100),
        };

        using var controller = new DdcCiController(
            store,
            reader,
            (_, _) => Task.CompletedTask,
            handle => handle == hpHandle
                ? "(prot(monitor)type(lcd)model(HP Z32)cmds(01 02 03)vcp(10)mccs_ver(2.2))"
                : null,
            handle => destroyedHandles.Add(handle));

        // QueryDisplayConfig path order: [HP Z32, NanoKVM-Pro],
        // while GetPhysicalMonitorsFromHMONITOR returns [NanoKVM, HP Z32].
        var targets = new[]
        {
            Target(HpZ32Id, "HP Z32", @"\\.\DISPLAY2", 1),
            Target(NanoKvmId, "NanoKVM-Pro", @"\\.\DISPLAY2", 2),
        };
        var rawPhysicals = new[]
        {
            Physical(kvmHandle, "Generic PnP Monitor"),
            Physical(hpHandle, "Generic PnP Monitor"),
        };

        var monitors = await controller.DiscoverMonitorsForSourceAsync(
            @"\\.\DISPLAY2",
            rawPhysicals,
            targets,
            Array.Empty<GdiDisplayDeviceInfo>(),
            topologyComplete: true,
            CancellationToken.None);

        Assert.AreEqual(1, monitors.Count);
        Assert.AreEqual("HP Z32", monitors[0].Name);
        Assert.AreEqual(HpZ32Id, monitors[0].Id);
        Assert.AreEqual(hpHandle, monitors[0].Handle);
        Assert.AreEqual(72, monitors[0].CurrentBrightness);

        CollectionAssert.Contains(destroyedHandles, kvmHandle);
        CollectionAssert.DoesNotContain(destroyedHandles, hpHandle);

        Assert.IsTrue(store.UpsertedMonitorIds.All(id => MonitorIdComparer.Equal(id, HpZ32Id)));
        Assert.IsFalse(store.UpsertedMonitorIds.Any(id => MonitorIdComparer.Equal(id, NanoKvmId)));
    }

    [TestMethod]
    public async Task DiscoverMonitorsForSource_MaxCompatibility_DelaysCacheAccessUntilIdentityResolved()
    {
        var store = new PerMonitorKnownGoodStore();
        store.Seed(HpZ32Id, new KnownGoodVcpFeature { Code = NativeConstants.VcpCodeBrightness, Current = 55, Maximum = 100 });

        var hpHandle = new IntPtr(101);
        var kvmHandle = new IntPtr(202);
        var destroyedHandles = new List<IntPtr>();

        var reader = new HandleScriptedVcpReader
        {
            [(hpHandle, NativeConstants.VcpCodeBrightness)] = VcpReadAttempt.Success(64, 100),
            [(kvmHandle, NativeConstants.VcpCodeBrightness)] = VcpReadAttempt.Failure(DdcErrorClassifier.ErrorGraphicsDdcCiVcpNotSupported),
            [(kvmHandle, NativeConstants.VcpCodeContrast)] = VcpReadAttempt.Failure(DdcErrorClassifier.ErrorGraphicsDdcCiVcpNotSupported),
            [(kvmHandle, NativeConstants.VcpCodeVolume)] = VcpReadAttempt.Failure(DdcErrorClassifier.ErrorGraphicsDdcCiVcpNotSupported),
        };

        using var controller = new DdcCiController(
            store,
            reader,
            (_, _) => Task.CompletedTask,
            handle => handle == hpHandle
                ? "(prot(monitor)type(lcd)model(Z32)vcp(10)mccs_ver(2.2))"
                : null,
            handle => destroyedHandles.Add(handle))
        {
            MaxCompatibilityMode = true,
        };

        var targets = new[]
        {
            Target(HpZ32Id, "HP Z32", @"\\.\DISPLAY2", 1),
            Target(NanoKvmId, "NanoKVM-Pro", @"\\.\DISPLAY2", 2),
        };
        var rawPhysicals = new[]
        {
            Physical(kvmHandle, "Generic PnP Monitor"),
            Physical(hpHandle, "Generic PnP Monitor"),
        };

        var monitors = await controller.DiscoverMonitorsForSourceAsync(
            @"\\.\DISPLAY2",
            rawPhysicals,
            targets,
            Array.Empty<GdiDisplayDeviceInfo>(),
            topologyComplete: true,
            CancellationToken.None);

        Assert.AreEqual(1, monitors.Count);
        Assert.AreEqual(HpZ32Id, monitors[0].Id);
        Assert.AreEqual(64, monitors[0].CurrentBrightness);
        Assert.AreEqual(0, store.GetKnownGoodFeatures(NanoKvmId).Count, "HP Z32 observations must never be persisted under NanoKVM-Pro's Id.");
        Assert.AreEqual(64, store.GetKnownGoodFeatures(HpZ32Id)[NativeConstants.VcpCodeBrightness].Current);
        CollectionAssert.Contains(destroyedHandles, kvmHandle);
    }

    [TestMethod]
    public async Task DiscoverMonitorsForSource_BlacklistedSiblingUnresolved_IssuesZeroI2cAndReleasesAllHandles()
    {
        var store = new PerMonitorKnownGoodStore();
        var safeHandle = new IntPtr(101);
        var blacklistedHandle = new IntPtr(202);
        var capCalls = new List<IntPtr>();
        var destroyedHandles = new List<IntPtr>();
        var reader = new HandleScriptedVcpReader();

        using var controller = new DdcCiController(
            store,
            reader,
            (_, _) => Task.CompletedTask,
            handle =>
            {
                capCalls.Add(handle);
                return "(prot(monitor)type(lcd)model(HP Z32)vcp(10)mccs_ver(2.2))";
            },
            handle => destroyedHandles.Add(handle));

        var targets = new[]
        {
            Target(HpZ32Id, "HP Z32", @"\\.\DISPLAY2", 1, DdcTargetDisposition.Eligible),
            Target(BlacklistedId, "LG Blacklisted", @"\\.\DISPLAY2", 2, DdcTargetDisposition.Blacklisted),
        };
        var rawPhysicals = new[]
        {
            Physical(blacklistedHandle, "Generic PnP Monitor"),
            Physical(safeHandle, "Generic PnP Monitor"),
        };

        var monitors = await controller.DiscoverMonitorsForSourceAsync(
            @"\\.\DISPLAY2",
            rawPhysicals,
            targets,
            Array.Empty<GdiDisplayDeviceInfo>(),
            topologyComplete: true,
            CancellationToken.None);

        Assert.AreEqual(0, monitors.Count);
        Assert.AreEqual(0, capCalls.Count, "Must never probe any unidentified handle when a blacklisted target shares the source.");
        Assert.AreEqual(0, reader.CallCount);
        CollectionAssert.AreEquivalent(new[] { blacklistedHandle, safeHandle }, destroyedHandles);
    }

    [TestMethod]
    public async Task DiscoverMonitorsForSource_WmiInternalPlusExternalDuplicate_EarlyStopsBeforeInternalProbe()
    {
        var store = new PerMonitorKnownGoodStore();
        var internalHandle = new IntPtr(101);
        var externalHandle = new IntPtr(202);
        var capCalls = new List<IntPtr>();
        var destroyedHandles = new List<IntPtr>();

        var reader = new HandleScriptedVcpReader
        {
            [(externalHandle, NativeConstants.VcpCodeBrightness)] = VcpReadAttempt.Success(80, 100),
        };

        using var controller = new DdcCiController(
            store,
            reader,
            (_, _) => Task.CompletedTask,
            handle =>
            {
                capCalls.Add(handle);
                return handle == externalHandle
                    ? "(prot(monitor)type(lcd)model(U2722D)vcp(10)mccs_ver(2.2))"
                    : null;
            },
            handle => destroyedHandles.Add(handle));

        var targets = new[]
        {
            Target(BuiltInPanelId, string.Empty, @"\\.\DISPLAY1", 1, DdcTargetDisposition.WmiClaimed),
            Target(DellU2722DId, "DELL U2722D", @"\\.\DISPLAY1", 2, DdcTargetDisposition.Eligible),
        };
        var rawPhysicals = new[]
        {
            Physical(internalHandle, "Generic PnP Monitor"),
            Physical(externalHandle, "Generic PnP Monitor"),
        };
        var gdiDevices = new[]
        {
            new GdiDisplayDeviceInfo(0, BuiltInPanelId, "Generic PnP Monitor"),
            new GdiDisplayDeviceInfo(1, DellU2722DId, "Generic PnP Monitor"),
        };

        var monitors = await controller.DiscoverMonitorsForSourceAsync(
            @"\\.\DISPLAY1",
            rawPhysicals,
            targets,
            gdiDevices,
            topologyComplete: true,
            CancellationToken.None);

        Assert.AreEqual(1, monitors.Count);
        Assert.AreEqual("DELL U2722D", monitors[0].Name);
        Assert.AreEqual(DellU2722DId, monitors[0].Id);
        Assert.AreEqual(externalHandle, monitors[0].Handle);
        CollectionAssert.AreEqual(new[] { externalHandle }, capCalls, "WMI internal panel handle should not be probed once the external display is uniquely identified.");
        CollectionAssert.AreEqual(new[] { internalHandle }, destroyedHandles);
    }

    [TestMethod]
    public async Task DiscoverMonitorsForSource_NullSlotAtIndex0_DoesNotShiftSlot1OntoTarget0()
    {
        var store = new PerMonitorKnownGoodStore();
        var hpHandle = new IntPtr(303);
        var destroyedHandles = new List<IntPtr>();

        var reader = new HandleScriptedVcpReader
        {
            [(hpHandle, NativeConstants.VcpCodeBrightness)] = VcpReadAttempt.Success(45, 100),
        };

        using var controller = new DdcCiController(
            store,
            reader,
            (_, _) => Task.CompletedTask,
            handle => handle == hpHandle
                ? "(prot(monitor)type(lcd)vcp(10)mccs_ver(2.2))"
                : null,
            handle => destroyedHandles.Add(handle));

        var targets = new[]
        {
            Target(NanoKvmId, "NanoKVM-Pro", @"\\.\DISPLAY2", 1),
            Target(HpZ32Id, "HP Z32", @"\\.\DISPLAY2", 2),
        };
        var rawPhysicals = new[]
        {
            Physical(IntPtr.Zero, string.Empty),
            Physical(hpHandle, "Generic PnP Monitor"),
        };
        var gdiDevices = new[]
        {
            new GdiDisplayDeviceInfo(0, NanoKvmId, "Generic PnP Monitor"),
            new GdiDisplayDeviceInfo(1, HpZ32Id, "Generic PnP Monitor"),
        };

        var monitors = await controller.DiscoverMonitorsForSourceAsync(
            @"\\.\DISPLAY2",
            rawPhysicals,
            targets,
            gdiDevices,
            topologyComplete: true,
            CancellationToken.None);

        Assert.AreEqual(1, monitors.Count);
        Assert.AreEqual("HP Z32", monitors[0].Name);
        Assert.AreEqual(HpZ32Id, monitors[0].Id);
        Assert.AreEqual(hpHandle, monitors[0].Handle);
        Assert.AreEqual(0, destroyedHandles.Count);
    }

    [TestMethod]
    public async Task DiscoverMonitorsForSource_SingleTargetFastPath_DiscoversMonitorDirectly()
    {
        var store = new PerMonitorKnownGoodStore();
        var hpHandle = new IntPtr(404);
        var destroyedHandles = new List<IntPtr>();

        var reader = new HandleScriptedVcpReader
        {
            [(hpHandle, NativeConstants.VcpCodeBrightness)] = VcpReadAttempt.Success(60, 100),
        };

        using var controller = new DdcCiController(
            store,
            reader,
            (_, _) => Task.CompletedTask,
            _ => "(prot(monitor)type(lcd)model(HP Z32)vcp(10)mccs_ver(2.2))",
            handle => destroyedHandles.Add(handle));

        var monitors = await controller.DiscoverMonitorsForSourceAsync(
            @"\\.\DISPLAY1",
            new[] { Physical(hpHandle, "Generic PnP Monitor") },
            new[] { Target(HpZ32Id, "HP Z32", @"\\.\DISPLAY1", 1) },
            Array.Empty<GdiDisplayDeviceInfo>(),
            topologyComplete: true,
            CancellationToken.None);

        Assert.AreEqual(1, monitors.Count);
        Assert.AreEqual(HpZ32Id, monitors[0].Id);
        Assert.AreEqual(60, monitors[0].CurrentBrightness);
        Assert.AreEqual(0, destroyedHandles.Count);
    }

    private static DdcTargetDescriptor Target(
        string canonicalId,
        string friendlyName,
        string gdiDeviceName,
        int monitorNumber,
        DdcTargetDisposition disposition = DdcTargetDisposition.Eligible) =>
        new(
            new MonitorDisplayInfo
            {
                DevicePath = canonicalId + InterfaceSuffix,
                FriendlyName = friendlyName,
                GdiDeviceName = gdiDeviceName,
                MonitorNumber = monitorNumber,
            },
            disposition);

    private static unsafe PHYSICAL_MONITOR Physical(IntPtr handle, string description)
    {
        var physical = new PHYSICAL_MONITOR
        {
            HPhysicalMonitor = handle,
        };

        var length = Math.Min(description.Length, 127);
        for (int i = 0; i < length; i++)
        {
            physical.SzPhysicalMonitorDescription[i] = description[i];
        }

        physical.SzPhysicalMonitorDescription[length] = 0;
        return physical;
    }

    private sealed class HandleScriptedVcpReader : IVcpFeatureReader
    {
        private readonly Dictionary<(IntPtr Handle, byte Code), VcpReadAttempt> _results = new();

        public int CallCount { get; private set; }

        public VcpReadAttempt this[(IntPtr Handle, byte Code) key]
        {
            set => _results[key] = value;
        }

        public VcpReadAttempt Read(IntPtr handle, byte code)
        {
            CallCount++;
            return _results.TryGetValue((handle, code), out var attempt)
                ? attempt
                : VcpReadAttempt.Failure(DdcErrorClassifier.ErrorGraphicsDdcCiVcpNotSupported);
        }
    }

    private sealed class PerMonitorKnownGoodStore : IKnownGoodVcpStore
    {
        private readonly Dictionary<string, Dictionary<byte, KnownGoodVcpFeature>> _byMonitor = new(MonitorIdComparer.Instance);

        public List<string> QueriedMonitorIds { get; } = new();

        public List<string> UpsertedMonitorIds { get; } = new();

        public void Seed(string monitorId, KnownGoodVcpFeature feature)
        {
            if (!_byMonitor.TryGetValue(monitorId, out var map))
            {
                map = new Dictionary<byte, KnownGoodVcpFeature>();
                _byMonitor[monitorId] = map;
            }

            map[feature.Code] = feature.Clone();
        }

        public IReadOnlyDictionary<byte, KnownGoodVcpFeature> GetKnownGoodFeatures(string monitorId)
        {
            QueriedMonitorIds.Add(monitorId);
            if (!_byMonitor.TryGetValue(monitorId, out var map))
            {
                return new Dictionary<byte, KnownGoodVcpFeature>();
            }

            return map.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Clone());
        }

        public void UpsertKnownGoodFeature(string monitorId, KnownGoodVcpFeature feature)
        {
            UpsertedMonitorIds.Add(monitorId);
            Seed(monitorId, feature);
        }
    }
}
