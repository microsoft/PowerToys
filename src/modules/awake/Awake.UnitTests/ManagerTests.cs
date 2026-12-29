// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class ManagerTests
{
    [TestMethod]
    [DataRow(true, true, false, true)]
    [DataRow(true, true, true, false)]
    [DataRow(true, false, true, true)]
    [DataRow(false, true, false, false)]
    [DataRow(false, false, true, false)]
    public void Display_IsKeptOnUnlessItMayTurnOffWhileLocked(bool keepDisplayOn, bool allowDisplayOffWhileLocked, bool isScreenLocked, bool expected)
    {
        Assert.AreEqual(expected, Manager.IsDisplayRequired(keepDisplayOn, allowDisplayOffWhileLocked, isScreenLocked));
    }
}
