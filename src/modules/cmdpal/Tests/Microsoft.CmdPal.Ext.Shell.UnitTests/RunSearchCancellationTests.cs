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
using Microsoft.CmdPal.Ext.Shell.Helpers;
using Microsoft.CmdPal.Ext.Shell.Properties;
using Microsoft.CmdPal.Ext.UnitTestBase;
using Microsoft.CommandPalette.Extensions;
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
        // Keep both synchronous parses pending through the active search's timeout.
        var pending = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var history = RunPageTests.CreateMockHistoryService();
        history.Setup(service => service.ParseCommandline(It.IsAny<string>(), string.Empty))
            .Returns(() => pending.Task.GetAwaiter().GetResult());
        var telemetry = new Mock<ITelemetryService>();
        var timeout = WaitForPathResolution(telemetry);
        using var release = new ScopeExit(() => pending.TrySetResult(default));
        using var page = new RunListPage(history.Object, telemetry.Object);

        page.SearchText = "~first";
        var superseded = page.CurrentSearchTask;
        var firstUpdate = UpdatePageAndWaitForItems(page, () => page.SearchText = query);
        await Task.WhenAll(superseded, firstUpdate, timeout).WaitAsync(TimeSpan.FromSeconds(10));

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
    [DoNotParallelize]
    [DataRow("")]
    [DataRow("exam")]
    public async Task SupersededDirectorySearch_DoesNotRestoreThePreviousCommandOrFilterHistory(string replacement)
    {
        const string historyItem = "example.exe";
        var folder = Path.TrimEndingDirectorySeparator(Environment.SystemDirectory) + Path.DirectorySeparatorChar;
        var history = RunPageTests.CreateMockHistoryService([historyItem]);
        UseLiteralPaths(history);
        var pending = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        history.Setup(service => service.ParseCommandline("exam", string.Empty))
            .Returns(() => pending.Task.GetAwaiter().GetResult());

        var telemetry = new Mock<ITelemetryService>();
        var wait = TimeSpan.FromSeconds(10);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var page = new RunListPage(history.Object, telemetry.Object, _ =>
        {
            started.TrySetResult();
            release.Task.WaitAsync(wait).GetAwaiter().GetResult();
            return [historyItem];
        });
        _ = page.GetItems();

        try
        {
            page.SearchText = folder;
            var superseded = page.CurrentSearchTask;
            await started.Task.WaitAsync(wait);
            page.SearchText = replacement;
            await Task.WhenAll(superseded, page.CurrentSearchTask).WaitAsync(wait);
        }
        finally
        {
            pending.TrySetResult(default);
            release.TrySetResult();
        }

        var items = page.GetItems();
        Assert.IsFalse(items.Any(item => item.TextToSuggest == folder));
        Assert.IsTrue(items.Any(item => item.TextToSuggest == historyItem));
        telemetry.Verify(service => service.LogEvent("BuildItemsForDirectory", It.IsAny<IDictionary<string, object>?>()), Times.Never);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task DisposedPage_CancelsQueuedListingAndDoesNotReportAnEmptyFolder()
    {
        var wait = TimeSpan.FromSeconds(10);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var history = RunPageTests.CreateMockHistoryService();
        UseLiteralPaths(history);
        var telemetry = new Mock<ITelemetryService>();
        var listings = 0;
        var updates = 0;

        try
        {
            Task queued;
            using (var page = new RunListPage(history.Object, telemetry.Object, _ =>
            {
                listings++;
                started.TrySetResult();
                release.Task.WaitAsync(wait).GetAwaiter().GetResult();
                return [];
            }))
            {
                page.ItemsChanged += (_, _) => Interlocked.Increment(ref updates);
                var first = UpdatePageAndWaitForItems(page, () => page.SearchText = @"C:\Tools\");
                await Task.WhenAll(first, started.Task).WaitAsync(wait);
                var active = page.CurrentSearchTask;

                // The next directory must wait behind the running Shell call.
                await UpdatePageAndWaitForItems(page, () => page.SearchText = @"C:\Other\").WaitAsync(wait);
                queued = page.CurrentSearchTask;
                await active.WaitAsync(wait);
                Assert.IsFalse(queued.IsCompleted);
            }

            await queued.WaitAsync(wait);
        }
        finally
        {
            release.TrySetResult();
        }

        // Drain the worker so the assertions also cover queued calls after disposal.
        await StaHelperService.RunOnStaAsync(() => true).WaitAsync(wait);
        Assert.AreEqual(1, listings);
        Assert.AreEqual(2, updates);
        telemetry.Verify(service => service.LogEvent("BuildItemsForDirectory", It.IsAny<IDictionary<string, object>?>()), Times.Never);
    }

    [TestMethod]
    [DoNotParallelize]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SlowDirectory_ReusesListingAndFiltersForLatestPrefix(bool resolvesToFile)
    {
        var wait = TimeSpan.FromSeconds(10);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var history = RunPageTests.CreateMockHistoryService();
        UseLiteralPaths(history);
        var telemetry = new Mock<ITelemetryService>();
        var listings = 0;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + Path.DirectorySeparatorChar;
        var target = resolvesToFile ? typeof(RunSearchCancellationTests).Assembly.Location : profile + "al";
        history.Setup(service => service.ParseCommandline(profile + "al", string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = target, Arguments = string.Empty });
        using var page = new RunListPage(history.Object, telemetry.Object, path =>
        {
            listings++;
            started.TrySetResult();
            release.Task.WaitAsync(wait).GetAwaiter().GetResult();
            return [path + "alpha.txt", path + "apple.txt", path + "beta.txt"];
        });

        try
        {
            var first = UpdatePageAndWaitForItems(page, () => page.SearchText = profile);
            await Task.WhenAll(first, started.Task).WaitAsync(wait);
            var unfiltered = page.CurrentSearchTask;
            page.SearchText = profile + "a";
            var partial = page.CurrentSearchTask;
            var latest = UpdatePageAndWaitForItems(page, () => page.SearchText = @"~\al");
            await Task.WhenAll(unfiltered, partial, latest).WaitAsync(wait);

            Assert.AreEqual(@"~\al", page.GetItems().Single().TextToSuggest);
            Assert.IsFalse(page.CurrentSearchTask.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
        }

        await page.CurrentSearchTask.WaitAsync(wait);
        AssertRunCommand(page, @"~\al", target);
        var suggestion = page.GetItems().OfType<RunExeItem>().Single();
        Assert.AreEqual(@"~\alpha.txt", suggestion.TextToSuggest);
        Assert.AreEqual(profile + "alpha.txt", suggestion.FullPath);

        page.SearchText = profile + "b";
        await page.CurrentSearchTask.WaitAsync(wait);
        Assert.AreEqual(profile + "beta.txt", page.GetItems().OfType<RunExeItem>().Single().TextToSuggest);
        Assert.AreEqual(1, listings);
        telemetry.Verify(service => service.LogEvent("BuildItemsForDirectory", It.IsAny<IDictionary<string, object>?>()), Times.Once);
    }

    [TestMethod]
    public async Task PathSearch_TimeoutClearsPreviousDirectorySuggestions()
    {
        var query = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "sys");
        var history = RunPageTests.CreateMockHistoryService();
        history.Setup(service => service.ParseCommandline(query, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = query, Arguments = string.Empty });
        var pending = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        history.Setup(service => service.ParseCommandline("slow", string.Empty))
            .Returns(() => pending.Task.GetAwaiter().GetResult());
        using var page = new RunListPage(history.Object, telemetryService: null);

        page.SearchText = query;
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsNotEmpty(page.GetItems().OfType<RunExeItem>());

        try
        {
            page.SearchText = "slow";
            await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.IsEmpty(page.GetItems().OfType<RunExeItem>());
        }
        finally
        {
            pending.TrySetResult(default);
        }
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

    [TestMethod]
    [DataRow(@"\\")]
    [DataRow(@"\\srv")]
    public async Task PathSearch_IncompleteUncPathSkipsDirectoryListing(string query)
    {
        // Keep the file probe local even if the implementation checks the parsed path.
        await AssertSearchSkipsDirectoryListingAsync(query, string.Empty);
    }

    [TestMethod]
    public async Task PathSearch_UncachedFileSkipsDirectoryListing()
    {
        var file = typeof(RunSearchCancellationTests).Assembly.Location;
        await AssertSearchSkipsDirectoryListingAsync(file, file);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task PathSearch_BrowsesShellAndFileUris(bool useShellUri)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar;
        var query = useShellUri ? @"shell:Windows\" : new Uri(windows).AbsoluteUri;
        var history = RunPageTests.CreateMockHistoryService();
        using var page = new RunListPage(history.Object, telemetryService: null);

        page.SearchText = query;
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));

        AssertRunCommand(page, query);
        Assert.IsTrue(page.GetItems().OfType<RunExeItem>().Any(item => item.Title.Equals("System32", StringComparison.OrdinalIgnoreCase)));
    }

    [TestMethod]
    public async Task PathSearch_WebUriSkipsDirectoryListing()
    {
        await AssertSearchSkipsDirectoryListingAsync("https://example.com/");
    }

    [TestMethod]
    [DataRow("alpha", "", false, null)]
    [DataRow(@"\alpha.txt /test", "/test", false, null)]
    [DataRow(@"\alpha.txt", "", false, null)]
    [DataRow(@"\alp", "", false, "alpha.txt")]
    [DataRow(@"\alp", "", true, "alpha.txt")]
    [DataRow(@"\other\alp", "", true, null)]
    public async Task PathSearch_UsesOnlySuggestionsForTheTypedPrefix(string input, string arguments, bool timeout, string? expectedSuggestion)
    {
        var directory = Directory.CreateTempSubdirectory();
        using var cleanup = new ScopeExit(() => directory.Delete(recursive: true));
        var folder = directory.FullName + Path.DirectorySeparatorChar;
        var file = folder + "alpha.txt";
        File.WriteAllText(file, string.Empty);

        var query = input.StartsWith(Path.DirectorySeparatorChar) ? directory.FullName + input : input;
        var history = RunPageTests.CreateMockHistoryService();
        history.Setup(service => service.ParseCommandline(folder, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = folder, Arguments = string.Empty });
        var parsed = new ParseCommandlineResult { FilePath = file, Arguments = arguments };
        var pending = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ScopeExit(() => pending.TrySetResult(parsed));
        history.Setup(service => service.ParseCommandline(query, string.Empty))
            .Returns(() => timeout ? pending.Task.GetAwaiter().GetResult() : parsed);
        var listings = 0;
        using var page = new RunListPage(history.Object, null, path =>
        {
            listings++;
            return [path + "alpha.txt", path + "beta.txt"];
        });

        page.SearchText = folder;
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.HasCount(2, page.GetItems().OfType<RunExeItem>());

        var firstUpdate = UpdatePageAndWaitForItems(page, () => page.SearchText = query);
        await (timeout ? firstUpdate : page.CurrentSearchTask).WaitAsync(TimeSpan.FromSeconds(10));

        AssertRunCommand(page, query, timeout ? query : file);
        var suggestions = page.GetItems().OfType<RunExeItem>().Select(item => item.Title).ToArray();
        if (expectedSuggestion is null)
        {
            Assert.IsEmpty(suggestions);
        }
        else
        {
            Assert.AreEqual(expectedSuggestion, suggestions.Single());
        }

        pending.TrySetResult(parsed);
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(1, listings);
    }

    [TestMethod]
    public async Task PathSearch_KeepsHistoryWithArgumentsAlongsideTheFile()
    {
        const string folder = @"C:\Tools\";
        const string file = folder + "example.exe";
        const string command = file + " --arg";
        var history = RunPageTests.CreateMockHistoryService([command]);
        UseLiteralPaths(history);
        history.Setup(service => service.ParseCommandline(command, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = file, Arguments = "--arg" });
        using var page = new RunListPage(history.Object, null, _ => [file]);
        var original = page.GetItems().Single();

        page.SearchText = folder + "exa";
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));

        var items = page.GetItems();
        Assert.HasCount(3, items);
        Assert.AreSame(original, items[1]);
        Assert.AreEqual(file, items[2].TextToSuggest);
    }

    [TestMethod]
    [DoNotParallelize]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    public async Task SlowDirectory_PublishesCurrentCommandAndHistoryBeforeSuggestions(bool supersede, bool withArguments)
    {
        var root = Directory.CreateTempSubdirectory();
        using var cleanup = new ScopeExit(() => root.Delete(recursive: true));
        var folder = root.CreateSubdirectory(@"Tools\").FullName;
        var nextFolder = root.CreateSubdirectory(@"Next\").FullName;
        var otherFolder = root.CreateSubdirectory(@"Other\").FullName;
        var file = Path.Combine(folder, "example.exe");
        var otherFile = Path.Combine(folder, "other.exe");
        var historyItem = withArguments ? file + " --arg" : file;
        var history = RunPageTests.CreateMockHistoryService([historyItem, "unrelated.exe"]);
        UseLiteralPaths(history);
        history.Setup(service => service.ParseCommandline(historyItem, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = file, Arguments = withArguments ? "--arg" : string.Empty });
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var wait = TimeSpan.FromSeconds(10);
        using var page = new RunListPage(history.Object, null, path =>
        {
            if (path == folder)
            {
                release.Task.WaitAsync(wait).GetAwaiter().GetResult();
                return [file, otherFile];
            }

            return [Path.Combine(path, "example.exe")];
        });
        _ = page.GetItems();
        await UpdatePageAndWaitForItems(page, () => page.SearchText = otherFolder).WaitAsync(wait);
        await page.CurrentSearchTask.WaitAsync(wait);

        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.ItemsChanged += (_, _) =>
        {
            if (!first.TrySetResult())
            {
                second.TrySetResult();
            }
        };

        page.SearchText = folder;
        var listing = page.CurrentSearchTask;
        IListItem visibleCommand;
        RunCommandLineItem visibleHistory;
        try
        {
            await first.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.IsFalse(listing.IsCompleted);
            AssertRunCommand(page, folder);
            var items = page.GetItems();
            Assert.HasCount(2, items);
            visibleCommand = items[0];
            visibleHistory = Assert.IsInstanceOfType<RunCommandLineItem>(items[1]);
            Assert.AreEqual(historyItem, visibleHistory.Title);
            page.UpdateSettings(new RunSettings(new RunShell(ExecutionShell.PowerShellSeven, "pwsh.exe"), true, false));
            if (supersede)
            {
                // A later folder search is queued behind the first one on the same worker.
                page.SearchText = nextFolder;
                await second.Task.WaitAsync(TimeSpan.FromSeconds(3));
                Assert.IsFalse(page.CurrentSearchTask.IsCompleted);
                AssertRunCommand(page, nextFolder);
                Assert.HasCount(1, page.GetItems());
            }
        }
        finally
        {
            release.TrySetResult(true);
        }

        await Task.WhenAll(listing, page.CurrentSearchTask, second.Task).WaitAsync(wait);
        var activeFolder = supersede ? nextFolder : folder;
        AssertRunCommand(page, activeFolder);
        var finalItems = page.GetItems();
        Assert.AreEqual(Resources.run_directly, finalItems[0].Command.Name);
        var shellAction = Assert.IsInstanceOfType<ICommandContextItem>(finalItems[0].MoreCommands[0]);
        Assert.AreEqual(Resources.run_command_in_powershell_seven, shellAction.Command.Name);
        if (supersede)
        {
            Assert.HasCount(2, finalItems);
            Assert.AreEqual(Path.Combine(nextFolder, "example.exe"), finalItems[1].TextToSuggest);
        }
        else
        {
            Assert.HasCount(withArguments ? 4 : 3, finalItems);
            Assert.AreSame(visibleCommand, finalItems[0]);
            Assert.AreSame(visibleHistory, finalItems[1]);
            Assert.AreEqual(Resources.run_command_in_powershell_seven, visibleHistory.Command?.Name);
            if (withArguments)
            {
                Assert.AreEqual(file, finalItems[2].TextToSuggest);
            }

            Assert.AreEqual(otherFile, finalItems[^1].TextToSuggest);
        }
    }

    [TestMethod]
    [DataRow(@"\\server\public")]
    [DataRow(@"\\server\public\")]
    public async Task PathSearch_FiltersSharesByName(string share)
    {
        const string server = @"\\server\";
        var history = RunPageTests.CreateMockHistoryService();

        // Keep both the file probe and the listing off the network.
        history.Setup(service => service.ParseCommandline(It.IsAny<string>(), string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = string.Empty, Arguments = string.Empty });
        using var page = new RunListPage(history.Object, null, _ => [share, server + "private"]);

        page.SearchText = server;
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.HasCount(2, page.GetItems().OfType<RunExeItem>());

        page.SearchText = server + "pu";
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));
        var match = page.GetItems().OfType<RunExeItem>().Single();
        Assert.AreEqual("public", match.Title);
        Assert.AreEqual(share, match.TextToSuggest);
        Assert.AreEqual(share, match.FullPath);
    }

    [TestMethod]
    public async Task MergedFolder_KeepsFirstDuplicateAndLabelsRoots()
    {
        const string first = @"C:\One\same.txt";
        const string root = @"C:\";
        using var page = new RunListPage(RunPageTests.CreateMockHistoryService().Object, null, _ => [first, @"C:\Two\same.txt", root]);
        page.SearchText = @"shell:desktop\";
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));

        AssertRunCommand(page, page.SearchText);
        var suggestions = page.GetItems().OfType<RunExeItem>().ToArray();
        Assert.HasCount(2, suggestions);
        Assert.AreEqual(first, suggestions.Single(item => item.Title == "same.txt").FullPath);
        Assert.AreEqual(root, suggestions.Single(item => item.Title == root).FullPath);
    }

    [TestMethod]
    public async Task FailedListing_StillPublishesRunCommand()
    {
        var history = RunPageTests.CreateMockHistoryService();
        UseLiteralPaths(history);
        using var page = new RunListPage(history.Object, null, _ => throw new IOException());
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.ItemsChanged += (_, _) => published.TrySetResult();

        page.SearchText = @"C:\Tools\";
        await Task.WhenAll(page.CurrentSearchTask, published.Task).WaitAsync(TimeSpan.FromSeconds(5));

        AssertRunCommand(page, page.SearchText);
        Assert.HasCount(1, page.GetItems());
    }

    [TestMethod]
    public async Task CachedFolder_UsesCurrentTildeFormWithoutRelisting()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var file = Path.Combine(profile, "Documents");
        var history = RunPageTests.CreateMockHistoryService();
        UseLiteralPaths(history);
        var listings = 0;
        using var page = new RunListPage(history.Object, null, _ =>
        {
            listings++;
            return [file];
        });

        foreach (var prefix in new[] { @"~\", profile + @"\", @"~\" })
        {
            page.SearchText = prefix + "D";
            await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(10));
            var item = page.GetItems().OfType<RunExeItem>().Single();
            Assert.AreEqual(prefix + "Documents", item.TextToSuggest);
            Assert.AreEqual(file, item.FullPath);
        }

        Assert.AreEqual(1, listings);
    }

    [TestMethod]
    public async Task SlowParse_KeepsHistorySelectionWhenACachedSuggestionHasTheSamePath()
    {
        const string folder = @"C:\Tools\";
        const string file = folder + "example.exe";
        const string command = file + " --arg";
        const string query = folder + "exa";
        var history = RunPageTests.CreateMockHistoryService([command]);
        UseLiteralPaths(history);
        history.Setup(service => service.ParseCommandline(command, string.Empty))
            .Returns(new ParseCommandlineResult { FilePath = file, Arguments = "--arg" });

        var wait = TimeSpan.FromSeconds(10);
        var pending = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ScopeExit(() => pending.TrySetResult(default));
        history.Setup(service => service.ParseCommandline(query, string.Empty))
            .Returns(() => pending.Task.WaitAsync(wait).GetAwaiter().GetResult());
        using var page = new RunListPage(history.Object, null, _ => [file]);
        var original = page.GetItems().Single();
        page.SearchText = folder;
        await page.CurrentSearchTask.WaitAsync(wait);

        await UpdatePageAndWaitForItems(page, () => page.SearchText = query).WaitAsync(wait);
        var early = page.GetItems();
        Assert.HasCount(3, early);
        Assert.AreSame(original, early[1]);
        Assert.AreEqual(file, early[2].TextToSuggest);

        pending.SetResult(new ParseCommandlineResult { FilePath = query, Arguments = string.Empty });
        await page.CurrentSearchTask.WaitAsync(wait);
        var final = page.GetItems();
        Assert.HasCount(3, final);
        Assert.AreSame(original, final[1]);
        Assert.AreSame(early[2], final[2]);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SlowParse_AfterTimeoutPublishesSuggestionsOnlyForFolders(bool isFile)
    {
        const string folder = @"C:\Tools\";
        const string query = folder + "ex";
        const string historyItem = folder + "example.exe";
        var history = RunPageTests.CreateMockHistoryService([historyItem, "unrelated.exe"]);
        UseLiteralPaths(history);
        var wait = TimeSpan.FromSeconds(10);
        var pending = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ScopeExit(() => pending.TrySetResult(default));
        history.Setup(service => service.ParseCommandline(query, string.Empty))
            .Returns(() => pending.Task.WaitAsync(wait).GetAwaiter().GetResult());
        var telemetry = new Mock<ITelemetryService>();
        var timeout = WaitForPathResolution(telemetry);
        var listings = 0;
        using var page = new RunListPage(history.Object, telemetry.Object, path =>
        {
            listings++;
            return [historyItem, path + "extra.exe", path + "other.exe"];
        });
        _ = page.GetItems();

        var firstUpdate = UpdatePageAndWaitForItems(page, () => page.SearchText = query);
        await Task.WhenAll(firstUpdate, timeout).WaitAsync(wait);
        AssertRunCommand(page, query);
        var visibleHistory = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems()[1]);
        page.UpdateSettings(new RunSettings(new RunShell(ExecutionShell.PowerShellSeven, "pwsh.exe"), true, false));
        Assert.AreEqual(historyItem, visibleHistory.Title);
        Assert.AreEqual(0, listings);

        var finalUpdate = UpdatePageAndWaitForItems(page, () => pending.SetResult(new ParseCommandlineResult
        {
            FilePath = isFile ? typeof(RunSearchCancellationTests).Assembly.Location : query,
            Arguments = string.Empty,
        }));
        await Task.WhenAll(finalUpdate, page.CurrentSearchTask).WaitAsync(wait);

        var items = page.GetItems();
        Assert.AreSame(visibleHistory, items[1]);
        Assert.AreEqual(Resources.run_command_in_powershell_seven, items[0].Command.Name);
        Assert.AreEqual(Resources.run_command_in_powershell_seven, visibleHistory.Command?.Name);
        Assert.AreEqual(isFile ? 0 : 1, listings);
        Assert.HasCount(isFile ? 2 : 3, items);
        if (!isFile)
        {
            Assert.AreEqual(folder + "extra.exe", items[2].TextToSuggest);
        }

        Assert.AreEqual(RunDialogHelpers.E_WAITTIMEOUT, (int)GetPathResolutionEvent(telemetry)["result"]);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SlowParse_CanceledAfterTimeoutDoesNotListOrPublish(bool dispose)
    {
        const string query = @"C:\Tools\";
        var wait = TimeSpan.FromSeconds(10);
        var history = RunPageTests.CreateMockHistoryService();
        var pending = new TaskCompletionSource<ParseCommandlineResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ScopeExit(() => pending.TrySetResult(default));
        history.Setup(service => service.ParseCommandline(query, string.Empty))
            .Returns(() => pending.Task.WaitAsync(wait).GetAwaiter().GetResult());
        var telemetry = new Mock<ITelemetryService>();
        var timeout = WaitForPathResolution(telemetry);
        var listings = 0;
        var updates = 0;
        Task search;
        using (var page = new RunListPage(history.Object, telemetry.Object, _ =>
        {
            listings++;
            return [];
        }))
        {
            page.ItemsChanged += (_, _) => Interlocked.Increment(ref updates);
            var firstUpdate = UpdatePageAndWaitForItems(page, () => page.SearchText = query);
            search = page.CurrentSearchTask;
            await Task.WhenAll(firstUpdate, timeout).WaitAsync(wait);
            if (!dispose)
            {
                page.SearchText = string.Empty;
            }
        }

        await search.WaitAsync(wait);
        pending.SetResult(new ParseCommandlineResult { FilePath = query, Arguments = string.Empty });
        Assert.AreEqual(0, listings);
        Assert.AreEqual(dispose ? 1 : 2, updates);
    }

    private static Task WaitForPathResolution(Mock<ITelemetryService> telemetry)
    {
        var logged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        telemetry.Setup(service => service.LogEvent("BuildListItems_PathResolution", It.IsAny<IDictionary<string, object>?>()))
            .Callback(() => logged.TrySetResult());
        return logged.Task;
    }

    private static void UseLiteralPaths(Mock<IRunHistoryService> history)
    {
        history.Setup(service => service.ParseCommandline(It.IsAny<string>(), string.Empty))
            .Returns((string text, string _) => new ParseCommandlineResult { FilePath = text, Arguments = string.Empty });
    }

    private static async Task AssertSearchSkipsDirectoryListingAsync(string query, string? filePath = null)
    {
        var history = RunPageTests.CreateMockHistoryService();
        if (filePath is not null)
        {
            history.Setup(service => service.ParseCommandline(query, string.Empty))
                .Returns(new ParseCommandlineResult { FilePath = filePath, Arguments = string.Empty });
        }

        var telemetry = new Mock<ITelemetryService>();

        var listings = 0;
        using var page = new RunListPage(history.Object, telemetry.Object, _ =>
        {
            listings++;
            return [];
        });

        page.SearchText = query;
        await page.CurrentSearchTask.WaitAsync(TimeSpan.FromSeconds(5));

        AssertRunCommand(page, query);
        Assert.AreEqual(0, (int)GetPathResolutionEvent(telemetry)["result"]);
        Assert.AreEqual(0, listings);
    }

    private static void AssertRunCommand(RunListPage page, string input, string? expectedPath = null)
    {
        var command = Assert.IsInstanceOfType<RunCommandLineItem>(page.GetItems().FirstOrDefault());
        Assert.IsInstanceOfType<IInvokableCommand>(command.Command);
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
