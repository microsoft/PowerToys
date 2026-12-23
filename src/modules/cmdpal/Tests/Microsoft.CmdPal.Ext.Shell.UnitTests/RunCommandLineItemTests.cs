// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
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
public class RunCommandLineItemTests : CommandPaletteUnitTestBase
{
    private const string ShellQuery = "my-alias \"two words\"; Write-Output 'ěšč'";

    private static readonly ParseCommandlineResult Parsed = new()
    {
        FilePath = @"C:\Tools\resolved.exe",
        Arguments = "parsed arguments",
    };

    [TestMethod]
    public void TypedDirectAction_UsesRunDialogExceptForDifferentUser()
    {
        var history = new Mock<IRunHistoryService>();
        var telemetry = new Mock<ITelemetryService>();
        var item = new RunCommandLineItem(ShellQuery, Parsed, history.Object, telemetry.Object, RunCommandSource.RunPage)
        {
            Launch = info =>
            {
                Assert.IsTrue(info.UseShellExecute);
                Assert.AreEqual((Parsed.FilePath, Parsed.Arguments, "RunAsUser"), (info.FileName, info.Arguments, info.Verb));
                Assert.AreEqual(string.Empty, info.WorkingDirectory);
            },
        };

        Invoke(item.Command);
        var actions = item.MoreCommands.OfType<CommandContextItem>();
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command);
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command);

        history.Verify(service => service.RunCommand(ShellQuery, string.Empty, false, 0), Times.Once);
        history.Verify(service => service.RunCommand(ShellQuery, string.Empty, true, 0), Times.Once);
        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.RunPage, ShellRunAsType.None, true), Times.Once);
        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.RunPage, ShellRunAsType.Administrator, true), Times.Once);
        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.RunPage, ShellRunAsType.OtherUser, true), Times.Once);
        telemetry.VerifyNoOtherCalls();
    }

    [TestMethod]
    [DataRow(@"~\Documents")]
    [DataRow(@"\Windows")]
    public void History_ParsesTheExpandedTargetAndKeepsTheOriginalCommand(string query)
    {
        var expected = query.StartsWith('~')
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents")
            : Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Windows");
        var history = RunPageTests.CreateMockHistoryService([query]);
        history.Setup(service => service.ParseCommandline(expected, string.Empty)).Returns(new ParseCommandlineResult { FilePath = expected });
        using var page = new RunListPage(history.Object, null);

        var item = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems().Single());

        Assert.AreEqual(query, item.TextToSuggest);
        Assert.AreEqual(expected, item.FullPath);
        history.Verify(service => service.ParseCommandline(expected, string.Empty), Times.Once);
    }

    [TestMethod]
    public async Task TypedCommand_ExpandsVariablesForDirectLaunchOnly()
    {
        const string query = @"%SystemRoot%\System32\cmd.exe /c echo %SystemRoot%";
        var expanded = Environment.ExpandEnvironmentVariables(query);
        var history = RunPageTests.CreateMockHistoryService();
        history.Setup(service => service.ParseCommandline(expanded, string.Empty)).Returns(Parsed);
        using var page = new RunListPage(history.Object, null);

        await UpdatePageAndWaitForItems(page, () => { page.SearchText = query; });
        var item = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems()[0]);

        Assert.AreEqual(Parsed.FilePath, item.FullPath);
        Assert.AreEqual(query, item.TextToSuggest);
        history.Verify(service => service.ParseCommandline(expanded, string.Empty), Times.Once);
    }

    [TestMethod]
    public async Task TypedUri_ClearsPreviousFolderSuggestions()
    {
        var folder = Directory.CreateTempSubdirectory();
        using var cleanup = new ScopeExit(() => folder.Delete(recursive: true));
        folder.CreateSubdirectory("example");
        using var page = new RunListPage(RunPageTests.CreateMockHistoryService().Object, null);
        page.SearchText = folder.FullName + Path.DirectorySeparatorChar;
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.HasCount(2, page.GetItems());

        await UpdatePageAndWaitForItems(page, () => { page.SearchText = "ms-settings:"; });

        Assert.AreEqual("ms-settings:", page.GetItems().Single().TextToSuggest);
    }

    [TestMethod]
    public async Task SlowDirectoryCheck_PreservesParsedExecutableAndArguments()
    {
        var history = new Mock<IRunHistoryService>();
        history.Setup(service => service.ParseCommandline(ShellQuery, string.Empty)).Returns(Parsed);
        using var release = new ManualResetEventSlim();

        try
        {
            var result = await RunDialogHelpers.ResolveCommandLineAsync(
                ShellQuery,
                history.Object,
                directoryExists: _ => release.Wait(TimeSpan.FromSeconds(5)));

            Assert.IsTrue(result.TimedOut);
            Assert.AreEqual(Parsed.FilePath, result.Parsed?.FilePath);
            Assert.AreEqual(Parsed.Arguments, result.Parsed?.Arguments);
            Assert.IsFalse(result.IsDirectory);
        }
        finally
        {
            release.Set();
        }
    }

    [TestMethod]
    [DataRow(1223, CommandResultKind.Dismiss)]
    [DataRow(2, CommandResultKind.ShowToast)]
    public void FailedLaunch_OnlyShowsAnErrorForFailuresOtherThanCancellation(int error, CommandResultKind expected)
    {
        var history = new Mock<IRunHistoryService>();
        var telemetry = new Mock<ITelemetryService>();
        var item = new RunCommandLineItem(ShellQuery, Parsed, history.Object, telemetry.Object, RunCommandSource.Fallback)
        {
            Launch = info =>
            {
                Assert.AreEqual("RunAs", info.Verb);
                throw new Win32Exception(error);
            },
        };

        var admin = item.MoreCommands.OfType<CommandContextItem>().Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator);
        var result = Assert.IsInstanceOfType<IInvokableCommand>(admin.Command).Invoke(item);

        Assert.AreEqual(expected, result.Kind);
        history.Verify(service => service.AddRunHistoryItem(It.IsAny<string>()), Times.Never);
        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.Fallback, ShellRunAsType.Administrator, false), Times.Once);
    }

    [TestMethod]
    public void Fallback_ClearingQueryRemovesPreviousActions()
    {
        var history = new Mock<IRunHistoryService>();
        history.Setup(service => service.ParseCommandline(ShellQuery, string.Empty)).Returns(Parsed);
        using var fallback = new FallbackExecuteItem(history.Object, Mock.Of<ITelemetryService>(), history.Object.AddRunHistoryItem);
        fallback.UpdateQuery(ShellQuery);
        Assert.IsNotEmpty(fallback.MoreCommands);

        fallback.UpdateQuery(string.Empty);

        Assert.IsNull(fallback.Command);
        Assert.IsEmpty(fallback.MoreCommands);
        Assert.IsEmpty(fallback.Subtitle);
    }

    private static ICommandResult Invoke(ICommand? command)
    {
        return Assert.IsInstanceOfType<IInvokableCommand>(command).Invoke(null);
    }
}
