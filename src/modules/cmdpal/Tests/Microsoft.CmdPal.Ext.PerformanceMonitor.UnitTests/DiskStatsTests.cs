// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CoreWidgetProvider.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.Ext.PerformanceMonitor.UnitTests;

[TestClass]
public class DiskStatsTests
{
    [TestMethod]
    [DataRow(100f, 0f)]
    [DataRow(75f, 25f)]
    [DataRow(2.5f, 97.5f)]
    [DataRow(0f, 100f)]
    public void ActiveTimeIsTheTimeTheDiskWasNotIdle(float idlePercent, float expected)
    {
        Assert.AreEqual(expected, DiskStats.GetActiveTimePercent(idlePercent, hasPreviousSample: true), 0.001f);
    }

    [TestMethod]
    public void ActiveTimeStaysBetweenZeroAndOneHundred()
    {
        Assert.AreEqual(0f, DiskStats.GetActiveTimePercent(104.2f, hasPreviousSample: true));
        Assert.AreEqual(100f, DiskStats.GetActiveTimePercent(-3f, hasPreviousSample: true));
    }

    [TestMethod]
    public void ActiveTimeIsZeroWhenTheReadingIsNotANumber()
    {
        Assert.AreEqual(0f, DiskStats.GetActiveTimePercent(float.NaN, hasPreviousSample: true));
        Assert.AreEqual(0f, DiskStats.GetActiveTimePercent(float.PositiveInfinity, hasPreviousSample: true));
        Assert.AreEqual(0f, DiskStats.GetActiveTimePercent(float.NegativeInfinity, hasPreviousSample: true));
    }

    [TestMethod]
    public void FirstReadingIsNotShownAsBusy()
    {
        // NextValue() returns 0 before the counter has a previous sample.
        Assert.AreEqual(0f, DiskStats.GetActiveTimePercent(0f, hasPreviousSample: false));
        Assert.AreEqual(0f, DiskStats.GetActiveTimePercent(40f, hasPreviousSample: false));
    }

    [TestMethod]
    public void DiskThatFailedForAWhileStartsANewHistory()
    {
        var working = CreateHistory();
        var failing = CreateHistory();
        for (var second = 1; second <= 12; second++)
        {
            AddSample(working, second);
            if (second is <= 3 or >= 11)
            {
                AddSample(failing, second);
            }

            AssertSampleCount(second, working);

            // The first sample after the gap is only the baseline.
            AssertSampleCount(second switch { <= 3 => second, < 11 => 3, _ => second - 11 }, failing);
        }

        Assert.AreEqual(12f, failing.Read.Snapshot()[0]);
    }

    [TestMethod]
    public void DiskThatFailedBrieflyKeepsItsHistory()
    {
        var history = CreateHistory();
        AddSample(history, 1);
        AddSample(history, 1 + (DataManager.MaximumHistoryGapMilliseconds / 1_000));

        AssertSampleCount(2, history);
    }

    private static DiskStats.DiskHistory CreateHistory() => new(new SampleHistory(), new SampleHistory(), new SampleHistory());

    private static void AddSample(DiskStats.DiskHistory history, long second) => history.Add(second, second, second, second * 1_000);

    private static void AssertSampleCount(int expected, DiskStats.DiskHistory history)
    {
        Assert.AreEqual(expected, history.ActiveTime.Snapshot().Length);
        Assert.AreEqual(expected, history.Read.Snapshot().Length);
        Assert.AreEqual(expected, history.Write.Snapshot().Length);
    }
}
