// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Run;
using Microsoft.CmdPal.Ext.UnitTestBase;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.Ext.Shell.UnitTests;

[TestClass]
public class RunTelemetryTests : CommandPaletteUnitTestBase
{
    [TestMethod]
    public async Task PathSearch_ReportsOnlyCountsAndResolutionMetrics()
    {
        var query = Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hos");
        var history = RunPageTests.CreateMockHistoryService();
        history.Setup(service => service.ParseCommandline(query, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = query, Arguments = string.Empty });
        var telemetry = new Mock<ITelemetryService>();
        using var page = new RunListPage(history.Object, telemetry.Object);

        await UpdatePageAndWaitForItems(page, () => page.SearchText = query).WaitAsync(TimeSpan.FromSeconds(10));

        AssertEventFields(telemetry, "BuildListItems_PathResolution", "withLeadingTilde", "couldResolvePath", "isFile", "durationMs", "result");
        AssertEventFields(telemetry, "BuildItemsForDirectory", "fileCount");
        AssertEventFields(telemetry, "CreatePathItems_Filtered", "filteredCount");
        telemetry.Verify(service => service.LogEvent(It.IsAny<string>(), null), Times.Never);
    }

    [TestMethod]
    public void History_ExcludesTargetsAndArguments()
    {
        const string query = @"C:\Private\example.exe --private";
        var history = RunPageTests.CreateMockHistoryService([query]);
        history.Setup(service => service.ParseCommandline(query, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = @"C:\Private\example.exe", Arguments = "--private" });
        var telemetry = new Mock<ITelemetryService>();

        using var page = new RunListPage(history.Object, telemetry.Object);
        var item = page.GetItems().Single();

        Assert.AreEqual(query, item.TextToSuggest);
        AssertEventFields(telemetry, "LoadHistoryItem", "hasItem", "timedOut", "totalMs", "parseMs", "isUri", "parseResult");
    }

    [TestMethod]
    public void FailedLaunch_ExcludesCommandAndArguments()
    {
        var telemetry = new Mock<ITelemetryService>();
        var missingPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "example.exe");
        var item = new RunExeItem("example.exe", "--private", missingPath, null, telemetry.Object);

        item.Run();

        telemetry.Verify(service => service.LogRunCommand(nameof(RunExeItem), false, false), Times.Once);
        telemetry.VerifyNoOtherCalls();
    }

    private static void AssertEventFields(Mock<ITelemetryService> telemetry, string eventName, params string[] expectedFields)
    {
        var call = telemetry.Invocations.Single(invocation =>
            invocation.Method.Name == nameof(ITelemetryService.LogEvent) && Equals(invocation.Arguments[0], eventName));
        var properties = (IDictionary<string, object>?)call.Arguments[1];
        Assert.IsNotNull(properties, eventName);
        CollectionAssert.AreEquivalent(expectedFields, properties.Keys.ToArray(), eventName);
        foreach (var (key, value) in properties)
        {
            Assert.IsNotInstanceOfType<string>(value, key);
        }
    }
}
