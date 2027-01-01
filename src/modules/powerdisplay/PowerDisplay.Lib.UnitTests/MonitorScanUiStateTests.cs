// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Common.Services;

namespace PowerDisplay.UnitTests;

[TestClass]
public class MonitorScanUiStateTests
{
    [TestMethod]
    public void HasMonitors_IsTrueWhenListIsPopulatedEvenIfScanning()
    {
        Assert.IsTrue(MonitorScanUiState.HasMonitors(1));
        Assert.IsTrue(MonitorScanUiState.HasMonitors(2));
        Assert.IsFalse(MonitorScanUiState.HasMonitors(0));
    }

    [TestMethod]
    public void ShowScanningPlaceholder_OnlyWhenScanningAnEmptyList()
    {
        Assert.IsTrue(MonitorScanUiState.ShowScanningPlaceholder(isScanning: true, monitorCount: 0));
        Assert.IsFalse(MonitorScanUiState.ShowScanningPlaceholder(isScanning: true, monitorCount: 1));
        Assert.IsFalse(MonitorScanUiState.ShowScanningPlaceholder(isScanning: false, monitorCount: 0));
        Assert.IsFalse(MonitorScanUiState.ShowScanningPlaceholder(isScanning: false, monitorCount: 1));
    }

    [TestMethod]
    public void ShowNoMonitorsMessage_OnlyWhenIdleAndEmpty()
    {
        Assert.IsTrue(MonitorScanUiState.ShowNoMonitorsMessage(isScanning: false, monitorCount: 0));
        Assert.IsFalse(MonitorScanUiState.ShowNoMonitorsMessage(isScanning: true, monitorCount: 0));
        Assert.IsFalse(MonitorScanUiState.ShowNoMonitorsMessage(isScanning: false, monitorCount: 1));
    }

    [TestMethod]
    public void ShowBackgroundScanningIndicator_OnlyWhenScanningAPopulatedList()
    {
        Assert.IsTrue(MonitorScanUiState.ShowBackgroundScanningIndicator(isScanning: true, monitorCount: 1));
        Assert.IsFalse(MonitorScanUiState.ShowBackgroundScanningIndicator(isScanning: true, monitorCount: 0));
        Assert.IsFalse(MonitorScanUiState.ShowBackgroundScanningIndicator(isScanning: false, monitorCount: 1));
    }

    [TestMethod]
    public void IsInteractionEnabled_StaysTrueDuringBackgroundRescan()
    {
        Assert.IsTrue(MonitorScanUiState.IsInteractionEnabled(isLoading: false, isScanning: true, monitorCount: 1));
        Assert.IsFalse(MonitorScanUiState.IsInteractionEnabled(isLoading: false, isScanning: true, monitorCount: 0));
        Assert.IsFalse(MonitorScanUiState.IsInteractionEnabled(isLoading: true, isScanning: false, monitorCount: 1));
        Assert.IsTrue(MonitorScanUiState.IsInteractionEnabled(isLoading: false, isScanning: false, monitorCount: 0));
        Assert.IsTrue(MonitorScanUiState.IsInteractionEnabled(isLoading: false, isScanning: false, monitorCount: 1));
    }
}
