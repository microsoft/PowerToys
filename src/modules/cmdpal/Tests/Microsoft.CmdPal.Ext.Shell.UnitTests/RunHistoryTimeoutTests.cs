// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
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
public class RunHistoryTimeoutTests : CommandPaletteUnitTestBase
{
    private const string AppPath = @"C:\Run Test\app.exe";
    private const string Arguments = "--flag \"two words\"";
    private const string CommandLine = "\"" + AppPath + "\" " + Arguments;

    [TestMethod]
    public void TimedOutHistory_RetriesOnInvocationAndPreservesArgumentsAndIdentity()
    {
        var history = RunPageTests.CreateMockHistoryService([CommandLine]);
        var release = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        history.Setup(service => service.ParseCommandline(CommandLine, string.Empty))
            .Returns(() => release.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
        using var page = new RunListPage(history.Object, null);

        RunCommandLineItem item;
        try
        {
            item = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems().Single());
            Assert.AreEqual(CommandLine, item.TextToSuggest);
            Assert.AreSame(item, page.GetItems().Single());
            history.Verify(service => service.ParseCommandline(CommandLine, string.Empty), Times.Once);
        }
        finally
        {
            release.SetResult(new ParseCommandlineResult { FilePath = AppPath, Arguments = Arguments });
        }

        var launches = new List<(string File, string Args, string Verb)>();
        item.Launch = info => launches.Add((info.FileName, info.Arguments, info.Verb));
        var actions = item.MoreCommands.OfType<CommandContextItem>().ToArray();
        Invoke(item.Command);
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command);
        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command);

        Assert.HasCount(3, launches);
        Assert.AreEqual((AppPath, Arguments, string.Empty), launches[0]);
        Assert.AreEqual((AppPath, Arguments, "RunAs"), launches[1]);
        Assert.AreEqual((AppPath, Arguments, "RunAsUser"), launches[2]);
    }

    [TestMethod]
    public void ResolvedHistory_ReusesTheParsedTarget()
    {
        var history = RunPageTests.CreateMockHistoryService([CommandLine]);
        history.Setup(service => service.ParseCommandline(CommandLine, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = AppPath, Arguments = Arguments });
        using var page = new RunListPage(history.Object, null);
        var item = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems().Single());
        var launches = 0;
        item.Launch = info =>
        {
            Assert.AreEqual((AppPath, Arguments), (info.FileName, info.Arguments));
            launches++;
        };

        Invoke(item.Command);
        Invoke(item.Command);

        Assert.AreEqual(2, launches);
        history.Verify(service => service.ParseCommandline(CommandLine, string.Empty), Times.Once);
    }

    [TestMethod]
    public void FailedRetry_DoesNotLaunchOrSaveTheCommandAndCanRecover()
    {
        var attempts = 0;
        var saved = new List<string>();
        var launches = 0;
        var history = new Mock<IRunHistoryService>();
        var telemetry = new Mock<ITelemetryService>();
        history.Setup(service => service.ParseCommandline(CommandLine, string.Empty))
            .Returns(() => (++attempts) switch
            {
                1 => throw new TimeoutException(),
                2 => new ParseCommandlineResult { Result = -1 },
                3 => default,
                _ => new ParseCommandlineResult { FilePath = AppPath, Arguments = Arguments },
            });
        var item = new RunCommandLineItem(CommandLine, null, default, history.Object, telemetry.Object, RunCommandSource.History, addToHistory: saved.Add)
        {
            Launch = info =>
            {
                Assert.AreEqual((AppPath, Arguments), (info.FileName, info.Arguments));
                launches++;
            },
        };

        for (var i = 0; i < 3; i++)
        {
            Assert.AreEqual(CommandResultKind.ShowToast, Invoke(item.Command).Kind);
        }

        telemetry.Verify(service => service.LogRunCommand(RunCommandSource.History, ShellRunAsType.None, false), Times.Exactly(3));
        Assert.AreEqual(0, launches);
        Assert.IsEmpty(saved);

        Invoke(item.Command);
        Assert.AreEqual(1, launches);
        Assert.AreEqual(CommandLine, saved.Single());
    }

    [TestMethod]
    public void TimedOutFallback_RetriesOnlyWhenInvoked()
    {
        var history = new Mock<IRunHistoryService>();
        var release = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        history.Setup(service => service.ParseCommandline(CommandLine, string.Empty))
            .Returns(() => release.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
        using var fallback = new FallbackExecuteItem(history.Object, Mock.Of<ITelemetryService>(), history.Object.AddRunHistoryItem);

        try
        {
            fallback.UpdateQuery(CommandLine);
            history.Verify(service => service.ParseCommandline(CommandLine, string.Empty), Times.Once);
        }
        finally
        {
            release.SetResult(new ParseCommandlineResult { Result = -1 });
        }

        Assert.IsInstanceOfType<IInvokableCommand>(fallback.Command).Invoke(fallback);

        history.Verify(service => service.ParseCommandline(CommandLine, string.Empty), Times.Exactly(2));
        history.Verify(service => service.AddRunHistoryItem(It.IsAny<string>()), Times.Never);
    }

    [TestMethod]
    public async Task PendingTypedCommand_OnlyRetriesForDirectRunAsDifferentUser()
    {
        var history = RunPageTests.CreateMockHistoryService();
        var release = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        history.Setup(service => service.ParseCommandline(CommandLine, string.Empty))
            .Returns(() => release.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
        history.Setup(service => service.RunCommand(CommandLine, It.IsAny<string>(), false, 0)).Returns(0);
        using var page = new RunListPage(history.Object, null);
        page.UpdateSettings(new RunSettings(RunShell.CommandPrompt, false, false));

        RunCommandLineItem item;
        try
        {
            await UpdatePageAndWaitForItems(page, () => { page.SearchText = CommandLine; }).WaitAsync(TimeSpan.FromSeconds(5));
            item = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems()[0]);
        }
        finally
        {
            release.SetResult(new ParseCommandlineResult { FilePath = AppPath, Arguments = Arguments });
        }

        var launches = new List<(string File, string Args, string Verb)>();
        item.Launch = info => launches.Add((info.FileName, info.Arguments, info.Verb));
        var actions = item.MoreCommands.OfType<CommandContextItem>().ToArray();
        Invoke(item.Command);
        var shell = Invoke(actions[0].Command);
        if (shell.Kind == CommandResultKind.Confirm)
        {
            // The test machine's system directory permissions may require approval.
            shell = RunExecutableTrustTests.Accept(shell);
        }

        Assert.AreEqual(CommandResultKind.Dismiss, shell.Kind);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        history.Verify(service => service.RunCommand(CommandLine, profile, false, 0), Times.Once);
        history.Verify(service => service.ParseCommandline(CommandLine, string.Empty), Times.Once);
        Assert.IsTrue(RunShell.CommandPrompt.Executable.Equals(launches.Single().File, StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(launches.Single().Args, CommandLine);

        Invoke(actions.Single(action => action.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser).Command);
        Assert.HasCount(2, launches);
        Assert.AreEqual((AppPath, Arguments, "RunAsUser"), launches[1]);
    }

    private static ICommandResult Invoke(ICommand? command)
    {
        return Assert.IsInstanceOfType<IInvokableCommand>(command).Invoke(null);
    }
}
