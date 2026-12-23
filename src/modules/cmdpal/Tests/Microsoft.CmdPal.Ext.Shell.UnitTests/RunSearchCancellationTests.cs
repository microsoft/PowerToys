// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Run;
using Microsoft.CmdPal.Ext.UnitTestBase;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.Ext.Shell.UnitTests;

[TestClass]
public class RunSearchCancellationTests : CommandPaletteUnitTestBase
{
    [TestMethod]
    [DataRow("second", false)]
    [DataRow(@"~\tools\app.exe", true)]
    public async Task PathSearch_ReportsOnlyTheActiveSearchTimeout(string query, bool withLeadingTilde)
    {
        // Keep both synchronous parses pending until the searches have finished.
        var pending = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var history = RunPageTests.CreateMockHistoryService();
        history.Setup(service => service.ParseCommandline(It.IsAny<string>(), string.Empty))
            .Returns(() => pending.Task.GetAwaiter().GetResult());
        var telemetry = new Mock<ITelemetryService>();
        using var page = new RunListPage(history.Object, telemetry.Object);

        try
        {
            page.SearchText = "~first";
            var superseded = page.CurrentSearchTask;
            page.SearchText = query;
            await Task.WhenAll(superseded, page.CurrentSearchTask).WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            pending.TrySetResult(default);
        }

        var expectedPath = withLeadingTilde ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"tools\app.exe") : query;
        AssertRunCommand(page, query, expectedPath);
        var properties = GetPathResolutionEvent(telemetry);
        Assert.AreEqual(withLeadingTilde, (bool)properties["withLeadingTilde"]);
        Assert.IsFalse((bool)properties["couldResolvePath"]);
        Assert.IsFalse((bool)properties["isFile"]);
        Assert.AreEqual(RunDialogHelpers.E_WAITTIMEOUT, (int)properties["result"]);
    }

    [TestMethod]
    public async Task PathSearch_ReportsUnexpectedParserFailure()
    {
        var history = RunPageTests.CreateMockHistoryService();
        history.Setup(service => service.ParseCommandline("example", string.Empty)).Throws(new InvalidOperationException());
        var telemetry = new Mock<ITelemetryService>();
        using var page = new RunListPage(history.Object, telemetry.Object);

        page.SearchText = "example";
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));

        AssertRunCommand(page, "example");
        var properties = GetPathResolutionEvent(telemetry);
        Assert.IsFalse((bool)properties["couldResolvePath"]);
        Assert.AreEqual(unchecked((int)0x8000FFFF), (int)properties["result"]);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CanceledParse_DoesNotPublishItems(bool dispose)
    {
        var pending = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ScopeExit(() => pending.TrySetResult(default));
        var history = RunPageTests.CreateMockHistoryService();
        history.Setup(service => service.ParseCommandline("first", string.Empty))
            .Returns(() => pending.Task.GetAwaiter().GetResult());

        // Cancel on a thread where WaitAsync can resume inline during Cancel().
        await Task.Run(async () =>
        {
            var notifications = 0;
            Task superseded;
            using (var page = new RunListPage(history.Object, telemetryService: null))
            {
                page.ItemsChanged += (_, _) => Interlocked.Increment(ref notifications);
                page.SearchText = "first";
                superseded = page.CurrentSearchTask;
                if (!dispose)
                {
                    page.SearchText = string.Empty;
                }
            }

            await superseded.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(dispose ? 0 : 1, notifications);
        });
    }

    private static void AssertRunCommand(RunListPage page, string input, string? expectedPath = null)
    {
        var command = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems().FirstOrDefault());
        Assert.IsInstanceOfType<RunCommandCommand>(command.Command);
        Assert.AreEqual(expectedPath ?? input, command.FullPath);
        Assert.AreEqual(input, command.TextToSuggest);
        Assert.AreEqual(input, command.Subtitle);
    }

    private static IDictionary<string, object> GetPathResolutionEvent(Mock<ITelemetryService> telemetry)
    {
        var call = telemetry.Invocations.Single(invocation =>
            invocation.Method.Name == nameof(ITelemetryService.LogEvent) && Equals(invocation.Arguments[0], "BuildListItems_PathResolution"));
        return Assert.IsInstanceOfType<IDictionary<string, object>>(call.Arguments[1]);
    }
}
