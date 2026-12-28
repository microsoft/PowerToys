// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core;
using Awake.Core.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class AwakeStateCalculatorTests
{
    [TestMethod]
    public void ComputeAwakeState_WhenUnlockedAndDisplayRequested_IncludesDisplayRequiredFlag()
    {
        PowerRequestTypes state = AwakeStateCalculator.ComputeAwakeState(keepDisplayOn: true, isScreenLocked: false);

        Assert.AreEqual(PowerRequestTypes.SystemRequired | PowerRequestTypes.DisplayRequired, state);
    }

    [TestMethod]
    public void ComputeAwakeState_WhenLockedAndDisplayRequested_DoesNotIncludeDisplayRequiredFlag()
    {
        PowerRequestTypes state = AwakeStateCalculator.ComputeAwakeState(keepDisplayOn: true, isScreenLocked: true);

        Assert.AreEqual(PowerRequestTypes.SystemRequired, state);
    }

    [TestMethod]
    public void ComputeAwakeState_WhenLockedAndDisplayOffNotAllowed_IncludesDisplayRequiredFlag()
    {
        PowerRequestTypes state = AwakeStateCalculator.ComputeAwakeState(keepDisplayOn: true, isScreenLocked: true, allowDisplayOffWhileLocked: false);

        Assert.AreEqual(PowerRequestTypes.SystemRequired | PowerRequestTypes.DisplayRequired, state);
    }

    [TestMethod]
    public void ComputeAwakeState_WhenDisplayOff_DoesNotIncludeDisplayRequiredFlag()
    {
        Assert.AreEqual(PowerRequestTypes.SystemRequired, AwakeStateCalculator.ComputeAwakeState(keepDisplayOn: false, isScreenLocked: false));
        Assert.AreEqual(PowerRequestTypes.SystemRequired, AwakeStateCalculator.ComputeAwakeState(keepDisplayOn: false, isScreenLocked: true));
        Assert.AreEqual(PowerRequestTypes.SystemRequired, AwakeStateCalculator.ComputeAwakeState(keepDisplayOn: false, isScreenLocked: true, allowDisplayOffWhileLocked: false));
    }

    [TestMethod]
    public void PowerRequestTypes_AreTheStateFlagsWindowsReports()
    {
        // The values of the flags CallNtPowerInformation(SystemExecutionState) reports for a
        // system that is kept awake, which is how keeping awake is verified from outside.
        Assert.AreEqual(0, (int)PowerRequestTypes.None);
        Assert.AreEqual(1, (int)PowerRequestTypes.SystemRequired);
        Assert.AreEqual(2, (int)PowerRequestTypes.DisplayRequired);
    }
}
