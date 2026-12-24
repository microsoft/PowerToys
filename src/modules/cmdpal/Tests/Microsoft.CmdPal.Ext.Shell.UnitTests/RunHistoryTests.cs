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

namespace Microsoft.CmdPal.Ext.Shell.UnitTests;

[TestClass]
public class RunHistoryTests : CommandPaletteUnitTestBase
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [TestMethod]
    public async Task FirstGetItems_FiltersHistoryForPrefilledSearch()
    {
        var history = CreateHistory("calc.exe", "note", "notepad.exe", "onenote.exe");
        using var page = new RunListPage(history.Object, null);

        page.SearchText = "NOTE";
        await page.CurrentSearchTask.WaitAsync(Timeout);

        var items = page.GetItems();
        Assert.HasCount(2, items);
        Assert.IsInstanceOfType<RunCommandLineItem>(items[0]);
        Assert.AreEqual("NOTE", items[0].TextToSuggest);
        Assert.AreEqual("notepad.exe", items[1].Title);
    }

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, true)]
    [DataRow(false, false)]
    public async Task Invoke_RefreshesHistoryOnNextSearchOnlyAfterSuccess(bool asAdmin, bool success)
    {
        const string command = "notepad.exe";
        var history = CreateHistory("calc.exe");
        history.Setup(service => service.RunCommand(command, It.IsAny<string>(), asAdmin, 0)).Returns(success ? 0 : -1);
        using var page = new RunListPage(history.Object, null);
        var original = page.GetItems().Single();

        page.SearchText = command;
        var search = page.CurrentSearchTask;
        await search.WaitAsync(Timeout);
        var item = page.GetItems().Single();
        var action = asAdmin
            ? item.MoreCommands.OfType<CommandContextItem>().Single(command => command.RequestedShortcut == WellKnownKeyChords.RunAsAdministrator).Command
            : item.Command;
        Assert.IsInstanceOfType<IInvokableCommand>(action).Invoke(item);

        // The launch callback must not reparse history or start another search.
        Assert.AreSame(search, page.CurrentSearchTask);
        history.Verify(service => service.GetRunHistory(), Times.Once);
        history.Verify(service => service.ParseCommandline(command, string.Empty), Times.Once);
        history.Verify(service => service.AddRunHistoryItem(command), success ? Times.Once() : Times.Never());

        page.SearchText = "note";
        await page.CurrentSearchTask.WaitAsync(Timeout);
        var matches = page.GetItems();
        Assert.HasCount(success ? 2 : 1, matches);
        Assert.AreEqual("note", matches[0].TextToSuggest);
        if (success)
        {
            Assert.AreEqual(command, matches[1].Title);
        }

        page.SearchText = string.Empty;
        var all = page.GetItems();
        Assert.HasCount(success ? 2 : 1, all);
        Assert.AreSame(original, all[^1]);
        history.Verify(service => service.GetRunHistory(), Times.Exactly(success ? 2 : 1));
    }

    [TestMethod]
    public void AddToHistory_RefreshesOrderWithoutReparsingExistingItems()
    {
        var history = CreateHistory("calc.exe", "notepad.exe");
        using var page = new RunListPage(history.Object, null);
        var original = page.GetItems();

        page.AddToHistory("notepad.exe");
        page.AddToHistory("  ");

        var refreshed = page.GetItems();
        Assert.HasCount(2, refreshed);
        Assert.AreSame(original[1], refreshed[0]);
        Assert.AreSame(original[0], refreshed[1]);
        history.Verify(service => service.AddRunHistoryItem(It.IsAny<string>()), Times.Once);
        history.Verify(service => service.ParseCommandline(It.IsAny<string>(), string.Empty), Times.Exactly(2));
    }

    [TestMethod]
    public async Task HistoryLoad_DoesNotLoseConcurrentAddOrOverwriteNewerSearch()
    {
        var history = CreateHistory("calc.exe");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        history.SetupSequence(service => service.GetRunHistory())
            .Returns(() =>
            {
                started.TrySetResult();
                release.Task.WaitAsync(Timeout).GetAwaiter().GetResult();
                return ["calc.exe"];
            })
            .Returns(["notepad.exe", "calc.exe"]);
        using var page = new RunListPage(history.Object, null);

        var loading = Task.Run(page.GetItems);
        try
        {
            await started.Task.WaitAsync(Timeout);
            page.AddToHistory("notepad.exe");
            page.SearchText = "note";
            await page.CurrentSearchTask.WaitAsync(Timeout);
        }
        finally
        {
            release.TrySetResult();
        }

        var first = await loading.WaitAsync(Timeout);
        Assert.IsFalse(first.Any(item => item.Title == "calc.exe"));
        var refreshed = page.GetItems();
        Assert.HasCount(2, refreshed);
        Assert.AreEqual("note", refreshed[0].TextToSuggest);
        Assert.AreEqual("notepad.exe", refreshed[1].Title);
    }

    private static Mock<IRunHistoryService> CreateHistory(params string[] commands)
    {
        var items = new List<string>(commands);
        var history = new Mock<IRunHistoryService>(MockBehavior.Strict);
        history.Setup(service => service.GetRunHistory()).Returns(() => items.ToArray());
        history.Setup(service => service.AddRunHistoryItem(It.IsAny<string>())).Callback<string>(command =>
        {
            items.Remove(command);
            items.Insert(0, command);
        });
        history.Setup(service => service.ParseCommandline(It.IsAny<string>(), string.Empty))
            .Returns((string text, string _) => new ParseCommandlineResult { FilePath = text, Arguments = string.Empty });
        return history;
    }
}
