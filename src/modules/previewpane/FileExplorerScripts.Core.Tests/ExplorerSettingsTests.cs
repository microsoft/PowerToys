// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FileExplorerScripts.Core.Tests;

[TestClass]
public sealed class ExplorerSettingsTests
{
    [TestMethod]
    [DataRow("""{"enabled":{}}""", true)]
    [DataRow("""{"enabled":{"File Explorer":false,"File Explorer Preview":true}}""", false)]
    [DataRow("""{"enabled":{"File Explorer":true,"File Explorer Preview":false}}""", false)]
    public void ParentDisabledByRunnerOrSettingsBlocksRequests(string json, bool expected)
    {
        using var document = JsonDocument.Parse(json);
        Assert.AreEqual(expected, ExplorerSettings.ReadParentEnabled(document.RootElement));
    }

    [TestMethod]
    public void LockedParentSettingsDoNotAdmitANewRequest()
    {
        using var fixture = new Fixture();
        var path = fixture.Write("settings.json", """{"enabled":{"File Explorer":true}}""");
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsExactly<IOException>(() => ExplorerSettings.IsParentEnabled(path));
        }

        Assert.IsTrue(ExplorerSettings.IsParentEnabled(path));
    }

    [TestMethod]
    [DataRow("""{"properties":{}}""", 2)]
    [DataRow("""{"properties":{"powerscripts-status-delay-seconds":{"value":0}}}""", 0)]
    [DataRow("""{"properties":{"powerscripts-status-delay-seconds":{"value":7}}}""", 7)]
    [DataRow("""{"properties":{"powerscripts-status-delay-seconds":600}}""", 600)]
    public void StatusDelayReadsPersistedSettingAndPreservesLegacyDefault(string json, int seconds)
    {
        using var document = JsonDocument.Parse(json);
        Assert.AreEqual(TimeSpan.FromSeconds(seconds), ExplorerSettings.ReadStatusDelay(document.RootElement));
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(601)]
    [DataRow(1.5)]
    public void InvalidStatusDelayIsReportedInsteadOfSilentlyChangingBehavior(double seconds)
    {
        using var document = JsonDocument.Parse(
            JsonSerializer.Serialize(new { properties = new Dictionary<string, object> { ["powerscripts-status-delay-seconds"] = seconds } }));
        Assert.ThrowsExactly<InvalidDataException>(() => ExplorerSettings.ReadStatusDelay(document.RootElement));
    }
}
