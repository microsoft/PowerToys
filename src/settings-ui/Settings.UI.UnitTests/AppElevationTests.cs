// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Security.Principal;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.Settings.UI.UnitTests
{
    [TestClass]
    public sealed class AppElevationTests
    {
        [TestMethod]
        [DataRow(true, "false", true)]
        [DataRow(true, "true", true)]
        [DataRow(false, "true", true)]
        [DataRow(false, "false", false)]
        [DataRow(false, "", false)]
        [DataRow(false, null, false)]
        public void ResolveElevatedStatus_CombinesProcessAndRunnerFlags(bool isProcessElevated, string elevatedStatusArg, bool expected)
        {
            Assert.AreEqual(expected, App.ResolveElevatedStatus(isProcessElevated, elevatedStatusArg));
        }

        [TestMethod]
        public void IsCurrentProcessElevated_MatchesCurrentWindowsPrincipal()
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            bool expected = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);

            Assert.AreEqual(expected, App.IsCurrentProcessElevated());
        }
    }
}
