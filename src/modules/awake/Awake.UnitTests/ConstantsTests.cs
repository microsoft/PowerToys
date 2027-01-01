// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class ConstantsTests
{
    [TestMethod]
    public void ExitEvent_IsTheOneThatPowerToysSets()
    {
        Assert.AreEqual(Core.Constants.ExitEventName, PowerToys.Interop.Constants.AwakeExitEvent());
    }
}
