// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Common.Drivers;
using PowerDisplay.Common.Models;
using PowerDisplay.Common.Services;
using PowerDisplay.Models;

namespace PowerDisplay.UnitTests;

[TestClass]
public sealed class MonitorDisplaySourceTests
{
    private const string InternalPath = @"\\?\DISPLAY#TMX1560#5&1a8f1f05&0&UID512";
    private const string ExternalPath = @"\\?\DISPLAY#LEN67B8#5&bdc9863&0&UID4352";
    private const string UncontrolledPath = @"\\?\DISPLAY#SAM7310#5&2c4e1a7&0&UID8448";
    private const string InterfaceSuffix = "#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    private static readonly int[] Rates = { 60, 120 };
    private static readonly int[] FractionalRates = { 59, 60, 120 };
    private static readonly int[] ExpectedNumber1 = { 1 };
    private static readonly int[] ExpectedNumber2 = { 2 };
    private static readonly int[] ExpectedMirrorNumbers = { 1, 2 };

    [TestMethod]
    public void ApplyDisplaySources_DuplicateMode_RemapsAndFlagsSharedSource()
    {
        var builtIn = CreateMonitor(InternalPath, @"\\.\DISPLAY1");
        var external = CreateMonitor(ExternalPath, @"\\.\DISPLAY3");

        var changed = MonitorManager.ApplyDisplaySources(
            new[] { builtIn, external },
            new[]
            {
                CreateDisplay(InternalPath, @"\\.\DISPLAY1"),
                CreateDisplay(ExternalPath.ToLowerInvariant(), @"\\.\display1"),
            });

        Assert.IsTrue(changed);
        Assert.AreEqual(@"\\.\DISPLAY1", builtIn.GdiDeviceName);
        Assert.AreEqual(@"\\.\display1", external.GdiDeviceName);
        Assert.IsTrue(builtIn.SharesDisplaySource);
        Assert.IsTrue(external.SharesDisplaySource);
    }

    [TestMethod]
    public void ApplyDisplaySources_DisplayPowerDisplayDoesNotControl_StillCountsAsSharing()
    {
        var builtIn = CreateMonitor(InternalPath, @"\\.\DISPLAY1");

        var changed = MonitorManager.ApplyDisplaySources(
            new[] { builtIn },
            new[]
            {
                CreateDisplay(InternalPath, @"\\.\DISPLAY1"),
                CreateDisplay(UncontrolledPath, @"\\.\DISPLAY1"),
            });

        Assert.IsFalse(changed);
        Assert.IsTrue(builtIn.SharesDisplaySource);
    }

    [TestMethod]
    public void ApplyDisplaySources_ExtendMode_ClearsSharedFlag()
    {
        var builtIn = CreateMonitor(InternalPath, @"\\.\DISPLAY1");
        var external = CreateMonitor(ExternalPath, @"\\.\DISPLAY1");
        builtIn.SharesDisplaySource = true;
        external.SharesDisplaySource = true;

        var changed = MonitorManager.ApplyDisplaySources(
            new[] { builtIn, external },
            new[]
            {
                CreateDisplay(InternalPath, @"\\.\DISPLAY1"),
                CreateDisplay(ExternalPath, @"\\.\DISPLAY3"),
            });

        Assert.IsTrue(changed);
        Assert.AreEqual(@"\\.\DISPLAY3", external.GdiDeviceName);
        Assert.IsFalse(builtIn.SharesDisplaySource);
        Assert.IsFalse(external.SharesDisplaySource);
    }

    [TestMethod]
    public void ApplyDisplaySources_MonitorMissingFromInventory_KeepsExistingValues()
    {
        var monitor = CreateMonitor(ExternalPath, @"\\.\DISPLAY3");
        monitor.SharesDisplaySource = true;

        var changed = MonitorManager.ApplyDisplaySources(new[] { monitor }, Array.Empty<MonitorDisplayInfo>());

        Assert.IsFalse(changed);
        Assert.AreEqual(@"\\.\DISPLAY3", monitor.GdiDeviceName);
        Assert.IsTrue(monitor.SharesDisplaySource);
        Assert.IsFalse(monitor.IsDisplaySourceVerified);
    }

    [TestMethod]
    public void ApplyDisplaySources_NewMonitor_IsUnverifiedUntilTopologyIsRead()
    {
        var monitor = CreateMonitor(ExternalPath, @"\\.\DISPLAY3");
        Assert.IsFalse(monitor.IsDisplaySourceVerified);

        MonitorManager.ApplyDisplaySources(new[] { monitor }, new[] { CreateDisplay(ExternalPath, @"\\.\DISPLAY3") });

        Assert.IsTrue(monitor.IsDisplaySourceVerified);
        Assert.IsFalse(monitor.SharesDisplaySource);
    }

    [TestMethod]
    public void ApplyDisplaySources_TopologyReadFailed_MarksEveryMonitorUnverified()
    {
        var builtIn = CreateMonitor(InternalPath, @"\\.\DISPLAY1");
        var external = CreateMonitor(ExternalPath, @"\\.\DISPLAY3");
        builtIn.IsDisplaySourceVerified = true;
        external.IsDisplaySourceVerified = true;

        var changed = MonitorManager.ApplyDisplaySources(new[] { builtIn, external }, null);

        Assert.IsFalse(changed);
        Assert.AreEqual(@"\\.\DISPLAY3", external.GdiDeviceName);
        Assert.IsFalse(builtIn.IsDisplaySourceVerified);
        Assert.IsFalse(external.IsDisplaySourceVerified);
    }

    [TestMethod]
    public void ApplyDisplaySources_PathOrderChanges_UpdatesMonitorNumberAndNotifies()
    {
        var monitorA = CreateMonitor(InternalPath, @"\\.\DISPLAY1");
        monitorA.MonitorNumber = 1;
        var monitorB = CreateMonitor(ExternalPath, @"\\.\DISPLAY2");
        monitorB.MonitorNumber = 2;

        var notified = new List<string>();
        monitorA.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != null)
            {
                notified.Add(args.PropertyName);
            }
        };

        var displayA = CreateDisplay(InternalPath, @"\\.\DISPLAY1") with { MonitorNumber = 2 };
        var displayB = CreateDisplay(ExternalPath, @"\\.\DISPLAY2") with { MonitorNumber = 1 };

        MonitorManager.ApplyDisplaySources(new[] { monitorA, monitorB }, new[] { displayB, displayA });

        Assert.AreEqual(2, monitorA.MonitorNumber);
        Assert.AreEqual(1, monitorB.MonitorNumber);
        CollectionAssert.Contains(notified, nameof(Monitor.MonitorNumber));
    }

    [TestMethod]
    public void ApplyDisplaySources_PathOrderSwapBetweenIdenticalMonitors_PreservesDiscoveryMonitorNumberForLegacyMigration()
    {
        const string identicalPathA = @"\\?\DISPLAY#DELD1A8#5&1111111&0&UID100";
        const string identicalPathB = @"\\?\DISPLAY#DELD1A8#5&2222222&0&UID200";

        var monitorA = CreateMonitor(identicalPathA, @"\\.\DISPLAY1");
        monitorA.MonitorNumber = 1;
        monitorA.DiscoveryMonitorNumber = 1;
        var monitorB = CreateMonitor(identicalPathB, @"\\.\DISPLAY2");
        monitorB.MonitorNumber = 2;
        monitorB.DiscoveryMonitorNumber = 2;

        // Simulate a startup topology refresh where the two identical monitors swap path order.
        var displayA = CreateDisplay(identicalPathA, @"\\.\DISPLAY1") with { MonitorNumber = 2 };
        var displayB = CreateDisplay(identicalPathB, @"\\.\DISPLAY2") with { MonitorNumber = 1 };

        MonitorManager.ApplyDisplaySources(new[] { monitorA, monitorB }, new[] { displayB, displayA });

        // Live labels follow the refreshed topology snapshot.
        Assert.AreEqual(2, monitorA.MonitorNumber);
        Assert.AreEqual(1, monitorB.MonitorNumber);

        // Migration numbers remain anchored to discovery so legacy profiles are not swapped.
        Assert.AreEqual(1, monitorA.GetMigrationMonitorNumber());
        Assert.AreEqual(2, monitorB.GetMigrationMonitorNumber());

        var profile = new PowerDisplayProfile(
            "Work",
            new List<ProfileMonitorSetting>
            {
                new("DDC_DELD1A8_1", 25, null, null, null),
                new("DDC_DELD1A8_2", 85, null, null, null),
            });
        var profiles = new PowerDisplayProfiles();
        profiles.Profiles.Add(profile);

        var migrationCandidates = new[] { monitorA, monitorB }
            .Select(m => (m.Id, m.GetMigrationMonitorNumber()))
            .ToList();

        Assert.IsTrue(ProfileMigration.Migrate(profiles, migrationCandidates));
        Assert.AreEqual(25, profile.MonitorSettings.Single(s => s.MonitorId == identicalPathA).Brightness);
        Assert.AreEqual(85, profile.MonitorSettings.Single(s => s.MonitorId == identicalPathB).Brightness);
    }

    [TestMethod]
    public void ReconcileDisplaySourcesAndIdentifyMap_SharedSnapshotAfterReorder_NeverProducesDuplicateNumbers()
    {
        var managed = CreateMonitor(InternalPath, @"\\.\DISPLAY1");
        managed.MonitorNumber = 1;
        var monitors = new List<Monitor> { managed };
        var lookup = new Dictionary<string, Monitor>(MonitorIdComparer.Instance) { [managed.Id] = managed };

        // Topology reordered before cards caught up: unmanaged display is now path 1, managed is path 2.
        var snapshot = new[]
        {
            CreateDisplay(UncontrolledPath, @"\\.\DISPLAY2") with { MonitorNumber = 1 },
            CreateDisplay(InternalPath, @"\\.\DISPLAY1") with { MonitorNumber = 2 },
        };

        var result = MonitorManager.ReconcileDisplaySources(monitors, lookup, snapshot);
        var overlayByGdi = DisplayConfigInventory.BuildMonitorNumbersByGdiDeviceName(snapshot);

        Assert.IsTrue(result.MonitorNumbersChanged);
        Assert.AreEqual(2, managed.MonitorNumber);
        CollectionAssert.AreEqual(ExpectedNumber2, overlayByGdi[@"\\.\DISPLAY1"]);
        CollectionAssert.AreEqual(ExpectedNumber1, overlayByGdi[@"\\.\DISPLAY2"]);
    }

    [TestMethod]
    public void BuildMonitorNumbersByGdiDeviceName_MirrorMode_CombinesDistinctSortedNumbers()
    {
        var snapshot = new[]
        {
            CreateDisplay(ExternalPath, @"\\.\DISPLAY1") with { MonitorNumber = 2 },
            CreateDisplay(InternalPath, @"\\.\display1") with { MonitorNumber = 1 },
        };

        var overlayByGdi = DisplayConfigInventory.BuildMonitorNumbersByGdiDeviceName(snapshot);

        Assert.AreEqual(1, overlayByGdi.Count);
        CollectionAssert.AreEqual(ExpectedMirrorNumbers, overlayByGdi[@"\\.\DISPLAY1"]);
    }

    [TestMethod]
    public void ReconcileDisplaySources_CompleteSnapshotDropsMonitor1AndRenumbersMonitor2_RemovesOldMonitorWithoutDuplicateNumber()
    {
        var monitor1 = CreateMonitor(InternalPath, @"\\.\DISPLAY1");
        monitor1.MonitorNumber = 1;
        monitor1.DiscoveryMonitorNumber = 1;
        monitor1.IsDisplaySourceVerified = true;

        var monitor2 = CreateMonitor(ExternalPath, @"\\.\DISPLAY2");
        monitor2.MonitorNumber = 2;
        monitor2.DiscoveryMonitorNumber = 2;
        monitor2.IsDisplaySourceVerified = true;

        var monitors = new List<Monitor> { monitor1, monitor2 };
        var lookup = new Dictionary<string, Monitor>(MonitorIdComparer.Instance)
        {
            [monitor1.Id] = monitor1,
            [monitor2.Id] = monitor2,
        };

        // Complete refresh drops monitor 1 and renumbers monitor 2 to 1.
        var snapshot = new[]
        {
            CreateDisplay(ExternalPath, @"\\.\DISPLAY2") with { MonitorNumber = 1 },
        };

        var result = MonitorManager.ReconcileDisplaySources(monitors, lookup, snapshot);

        Assert.IsTrue(result.RemovedAnyMonitors);
        Assert.IsTrue(result.MonitorNumbersChanged);
        Assert.AreEqual(1, monitors.Count);
        Assert.AreSame(monitor2, monitors[0]);
        Assert.AreEqual(1, monitor2.MonitorNumber);
        Assert.AreEqual(2, monitor2.GetMigrationMonitorNumber());
        Assert.IsFalse(lookup.ContainsKey(monitor1.Id));
        Assert.IsTrue(lookup.ContainsKey(monitor2.Id));
        Assert.AreEqual(0, monitor1.MonitorNumber);
        Assert.IsFalse(monitor1.IsDisplaySourceVerified);
    }

    [TestMethod]
    public void ApplyDisplaySources_MissingMonitorWithStaleNumber_ClearsMonitorNumberWithoutColliding()
    {
        var monitor1 = CreateMonitor(InternalPath, @"\\.\DISPLAY1");
        monitor1.MonitorNumber = 1;
        monitor1.SharesDisplaySource = true;

        var monitor2 = CreateMonitor(ExternalPath, @"\\.\DISPLAY2");
        monitor2.MonitorNumber = 2;

        var snapshot = new[]
        {
            CreateDisplay(ExternalPath, @"\\.\DISPLAY2") with { MonitorNumber = 1 },
        };

        MonitorManager.ApplyDisplaySources(new[] { monitor1, monitor2 }, snapshot);

        Assert.AreEqual(0, monitor1.MonitorNumber);
        Assert.AreEqual(@"\\.\DISPLAY1", monitor1.GdiDeviceName);
        Assert.IsTrue(monitor1.SharesDisplaySource);
        Assert.IsFalse(monitor1.IsDisplaySourceVerified);
        Assert.AreEqual(1, monitor2.MonitorNumber);
        Assert.IsTrue(monitor2.IsDisplaySourceVerified);
    }

    [TestMethod]
    public void HasUnseenDisplayIds_DetectsReactivatedDisplayButIgnoresKnownUncontrolledDisplay()
    {
        var previous = MonitorManager.ExtractActiveDisplayIds(
            new[]
            {
                CreateDisplay(ExternalPath, @"\\.\DISPLAY2") with { MonitorNumber = 1 },
                CreateDisplay(UncontrolledPath, @"\\.\DISPLAY3") with { MonitorNumber = 2 },
            });

        // Same active set (including permanently uncontrolled display) does not trigger rescan.
        var unchanged = MonitorManager.ExtractActiveDisplayIds(
            new[]
            {
                CreateDisplay(ExternalPath, @"\\.\DISPLAY2") with { MonitorNumber = 1 },
                CreateDisplay(UncontrolledPath, @"\\.\DISPLAY3") with { MonitorNumber = 2 },
            });
        Assert.IsFalse(MonitorManager.HasUnseenDisplayIds(unchanged, previous));

        // Previously inactive monitor returning to active topology triggers rescan.
        var reactivated = MonitorManager.ExtractActiveDisplayIds(
            new[]
            {
                CreateDisplay(InternalPath, @"\\.\DISPLAY1") with { MonitorNumber = 1 },
                CreateDisplay(ExternalPath, @"\\.\DISPLAY2") with { MonitorNumber = 2 },
                CreateDisplay(UncontrolledPath, @"\\.\DISPLAY3") with { MonitorNumber = 3 },
            });
        Assert.IsTrue(MonitorManager.HasUnseenDisplayIds(reactivated, previous));

        // Without a prior complete baseline, do not spuriously report unseen displays.
        Assert.IsFalse(MonitorManager.HasUnseenDisplayIds(reactivated, null));
    }

    [TestMethod]
    public void CaptureMigrationCandidates_DisplayDropsDuringStartupRefresh_PreservesProfileAndStateMigrationForDroppedDisplay()
    {
        const string droppedPath = @"\\?\DISPLAY#TMX1560#5&1a8f1f05&0&UID512";
        const string survivingPath = @"\\?\DISPLAY#LEN67B8#5&bdc9863&0&UID4352";

        var monitor1 = CreateMonitor(droppedPath, @"\\.\DISPLAY1");
        monitor1.MonitorNumber = 1;
        monitor1.DiscoveryMonitorNumber = 1;

        var monitor2 = CreateMonitor(survivingPath, @"\\.\DISPLAY2");
        monitor2.MonitorNumber = 2;
        monitor2.DiscoveryMonitorNumber = 2;

        var liveMonitors = new List<Monitor> { monitor1, monitor2 };
        var lookup = new Dictionary<string, Monitor>(MonitorIdComparer.Instance)
        {
            [monitor1.Id] = monitor1,
            [monitor2.Id] = monitor2,
        };

        // Capture discovery candidates before the startup refresh removes monitor1 from the live list.
        var migrationCandidates = MonitorManager.CaptureMigrationCandidates(liveMonitors);

        var startupRefreshSnapshot = new[]
        {
            CreateDisplay(survivingPath, @"\\.\DISPLAY2") with { MonitorNumber = 1 },
        };

        var refreshResult = MonitorManager.ReconcileDisplaySources(liveMonitors, lookup, startupRefreshSnapshot);

        Assert.IsTrue(refreshResult.RemovedAnyMonitors);
        Assert.AreEqual(1, liveMonitors.Count);
        Assert.AreSame(monitor2, liveMonitors[0]);
        Assert.AreEqual(1, monitor2.MonitorNumber);

        // Using the separate discovery candidates migrates BOTH displays instead of deleting monitor1's saved entries.
        var profile = new PowerDisplayProfile(
            "Evening",
            new List<ProfileMonitorSetting>
            {
                new("WMI_TMX1560_1", 35, null, null, null),
                new("DDC_LEN67B8_2", 70, null, null, null),
            });
        var profiles = new PowerDisplayProfiles();
        profiles.Profiles.Add(profile);

        Assert.IsTrue(ProfileMigration.Migrate(profiles, migrationCandidates));
        Assert.AreEqual(2, profile.MonitorSettings.Count);
        Assert.AreEqual(35, profile.MonitorSettings.Single(s => s.MonitorId == droppedPath).Brightness);
        Assert.AreEqual(70, profile.MonitorSettings.Single(s => s.MonitorId == survivingPath).Brightness);

        var tempStateFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"powerdisplay-state-{Guid.NewGuid():N}.json");
        try
        {
            using var stateManager = new MonitorStateManager(tempStateFile);
            stateManager.UpdateMonitorParameter("WMI_TMX1560_1", "Brightness", 35);
            stateManager.UpdateMonitorParameter("DDC_LEN67B8_2", "Brightness", 70);

            stateManager.MigrateLegacyKeys(migrationCandidates);

            Assert.AreEqual(35, stateManager.GetMonitorParameters(droppedPath)?.Brightness);
            Assert.AreEqual(70, stateManager.GetMonitorParameters(survivingPath)?.Brightness);
            Assert.IsNull(stateManager.GetMonitorParameters("WMI_TMX1560_1"));
        }
        finally
        {
            if (System.IO.File.Exists(tempStateFile))
            {
                System.IO.File.Delete(tempStateFile);
            }

            if (System.IO.File.Exists(tempStateFile + ".tmp"))
            {
                System.IO.File.Delete(tempStateFile + ".tmp");
            }
        }
    }

    [TestMethod]
    public void ReconcileProbedDisplayIds_TargetReactivatesDuringRescan_RemainsPendingUntilDiscoveryProbesIt()
    {
        // Discovery initially saw only ExternalPath + UncontrolledPath (InternalPath was still inactive).
        var probedIds = MonitorManager.ExtractActiveDisplayIds(
            new[]
            {
                CreateDisplay(ExternalPath, @"\\.\DISPLAY2") with { MonitorNumber = 1 },
                CreateDisplay(UncontrolledPath, @"\\.\DISPLAY3") with { MonitorNumber = 2 },
            });

        // InternalPath reactivates before DiscoverMonitorsAsync runs its final RefreshDisplayModes().
        var snapshotWithReactivated = MonitorManager.ExtractActiveDisplayIds(
            new[]
            {
                CreateDisplay(InternalPath, @"\\.\DISPLAY1") with { MonitorNumber = 1 },
                CreateDisplay(ExternalPath, @"\\.\DISPLAY2") with { MonitorNumber = 2 },
                CreateDisplay(UncontrolledPath, @"\\.\DISPLAY3") with { MonitorNumber = 3 },
            });

        // First refresh (e.g., final refresh inside DiscoverMonitorsAsync) sees the new target,
        // even if its return value is ignored.
        Assert.IsTrue(MonitorManager.ReconcileProbedDisplayIds(probedIds, snapshotWithReactivated));

        // Reopening the flyout runs RefreshDisplayModes again: InternalPath must STILL be pending
        // because discovery has not probed it yet.
        Assert.IsTrue(MonitorManager.ReconcileProbedDisplayIds(probedIds, snapshotWithReactivated));
        Assert.IsFalse(probedIds.Contains(InternalPath));

        // Once discovery actually probes all three displays, subsequent refreshes do not rescan.
        probedIds = new HashSet<string>(snapshotWithReactivated, MonitorIdComparer.Instance);
        Assert.IsFalse(MonitorManager.ReconcileProbedDisplayIds(probedIds, snapshotWithReactivated));

        // If InternalPath later drops out, it is shrunk out of probedIds so a future reactivation triggers a rescan.
        var snapshotWithoutInternal = MonitorManager.ExtractActiveDisplayIds(
            new[]
            {
                CreateDisplay(ExternalPath, @"\\.\DISPLAY2") with { MonitorNumber = 1 },
                CreateDisplay(UncontrolledPath, @"\\.\DISPLAY3") with { MonitorNumber = 2 },
            });
        Assert.IsFalse(MonitorManager.ReconcileProbedDisplayIds(probedIds, snapshotWithoutInternal));
        Assert.IsFalse(probedIds.Contains(InternalPath));
        Assert.IsTrue(probedIds.Contains(UncontrolledPath));
        Assert.IsTrue(MonitorManager.ReconcileProbedDisplayIds(probedIds, snapshotWithReactivated));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public void ResolveCurrentRefreshRate_DefaultReading_UsesTargetRate(int enumRate)
    {
        // Was 120 Hz; the display now runs at 60 Hz but EnumDisplaySettings reports the default.
        var rate = MonitorManager.ResolveCurrentRefreshRate(enumRate, 60.0, Rates);

        Assert.AreEqual(60, rate);
    }

    [TestMethod]
    public void ResolveCurrentRefreshRate_FractionalTargetRate_MatchesListedOption()
    {
        Assert.AreEqual(59, MonitorManager.ResolveCurrentRefreshRate(0, 59.94, FractionalRates));
        Assert.AreEqual(60, MonitorManager.ResolveCurrentRefreshRate(0, 59.94, Rates));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public void ResolveCurrentRefreshRate_DefaultReadingWithoutTargetRate_ClearsSoPreviousRateStaysSelectable(int enumRate)
    {
        var monitor = new Monitor { CurrentRefreshRate = 120 };

        var rate = MonitorManager.ResolveCurrentRefreshRate(enumRate, 0, Rates);
        monitor.CurrentRefreshRate = rate!.Value;

        Assert.AreEqual(-1, rate);
        Assert.AreNotEqual(120, monitor.CurrentRefreshRate);
    }

    [TestMethod]
    public void ResolveCurrentRefreshRate_NumericReading_IsUsedAsIs()
    {
        Assert.AreEqual(120, MonitorManager.ResolveCurrentRefreshRate(120, 60.0, Rates));
    }

    [TestMethod]
    public void ResolveCurrentRefreshRate_FailedRead_KeepsCachedValue()
    {
        Assert.IsNull(MonitorManager.ResolveCurrentRefreshRate(-1, 60.0, Rates));
    }

    private static Monitor CreateMonitor(string id, string gdiDeviceName) =>
        new()
        {
            Id = id,
            GdiDeviceName = gdiDeviceName,
        };

    private static MonitorDisplayInfo CreateDisplay(string monitorPath, string gdiDeviceName) =>
        new()
        {
            DevicePath = monitorPath + InterfaceSuffix,
            GdiDeviceName = gdiDeviceName,
        };
}
