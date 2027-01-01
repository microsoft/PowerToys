// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.CmdPal.Ext.WindowWalker.Components;
using Microsoft.CmdPal.Ext.WindowWalker.Pages;
using Microsoft.CommandPalette.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.Ext.WindowWalker.UnitTests;

[TestClass]
public sealed class WindowWalkerPresentationTests
{
    [TestMethod]
    public void DockAndPaletteKeepIndependentQueries()
    {
        using var provider = new WindowWalkerCommandsProvider();
        var palette = (IDynamicListPage)provider.TopLevelCommands().Single().Command!;
        var band = (IListPage)provider.GetDockBands()!.Single().Command!;
        var dock = (IDynamicListPage)band.GetItems().Single().Command!;
        palette.SearchText = "Alpha";
        dock.SearchText = "Beta";
        Assert.AreEqual(palette.Id, band.Id);
        Assert.AreEqual("Alpha", palette.SearchText);
        Assert.AreEqual("Beta", dock.SearchText);
    }

    [TestMethod]
    public async Task LastHideCancelsAnInFlightScan()
    {
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var finish = new ManualResetEventSlim();
        using var page = new WindowWalkerListPage(new Settings(), token =>
        {
            entered.SetResult(token);
            finish.Wait(TimeSpan.FromSeconds(5), token);
            return [];
        });

        var visit = Guid.NewGuid();
        page.OnPresentationStarted(visit, null);
        var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            page.OnPresentationEnded(visit);
            Assert.IsTrue(token.IsCancellationRequested);
        }
        finally
        {
            finish.Set();
        }
    }

    [TestMethod]
    public async Task ReopeningWithRetainedQueryRefreshesWithoutAnEmptyQueryOrAnotherEdit()
    {
        var scans = 0;
        var title = "Alpha document";
        using var page = new WindowWalkerListPage(new Settings(), _ =>
        {
            Interlocked.Increment(ref scans);
            return [Entry(title)];
        });

        var snapshots = Observe(page);
        var visit = Guid.NewGuid();
        page.SearchText = "document";
        Assert.IsEmpty(page.GetItems());
        page.OnPresentationStarted(visit, null);
        Assert.AreEqual("Alpha document", (await NextAsync(snapshots)).Single());
        page.OnPresentationEnded(visit);

        title = "Beta document";
        page.OnPresentationStarted(Guid.NewGuid(), null);
        Assert.AreEqual("Beta document", (await NextAsync(snapshots)).Single());

        page.SearchText = "Alpha";
        Assert.IsEmpty(page.GetItems());
        Assert.AreEqual(2, scans);
    }

    [TestMethod]
    public async Task ReopeningDuringSlowEnumerationQueuesOnlyOneFollowUp()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scans = 0;
        using var page = new WindowWalkerListPage(new Settings(), token =>
        {
            if (Interlocked.Increment(ref scans) == 1)
            {
                entered.SetResult();

                // Simulate a native call that cannot be interrupted.
                release.Wait(TimeSpan.FromSeconds(5), CancellationToken.None);
                return [Entry("Old")];
            }

            return [Entry("New")];
        });

        var snapshots = Observe(page);
        var visit = Guid.NewGuid();
        page.OnPresentationStarted(visit, null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            for (var i = 0; i < 10; i++)
            {
                page.OnPresentationEnded(visit);
                visit = Guid.NewGuid();
                page.OnPresentationStarted(visit, null);
            }

            page.SearchText = "New";
            Assert.IsEmpty(page.GetItems());
            Assert.AreEqual(1, scans);
        }
        finally
        {
            release.Set();
        }

        Assert.AreEqual("New", (await NextAsync(snapshots)).Single());
        Assert.AreEqual(2, scans);
    }

    [TestMethod]
    public async Task ExitedProcessDoesNotAbortAWarmRefresh()
    {
        var exited = new WindowProcess(int.MaxValue, 0, "exited.exe");
        Assert.IsFalse(exited.DoesExist);
        var scans = 0;
        using var page = new WindowWalkerListPage(new Settings(), _ =>
        {
            if (Interlocked.Increment(ref scans) == 1)
            {
                return [Entry("Previous")];
            }

            return [Entry(exited.IsResponding ? "Updated" : "Not responding")];
        });

        var snapshots = Observe(page);
        var visit = Guid.NewGuid();
        page.OnPresentationStarted(visit, null);
        Assert.AreEqual("Previous", (await NextAsync(snapshots)).Single());
        page.OnPresentationEnded(visit);
        page.OnPresentationStarted(Guid.NewGuid(), null);
        Assert.AreEqual("Updated", (await NextAsync(snapshots)).Single());
        Assert.AreEqual(2, scans);
    }

    [TestMethod]
    public async Task FailedFirstScanRecoversDuringTheSamePresentation()
    {
        var scans = 0;
        using var page = new WindowWalkerListPage(new Settings(), _ =>
        {
            if (Interlocked.Increment(ref scans) == 1)
            {
                throw new ArgumentException("The window's process has exited.");
            }

            return [Entry("Recovered")];
        });

        var snapshots = Observe(page);
        page.OnPresentationStarted(Guid.NewGuid(), null);
        Assert.AreEqual("Recovered", (await NextAsync(snapshots)).Single());
        Assert.AreEqual(2, scans);
    }

    [TestMethod]
    public async Task FailedNativeEnumerationRetriesBeforePublishingAnEmptySnapshot()
    {
        var calls = 0;
        using var page = new WindowWalkerListPage(new Settings(), token =>
        {
            var windows = OpenWindows.Instance.GetWindows(token, (_, _) => Interlocked.Increment(ref calls) == 1 ? 0 : 1);
            return windows.Select(window => Entry(window.Title)).ToArray();
        });

        var snapshots = Observe(page);
        page.OnPresentationStarted(Guid.NewGuid(), null);
        Assert.IsEmpty(await NextAsync(snapshots));
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    public void CanceledNativeEnumerationDoesNotReturnAPartialSnapshot()
    {
        using var source = new CancellationTokenSource();
        var error = Assert.ThrowsExactly<OperationCanceledException>(() => OpenWindows.Instance.GetWindows(
            source.Token,
            (callback, state) =>
            {
                source.Cancel();
                return callback(IntPtr.Zero, state) ? 1 : 0;
            }));
        Assert.AreEqual(source.Token, error.CancellationToken);
    }

    [TestMethod]
    public async Task PersistentScanFailureStopsAfterOneRetry()
    {
        var scans = 0;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var page = new WindowWalkerListPage(new Settings(), _ =>
        {
            Interlocked.Increment(ref scans);
            throw new ArgumentException("The window's process has exited.");
        });
        page.PropChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(page.IsLoading) && !page.IsLoading)
            {
                finished.TrySetResult();
            }
        };

        page.OnPresentationStarted(Guid.NewGuid(), null);
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(2, scans);
        Assert.IsEmpty(page.GetItems());
    }

    [TestMethod]
    public async Task EmptySnapshotAndTypingDoNotTriggerScans()
    {
        var scans = 0;
        using var page = new WindowWalkerListPage(new Settings(), _ =>
        {
            Interlocked.Increment(ref scans);
            return [];
        });

        var snapshots = Observe(page);
        var id = Guid.NewGuid();
        page.OnPresentationStarted(id, null);
        Assert.IsEmpty(await NextAsync(snapshots));
        page.OnPresentationStarted(id, null);
        for (var i = 0; i < 40; i++)
        {
            page.SearchText = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.IsEmpty(page.GetItems());
        }

        Assert.AreEqual(1, scans);
    }

    private static WindowWalkerListPage.WindowEntry Entry(string title)
    {
        return new(new WindowWalkerListItem(null) { Title = title }, false);
    }

    private static ChannelReader<string[]> Observe(WindowWalkerListPage page)
    {
        var results = Channel.CreateUnbounded<string[]>();
        page.ItemsChanged += (_, args) =>
        {
            if (args.TotalItems != 0 || page.SearchText.Length == 0)
            {
                results.Writer.TryWrite(page.GetItems().Select(item => item.Title).ToArray());
            }
        };

        return results.Reader;
    }

    private static Task<string[]> NextAsync(ChannelReader<string[]> snapshots)
    {
        return snapshots.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }
}
