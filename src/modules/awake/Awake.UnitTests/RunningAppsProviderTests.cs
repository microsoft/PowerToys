// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using Awake.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class RunningAppsProviderTests
{
    [TestMethod]
    public void IsSameProcessRunning_WhenPidAndNameMatchARunningProcess_ReturnsTrue()
    {
        using Process current = Process.GetCurrentProcess();

        Assert.IsTrue(RunningAppsProvider.IsSameProcessRunning(current.Id, current.ProcessName));
    }

    [TestMethod]
    public void IsSameProcessRunning_WhenPidWasReusedByAnotherProgram_ReturnsFalse()
    {
        using Process current = Process.GetCurrentProcess();

        Assert.IsFalse(RunningAppsProvider.IsSameProcessRunning(current.Id, "SomeOtherApp"));
    }

    [TestMethod]
    public void IsSameProcessRunning_WhenNoProcessWasPicked_ReturnsFalse()
    {
        Assert.IsFalse(RunningAppsProvider.IsSameProcessRunning(0, string.Empty));
    }

    [TestMethod]
    public void IsSameProcessRunning_WhenPidBelongsToANewerInstanceOfTheSameProgram_ReturnsFalse()
    {
        using Process current = Process.GetCurrentProcess();

        Assert.IsTrue(RunningAppsProvider.IsSameProcessRunning(current.Id, current.ProcessName, current.StartTime));
        Assert.IsFalse(RunningAppsProvider.IsSameProcessRunning(current.Id, current.ProcessName, current.StartTime.AddSeconds(-5)));
    }
}
