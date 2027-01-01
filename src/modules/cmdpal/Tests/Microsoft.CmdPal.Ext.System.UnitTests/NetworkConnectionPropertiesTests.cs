// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Ext.System.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.Ext.System.UnitTests;

[TestClass]
public class NetworkConnectionPropertiesTests
{
    [TestMethod]
    [DataRow(-1L, "0 Mbps")]
    [DataRow(0L, "0 Mbps")]
    [DataRow(100000000L, "100 Mbps")]
    [DataRow(999999999L, "999 Mbps")]
    [DataRow(1000000000L, "1 Gbps")]
    [DataRow(1201000000L, "1.2 Gbps")]
    [DataRow(1250000000L, "1.2 Gbps")]
    [DataRow(1350000000L, "1.4 Gbps")]
    [DataRow(2500000000L, "2.5 Gbps")]
    [DataRow(10000000000L, "10 Gbps")]
    public void GetFormattedSpeedValueTest(long speed, string expectedResult)
    {
        Assert.AreEqual(expectedResult, NetworkConnectionProperties.GetFormattedSpeedValue(speed));
    }
}
