// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Common.Services;

namespace PowerDisplay.UnitTests;

[TestClass]
public class MonitorSettingsRebuilderTests
{
    private sealed class FixedClock(DateTime now) : ISystemClock
    {
        public DateTime UtcNow { get; } = now;
    }

    private static readonly DateTime Now = new(2026, 5, 6, 12, 0, 0, DateTimeKind.Utc);

    private static MonitorInfo Existing(string id, bool enableInputSource, DateTime? lastSeen, bool isHidden = false)
        => new()
        {
            Id = id,
            EnableInputSource = enableInputSource,
            IsHidden = isHidden,
            LastSeenUtc = lastSeen,
        };

    [TestMethod]
    public void Rebuild_KeepsCurrentlyDiscoveredAndStampsTheirLastSeen()
    {
        var current = new List<MonitorInfo>
        {
            new() { Id = "new-id-1", EnableInputSource = true },
        };
        var existing = new List<MonitorInfo>();

        var result = MonitorSettingsRebuilder.Rebuild(current, existing, new FixedClock(Now), retentionDays: 30);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual("new-id-1", result[0].Id);
        Assert.AreEqual(Now, result[0].LastSeenUtc);
    }

    [TestMethod]
    public void Rebuild_KeepsRecentlyMissingMonitorWithEnableFlagsIntact()
    {
        var current = new List<MonitorInfo>();
        var existing = new List<MonitorInfo> { Existing("missing-1", enableInputSource: true, Now.AddDays(-5)) };

        var result = MonitorSettingsRebuilder.Rebuild(current, existing, new FixedClock(Now), retentionDays: 30);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual("missing-1", result[0].Id);
        Assert.IsTrue(result[0].EnableInputSource);
    }

    [TestMethod]
    public void Rebuild_DropsStaleMonitor()
    {
        var current = new List<MonitorInfo>();
        var existing = new List<MonitorInfo> { Existing("stale-1", enableInputSource: true, Now.AddDays(-31)) };

        var result = MonitorSettingsRebuilder.Rebuild(current, existing, new FixedClock(Now), retentionDays: 30);

        Assert.AreEqual(0, result.Count);
    }

    [TestMethod]
    public void Rebuild_HiddenMonitorPreservedRegardlessOfAge()
    {
        var current = new List<MonitorInfo>();
        var existing = new List<MonitorInfo>
        {
            Existing("hidden-1", enableInputSource: true, Now.AddDays(-100), isHidden: true),
        };

        var result = MonitorSettingsRebuilder.Rebuild(current, existing, new FixedClock(Now), retentionDays: 30);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual("hidden-1", result[0].Id);
    }

    [TestMethod]
    public void Rebuild_NullLastSeen_StampsToNowAndKeepsEntry()
    {
        var current = new List<MonitorInfo>();
        var existing = new List<MonitorInfo> { Existing("upgraded-1", enableInputSource: true, lastSeen: null) };

        var result = MonitorSettingsRebuilder.Rebuild(current, existing, new FixedClock(Now), retentionDays: 30);

        Assert.AreEqual(1, result.Count);
        Assert.AreEqual(Now, result[0].LastSeenUtc);
    }

    [TestMethod]
    public void Rebuild_TreatsIdsDifferingOnlyByCase_AsSameMonitor()
    {
        // Same physical monitor: discovered now spelled upper-case, previously saved lower-case.
        // The DevicePath-based Id must be matched case-insensitively so the saved entry is deduped
        // against the freshly-discovered one rather than lingering as a stale duplicate.
        var current = new List<MonitorInfo>
        {
            new() { Id = @"\\?\DISPLAY#BOE0900#4&ABC&0&UID111", EnableInputSource = true },
        };
        var existing = new List<MonitorInfo>
        {
            Existing(@"\\?\display#boe0900#4&abc&0&uid111", enableInputSource: true, Now.AddDays(-5)),
        };

        var result = MonitorSettingsRebuilder.Rebuild(current, existing, new FixedClock(Now), retentionDays: 30);

        Assert.AreEqual(1, result.Count, "Ids differing only by case denote the same monitor and must dedupe to one entry");
        Assert.AreEqual(@"\\?\DISPLAY#BOE0900#4&ABC&0&UID111", result[0].Id);
    }

    [TestMethod]
    public void Rebuild_DiscoveryRevocationRoundtrip_DoesNotLoseFlags()
    {
        // Step A: monitor present, flag set
        var monitor = new MonitorInfo { Id = "x", EnableInputSource = true };
        var afterA = MonitorSettingsRebuilder.Rebuild(
            new List<MonitorInfo> { monitor },
            new List<MonitorInfo>(),
            new FixedClock(Now),
            retentionDays: 30);

        // Step B: monitor disappears (transient discovery failure)
        var afterB = MonitorSettingsRebuilder.Rebuild(
            new List<MonitorInfo>(),
            afterA,
            new FixedClock(Now.AddSeconds(1)),
            retentionDays: 30);
        Assert.AreEqual(1, afterB.Count, "missing-but-recent entry must survive");
        Assert.IsTrue(afterB[0].EnableInputSource, "Enable* flags must survive across revocation");

        // Step C: monitor reappears
        var monitorAgain = new MonitorInfo { Id = "x", EnableInputSource = true };
        var afterC = MonitorSettingsRebuilder.Rebuild(
            new List<MonitorInfo> { monitorAgain },
            afterB,
            new FixedClock(Now.AddSeconds(2)),
            retentionDays: 30);

        Assert.AreEqual(1, afterC.Count);
        Assert.AreEqual("x", afterC[0].Id);
        Assert.IsTrue(afterC[0].EnableInputSource);
    }

    [TestMethod]
    public void SyncMonitorNumbers_VisibleAndHiddenSwapNumbers_UpdatesBothWithoutChangingPreferences()
    {
        var visible = new MonitorInfo
        {
            Id = @"\\?\DISPLAY#DELD1A8#5&111&0&UID1",
            MonitorNumber = 2,
            IsHidden = false,
            EnableContrast = true,
            EnableInputSource = false,
        };
        var hiddenExisting = new MonitorInfo
        {
            Id = @"\\?\DISPLAY#DELD1A8#5&222&0&UID2",
            MonitorNumber = 2, // Stale number prior to swap
            IsHidden = true,
            EnableContrast = false,
            EnableInputSource = true,
            LastSeenUtc = Now.AddDays(-1),
        };

        var rebuilt = MonitorSettingsRebuilder.Rebuild(
            currentlyDiscovered: new List<MonitorInfo> { visible },
            existing: new List<MonitorInfo> { hiddenExisting },
            clock: new FixedClock(Now),
            retentionDays: 30);

        MonitorSettingsRebuilder.SyncMonitorNumbers(
            rebuilt,
            new[]
            {
                (visible.Id, 2),
                (hiddenExisting.Id, 1),
            });

        var savedVisible = rebuilt.Find(m => m.Id == visible.Id);
        var savedHidden = rebuilt.Find(m => m.Id == hiddenExisting.Id);

        Assert.IsNotNull(savedVisible);
        Assert.AreEqual(2, savedVisible.MonitorNumber);
        Assert.IsFalse(savedVisible.IsHidden);
        Assert.IsTrue(savedVisible.EnableContrast);

        Assert.IsNotNull(savedHidden);
        Assert.AreEqual(1, savedHidden.MonitorNumber);
        Assert.IsTrue(savedHidden.IsHidden);
        Assert.IsFalse(savedHidden.EnableContrast);
        Assert.IsTrue(savedHidden.EnableInputSource);
    }

    [TestMethod]
    public void SyncMonitorNumbers_InactiveRetainedMonitorCollidingWithLiveNumber_ClearsStaleNumber()
    {
        var activeRenumbered = new MonitorInfo
        {
            Id = @"\\?\DISPLAY#LEN67B8#5&222&0&UID2",
            MonitorNumber = 1,
        };
        var droppedMonitor1 = new MonitorInfo
        {
            Id = @"\\?\DISPLAY#TMX1560#5&111&0&UID1",
            MonitorNumber = 1, // Stale number now claimed by activeRenumbered
            EnableInputSource = true,
            LastSeenUtc = Now.AddDays(-2),
        };
        var nonCollidingDisconnected = new MonitorInfo
        {
            Id = @"\\?\DISPLAY#SAM7310#5&333&0&UID3",
            MonitorNumber = 3,
            EnableInputSource = true,
            LastSeenUtc = Now.AddDays(-2),
        };

        var rebuilt = MonitorSettingsRebuilder.Rebuild(
            currentlyDiscovered: new List<MonitorInfo> { activeRenumbered },
            existing: new List<MonitorInfo> { droppedMonitor1, nonCollidingDisconnected },
            clock: new FixedClock(Now),
            retentionDays: 30);

        MonitorSettingsRebuilder.SyncMonitorNumbers(
            rebuilt,
            new[] { (activeRenumbered.Id, 1) });

        Assert.AreEqual(1, rebuilt.Find(m => m.Id == activeRenumbered.Id)!.MonitorNumber);
        Assert.AreEqual(0, rebuilt.Find(m => m.Id == droppedMonitor1.Id)!.MonitorNumber);
        Assert.IsTrue(rebuilt.Find(m => m.Id == droppedMonitor1.Id)!.EnableInputSource);
        Assert.AreEqual(3, rebuilt.Find(m => m.Id == nonCollidingDisconnected.Id)!.MonitorNumber);
    }
}
