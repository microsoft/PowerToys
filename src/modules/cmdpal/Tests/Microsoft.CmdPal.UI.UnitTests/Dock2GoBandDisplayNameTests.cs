// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Dock;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class Dock2GoBandDisplayNameTests
{
    [TestMethod]
    [DataRow("CPU Usage", "com.microsoft.cmdpal.cpu_widget", "CPU Usage")]
    [DataRow(null, "com.microsoft.cmdpal.cpu_widget", "Cpu Widget")]
    [DataRow("com.microsoft.cmdpal.memory_widget", "com.microsoft.cmdpal.memory_widget", "Memory Widget")]
    [DataRow(null, "e6a51da6-1e1e-488c-958e-8166ac618f41", "Unavailable band")]
    [DataRow(null, "https://example.net", "Unavailable band")]
    [DataRow(null, null, "Unavailable band")]
    public void Resolve_PrefersTheBandTitleAndFallsBackToAReadableName(string? title, string? id, string expected)
    {
        Assert.AreEqual(expected, Dock2GoBandDisplayName.Resolve(title, id, "Unavailable band"));
    }
}
