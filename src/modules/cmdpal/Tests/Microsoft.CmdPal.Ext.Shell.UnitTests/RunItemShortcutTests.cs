// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.IO;
using System.Linq;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Run;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.Ext.Shell.UnitTests;

[TestClass]
public class RunItemShortcutTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RunItem_RequestsBothRunAsShortcuts(bool commandLine)
    {
        var path = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var item = commandLine
            ? (ListItem)new RunCommandLineItem("cmd /c echo test", new ParseCommandlineResult { FilePath = path }, default, Mock.Of<IRunHistoryService>(), null, RunCommandSource.RunPage)
            : new RunExeItem("cmd", "/c echo test", path, null);

        var commands = item.MoreCommands.OfType<CommandContextItem>();
        Assert.HasCount(1, commands.Where(command => command.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator));
        Assert.HasCount(1, commands.Where(command => command.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser));
    }

    [TestMethod]
    public void HistoryItem_RequestsBothRunAsShortcuts()
    {
        var result = new ParseCommandlineResult
        {
            Result = 0,
            FilePath = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = "/c echo test",
        };

        var item = RunDialogHelpers.CreateListItemForCommandResult("cmd /c echo test", result, default, Mock.Of<IRunHistoryService>(), null);

        Assert.IsNotNull(item);
        var commands = item.MoreCommands.OfType<CommandContextItem>();
        Assert.HasCount(1, commands.Where(command => command.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator));
        Assert.HasCount(1, commands.Where(command => command.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser));
    }

    [TestMethod]
    public void FallbackItem_RequestsBothRunAsShortcuts()
    {
        var historyService = new Mock<IRunHistoryService>();
        historyService.Setup(service => service.ParseCommandline("cmd /c echo test", string.Empty)).Returns(new ParseCommandlineResult
        {
            Result = 0,
            FilePath = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = "/c echo test",
        });
        using var item = new FallbackExecuteItem(historyService.Object, Mock.Of<ITelemetryService>(), historyService.Object.AddRunHistoryItem);

        item.UpdateQuery("cmd /c echo test");

        var commands = item.MoreCommands.OfType<CommandContextItem>();
        Assert.HasCount(1, commands.Where(command => command.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator));
        Assert.HasCount(1, commands.Where(command => command.RequestedShortcut == WellKnownKeyChords.RunAsDifferentUser));
    }
}
