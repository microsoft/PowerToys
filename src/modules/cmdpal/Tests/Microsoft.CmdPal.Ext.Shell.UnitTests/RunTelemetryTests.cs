// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Run;
using Microsoft.CmdPal.Ext.UnitTestBase;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using static Microsoft.CommandPalette.Extensions.Toolkit.ShellHelpers;

namespace Microsoft.CmdPal.Ext.Shell.UnitTests;

[TestClass]
public class RunTelemetryTests : CommandPaletteUnitTestBase
{
    [TestMethod]
    public async Task PathSearch_ReportsOnlyCountsAndResolutionMetrics()
    {
        const string query = @"C:\Private\sys";
        var history = RunPageTests.CreateMockHistoryService();
        history.Setup(service => service.ParseCommandline(query, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = query, Arguments = string.Empty });
        var telemetry = new Mock<ITelemetryService>();
        using var page = new RunListPage(history.Object, telemetry.Object, _ => [@"C:\Private\System32"]);

        page.SearchText = query;
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));

        var suggestions = page.GetItems().OfType<RunExeItem>().ToArray();
        Assert.IsNotEmpty(suggestions);
        Assert.IsTrue(suggestions.All(item => item.Source == RunCommandSource.PathSuggestion));
        telemetry.Verify(service => service.LogRunCommand(It.IsAny<RunCommandSource>(), It.IsAny<ShellRunAsType>(), It.IsAny<bool>()), Times.Never);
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
    public void RunExeItem_UsesUnspecifiedSourceWhenOmitted()
    {
        var item = new RunExeItem("example.exe", string.Empty, @"C:\example.exe", null);

        Assert.AreEqual(RunCommandSource.Unspecified, item.Source);
    }

    [TestMethod]
    public void FailedLaunch_ExcludesCommandAndArguments()
    {
        var telemetry = new Mock<ITelemetryService>();
        var missingPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "example.exe");
        var query = $"{missingPath} --private";
        var history = new Mock<IRunHistoryService>();
        history.Setup(service => service.ParseCommandline(query, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = missingPath, Arguments = "--private" });
        using var fallback = new FallbackExecuteItem(history.Object, telemetry.Object, history.Object.AddRunHistoryItem);
        fallback.UpdateQuery(query);

        Assert.IsInstanceOfType<IInvokableCommand>(fallback.Command).Invoke(fallback);

        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.Fallback, ShellRunAsType.None, false), Times.Once);
        telemetry.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void History_ReportsLaunchOnlyWhenInvoked()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "example.exe");
        var history = RunPageTests.CreateMockHistoryService([missingPath]);
        history.Setup(service => service.ParseCommandline(missingPath, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = missingPath, Arguments = string.Empty });
        var telemetry = new Mock<ITelemetryService>();
        using var page = new RunListPage(history.Object, telemetry.Object);

        var item = page.GetItems().Single();
        telemetry.Verify(service => service.LogRunCommand(It.IsAny<RunCommandSource>(), It.IsAny<ShellRunAsType>(), It.IsAny<bool>()), Times.Never);
        telemetry.Invocations.Clear();

        Assert.IsInstanceOfType<IInvokableCommand>(item.Command).Invoke(item);

        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.History, ShellRunAsType.None, false), Times.Once);
        telemetry.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void HistoryUri_ReportsOutcomeWithoutTarget()
    {
        var parsed = new ParseCommandlineResult
        {
            IsUri = true,
            FilePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "example.exe"),
            Arguments = string.Empty,
        };
        var telemetry = new Mock<ITelemetryService>();

        var history = new Mock<IRunHistoryService>();
        var item = RunDialogHelpers.CreateListItemForCommandResult(parsed.FilePath, parsed, default, history.Object, telemetry.Object, addToHistory: history.Object.AddRunHistoryItem);
        Assert.IsNotNull(item);
        var command = Assert.IsInstanceOfType<OpenUrlWithHistoryCommand>(item.Command);
        telemetry.VerifyNoOtherCalls();

        command.Invoke();

        history.Verify(service => service.AddRunHistoryItem(It.IsAny<string>()), Times.Never);
        telemetry.Verify(service => service.LogOpenUri(false, false), Times.Once);
        telemetry.VerifyNoOtherCalls();
    }

    [TestMethod]
    [DataRow(ShellRunAsType.None, unchecked((int)0x80070002))]
    [DataRow(ShellRunAsType.Administrator, unchecked((int)0x800704C7))]
    public async Task RunPage_ReportsFailedLaunchWithoutCommandTextOrDuplicateError(ShellRunAsType runAs, int error)
    {
        const string query = "example.exe --private";
        var history = RunPageTests.CreateMockHistoryService();
        history.Setup(service => service.ParseCommandline(query, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = "example.exe", Arguments = "--private" });
        history.Setup(service => service.RunCommand(query, It.IsAny<string>(), It.IsAny<bool>(), 0)).Returns(error);
        var telemetry = new Mock<ITelemetryService>();
        using var page = new RunListPage(history.Object, telemetry.Object);
        page.SearchText = query;
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));
        var item = page.GetItems().Single();
        var command = runAs == ShellRunAsType.None
            ? item.Command
            : item.MoreCommands.OfType<CommandContextItem>().Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command;
        telemetry.Invocations.Clear();

        var result = Assert.IsInstanceOfType<IInvokableCommand>(command).Invoke(item);

        Assert.AreEqual(CommandResultKind.Dismiss, result.Kind);
        history.Verify(service => service.AddRunHistoryItem(It.IsAny<string>()), Times.Never);
        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.RunPage, runAs, false), Times.Once);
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
