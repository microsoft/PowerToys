// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ManagedCommon.UnitTests;

[TestClass]
public sealed class ModuleDirectLaunchTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExistingWindowIsRestoredOnlyWhenMinimized(bool minimized)
    {
        var window = new IntPtr(123);
        var calls = new List<string>();

        Assert.IsTrue(ModuleDirectLaunch.TryRestoreAndActivateWindow(
            window,
            handle =>
            {
                Assert.AreEqual(window, handle);
                return minimized;
            },
            handle =>
            {
                Assert.AreEqual(window, handle);
                calls.Add("restore");
            },
            handle =>
            {
                Assert.AreEqual(window, handle);
                calls.Add("activate");
                return true;
            }));

        Assert.AreEqual(minimized ? "restore,activate" : "activate", string.Join(",", calls));
    }

    [TestMethod]
    public void ExistingInstanceCanStillBeCreatingItsWindow()
    {
        int reads = 0;
        int waits = 0;
        var window = new IntPtr(123);

        Assert.IsTrue(ModuleDirectLaunch.TryActivateExistingWindow(
            () => ++reads < 3 ? IntPtr.Zero : window,
            handle => handle == window,
            () => waits++));

        Assert.AreEqual(2, waits);
    }

    [TestMethod]
    public void MissingWindowStopsWaitingWithoutTryingToActivate()
    {
        int reads = 0;
        int waits = 0;

        Assert.IsFalse(ModuleDirectLaunch.TryActivateExistingWindow(
            () =>
            {
                Assert.IsTrue(++reads <= 100, "Waiting must be bounded.");
                return IntPtr.Zero;
            },
            _ => throw new AssertFailedException("No window was found."),
            () => waits++));

        Assert.IsTrue(reads > 1);
        Assert.AreEqual(reads - 1, waits);
    }

    [TestMethod]
    public void FailedActivationRequestIsReported()
    {
        Assert.IsFalse(ModuleDirectLaunch.TryActivateExistingWindow(
            () => new IntPtr(123),
            _ => false,
            () => Assert.Fail("An existing window must not wait.")));
    }

    [TestMethod]
    public void ForegroundDenialIsReported()
    {
        var calls = new List<string>();
        Assert.IsFalse(ModuleDirectLaunch.TryRestoreAndActivateWindow(
            new IntPtr(123),
            _ => true,
            _ => calls.Add("restore"),
            _ =>
            {
                calls.Add("activate");
                return false;
            }));
        Assert.AreEqual("restore,activate", string.Join(",", calls));
    }

    [TestMethod]
    [DataRow(0u)]
    [DataRow(2147483648u)]
    [DataRow(uint.MaxValue)]
    public void InvalidProcessIdIsRejectedWithWarning(uint processId)
    {
        using var output = new StringWriter();
        using var listener = new TextWriterTraceListener(output);
        Trace.Listeners.Add(listener);
        try
        {
            ModuleDirectLaunch.ActivateExistingInstance(processId);
            listener.Flush();
            StringAssert.Contains(output.ToString(), $"Invalid module instance process ID ({processId}).");
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [TestMethod]
    public void StartMenuLaunchIsDirect()
    {
        Assert.IsTrue(ModuleDirectLaunch.IsDirectLaunch([]));
    }

    [TestMethod]
    public void RunnerLaunchIsNotDirect()
    {
        Assert.IsFalse(ModuleDirectLaunch.IsDirectLaunch(["4242"]));
    }

    [TestMethod]
    public void ElevatedRelaunchIsNeitherDirectNorRunnerLaunch()
    {
        var relaunchArgs = ModuleDirectLaunch.GetRelaunchArguments(["C:\\some path"]);

        Assert.IsFalse(ModuleDirectLaunch.IsDirectLaunch(relaunchArgs));
        Assert.IsFalse(int.TryParse(relaunchArgs[^1], out _), "The app would wait on a runner that doesn't exist.");
        Assert.AreEqual("C:\\some path", relaunchArgs[^1]);
    }

    [TestMethod]
    public void ModuleEnabledReadsGeneralSettings()
    {
        const string json = """{"enabled":{"Hosts":true,"EnvironmentVariables":false}}""";

        Assert.IsTrue(ModuleDirectLaunch.IsModuleEnabled(json, "Hosts"));
        Assert.IsFalse(ModuleDirectLaunch.IsModuleEnabled(json, "EnvironmentVariables"));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("{")]
    [DataRow("""{"enabled":{}}""")]
    [DataRow("""{"enabled":{"Hosts":"yes"}}""")]
    public void ModuleIsOffWithoutAValidSetting(string json)
    {
        Assert.IsFalse(ModuleDirectLaunch.IsModuleEnabled(json, "Hosts"));
    }

    [TestMethod]
    public void LaunchAsAdministratorReadsModuleSettings()
    {
        Assert.IsFalse(ModuleDirectLaunch.LaunchAsAdministrator("""{"properties":{"LaunchAdministrator":{"value":false}}}"""));
        Assert.IsTrue(ModuleDirectLaunch.LaunchAsAdministrator("""{"properties":{"LaunchAdministrator":{"value":true}}}"""));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("{")]
    [DataRow("""{"properties":{}}""")]
    public void LaunchAsAdministratorDefaultsOn(string json)
    {
        Assert.IsTrue(ModuleDirectLaunch.LaunchAsAdministrator(json));
    }
}
