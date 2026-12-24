// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.Run.Plugin.System.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.Run.Plugin.System.UnitTests
{
    [TestClass]
    public class NetworkConnectionPropertiesTests
    {
        [TestMethod]
        [DataRow(100000000L, "100 Mbps")]
        [DataRow(1000000000L, "1 Gbps")]
        [DataRow(1201000000L, "1.2 Gbps")]
        [DataRow(1250000000L, "1.2 Gbps")]
        [DataRow(2500000000L, "2.5 Gbps")]
        [DataRow(10000000000L, "10 Gbps")]
        public void GetFormattedSpeedValueTest(long speed, string expectedResult)
        {
            Assert.AreEqual(expectedResult, NetworkConnectionProperties.GetFormattedSpeedValue(speed));
        }
    }
}
