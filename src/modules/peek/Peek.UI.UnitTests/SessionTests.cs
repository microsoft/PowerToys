// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Peek.Common.Models;
using Peek.UI.Helpers;
using Peek.UI.Models;
using Windows.Win32.Foundation;

namespace Peek.UI.UnitTests;

[TestClass]
public sealed class SessionTests
{
    private static readonly IFileSystemItem[] Files =
    [
        new FileItem(@"C:\owned\third.png", "third.png"),
        new FileItem(@"C:\owned\first.png", "first.png"),
        new FileItem(@"C:\owned\second.png", "second.png"),
    ];

    [TestInitialize]
    public void ResetBoundaries()
    {
        DispatcherQueue.Pending.Clear();
        FileExplorerHelper.Selection = null;
        FileExplorerHelper.Folder = null;
        FileExplorerHelper.View = null;
        FileExplorerHelper.FolderReads = 0;
        FileExplorerHelper.FailSelection = false;
        FileExplorerHelper.RowSteps = 1;
        FileExplorerHelper.SelectionWrites.Clear();
    }

    [TestMethod]
    public void EmptySelectionDoesNotReadFolderOrInitializePreview()
    {
        var model = new MainWindowViewModel(new NeighboringItemsQuery());
        model.Initialize(new SelectedItemByWindowHandle(new HWND(42)));
        Assert.IsNull(model.CurrentItem);
        Assert.IsNull(model.Items);
        Assert.AreEqual(0, model.DisplayItemCount);
        Assert.AreEqual(0, FileExplorerHelper.FolderReads);
    }

    [TestMethod]
    public void SingleSelectionUsesFolderOrderAndSynchronizesSelectionAfterPreview()
    {
        FileExplorerHelper.Selection = new IShellItemArray(Files[0]);
        FileExplorerHelper.Folder = new IShellItemArray(Files);
        FileExplorerHelper.View = new object();
        var query = new NeighboringItemsQuery();
        var model = new MainWindowViewModel(query);
        model.Initialize(new SelectedItemByWindowHandle(new HWND(42)));
        Assert.IsFalse(query.IsMultipleFilesActivation);
        Assert.AreEqual(1, FileExplorerHelper.FolderReads);
        Assert.AreSame(Files[0], model.CurrentItem);
        Assert.AreEqual(3, model.DisplayItemCount);
        model.AttemptNextNavigation();
        Assert.AreSame(Files[1], model.CurrentItem);
        Assert.AreEqual(1, model.DisplayIndex);
        Assert.IsEmpty(FileExplorerHelper.SelectionWrites, "Shell writes must not block starting the preview.");
        DispatcherQueue.Pending.Dequeue()();
        CollectionAssert.AreEqual(new[] { Files[1] }, FileExplorerHelper.SelectionWrites);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(6)]
    public void FolderCyclePreservesOrderAndDeferredSelectionInBothDirections(int count)
    {
        // The six names mirror the desktop fixture order. Rendering these formats
        // remains in the visual tests; this proves navigation and queued indices.
        string[] names = ["2.jpg", "4.qoi", "5.cpp", "6.md", "7.zip", "8.png"];
        var items = names.Take(count)
            .Select(name => (IFileSystemItem)new FileItem(Path.Combine(@"C:\owned", name), name))
            .ToArray();
        FileExplorerHelper.Selection = new IShellItemArray(items[0]);
        FileExplorerHelper.Folder = new IShellItemArray(items);
        FileExplorerHelper.View = new object();
        var model = new MainWindowViewModel(new NeighboringItemsQuery());
        model.Initialize(new SelectedItemByWindowHandle(new HWND(42)));
        Assert.AreSame(items[0], model.CurrentItem);
        Assert.AreEqual(count > 1, model.HasMultipleItems);

        foreach (var direction in new[] { 1, -1 })
        {
            // Two complete cycles in each direction include both end wraps.
            for (var step = 1; step <= count * 2; step++)
            {
                var expectedIndex = direction > 0 ? step % count : (count - (step % count)) % count;
                var writesBeforePreview = FileExplorerHelper.SelectionWrites.Count;
                if (direction > 0)
                {
                    model.AttemptNextNavigation();
                }
                else
                {
                    model.AttemptPreviousNavigation();
                }

                Assert.AreSame(items[expectedIndex], model.CurrentItem);
                Assert.AreEqual(expectedIndex, model.DisplayIndex);
                Assert.AreEqual(count, model.DisplayItemCount);
                Assert.AreEqual(writesBeforePreview, FileExplorerHelper.SelectionWrites.Count);
                Assert.AreEqual(1, DispatcherQueue.Pending.Count);
                DispatcherQueue.Pending.Dequeue()();
                Assert.AreEqual(writesBeforePreview + 1, FileExplorerHelper.SelectionWrites.Count);
                Assert.AreSame(items[expectedIndex], FileExplorerHelper.SelectionWrites[^1]);
                DispatcherTimer.LastCreated!.Fire();
            }
        }
    }

    [TestMethod]
    public void MultipleSelectionKeepsShellOrderWrapsBothWaysAndNeverWritesSelection()
    {
        FileExplorerHelper.Selection = new IShellItemArray(Files[2], Files[0], Files[1]);
        FileExplorerHelper.Folder = new IShellItemArray([.. Files, new FileItem(@"C:\owned\unselected.png", "unselected.png")]);
        FileExplorerHelper.View = new object();
        var query = new NeighboringItemsQuery();
        var model = new MainWindowViewModel(query);
        model.Initialize(new SelectedItemByWindowHandle(new HWND(42)));
        Assert.IsTrue(query.IsMultipleFilesActivation);
        Assert.AreEqual(0, FileExplorerHelper.FolderReads);
        Assert.AreEqual(3, model.DisplayItemCount);
        foreach (var expected in new[] { Files[0], Files[1], Files[2] })
        {
            model.AttemptNextNavigation();
            Assert.AreSame(expected, model.CurrentItem);
            DispatcherTimer.LastCreated!.Fire();
        }

        foreach (var expected in new[] { Files[1], Files[0], Files[2] })
        {
            model.AttemptPreviousNavigation();
            Assert.AreSame(expected, model.CurrentItem);
            DispatcherTimer.LastCreated!.Fire();
        }

        Assert.AreEqual(0, model.DisplayIndex);
        while (DispatcherQueue.Pending.TryDequeue(out var callback))
        {
            callback();
        }

        Assert.IsEmpty(FileExplorerHelper.SelectionWrites);
    }

    [TestMethod]
    public void NavigationIsThrottledUntilTimerTick()
    {
        var model = new MainWindowViewModel(new NeighboringItemsQuery());
        model.Initialize(new SelectedItemsByPaths(["a.png", "b.png", "c.png"]));
        model.AttemptNextNavigation();
        model.AttemptNextNavigation();
        Assert.AreEqual("b.png", model.CurrentItem!.Path);
        Assert.AreEqual(1, model.DisplayIndex);
        Assert.AreEqual(TimeSpan.FromMilliseconds(100), DispatcherTimer.LastCreated!.Interval);
        DispatcherTimer.LastCreated.Fire();
        model.AttemptNextNavigation();
        Assert.AreEqual("c.png", model.CurrentItem.Path);
    }

    [TestMethod]
    [DataRow(0, 0)]
    [DataRow(2, 2)]
    public void RowNavigationUsesShellStepCount(int steps, int expectedIndex)
    {
        FileExplorerHelper.Selection = new IShellItemArray(Files[0]);
        FileExplorerHelper.Folder = new IShellItemArray(Files);
        FileExplorerHelper.View = new object();
        FileExplorerHelper.RowSteps = steps;
        var model = new MainWindowViewModel(new NeighboringItemsQuery());
        model.Initialize(new SelectedItemByWindowHandle(new HWND(42)));
        model.AttemptNextNavigation(byRow: true);
        Assert.AreSame(Files[expectedIndex], model.CurrentItem);
        Assert.AreEqual(expectedIndex, model.DisplayIndex);
    }

    [TestMethod]
    public void DeferredSelectionUsesCapturedItemsAfterCloseAndReopen()
    {
        FileExplorerHelper.Selection = new IShellItemArray(Files[0]);
        FileExplorerHelper.Folder = new IShellItemArray(Files);
        FileExplorerHelper.View = new object();
        var model = new MainWindowViewModel(new NeighboringItemsQuery());
        model.Initialize(new SelectedItemByWindowHandle(new HWND(42)));
        model.AttemptNextNavigation();
        model.ShowError("owned diagnostic");
        model.Uninitialize();
        Assert.IsNull(model.CurrentItem);
        Assert.IsNull(model.Items);
        Assert.AreEqual(0, model.DisplayIndex);
        Assert.AreEqual(0, model.DisplayItemCount);
        Assert.IsFalse(model.IsErrorVisible);
        model.Initialize(new SelectedItemsByPaths(["reopened.png"]));
        Assert.AreEqual("reopened.png", model.CurrentItem!.Path);
        Assert.AreEqual(0, model.DisplayIndex);
        Assert.IsFalse(model.HasMultipleItems);
        DispatcherQueue.Pending.Dequeue()();
        CollectionAssert.AreEqual(new[] { Files[1] }, FileExplorerHelper.SelectionWrites);
        Assert.AreEqual("reopened.png", model.CurrentItem.Path);
    }

    [TestMethod]
    public void ShellSelectionFailureDoesNotRollBackCurrentPreview()
    {
        FileExplorerHelper.Selection = new IShellItemArray(Files[0]);
        FileExplorerHelper.Folder = new IShellItemArray(Files);
        FileExplorerHelper.View = new object();
        var model = new MainWindowViewModel(new NeighboringItemsQuery());
        model.Initialize(new SelectedItemByWindowHandle(new HWND(42)));
        FileExplorerHelper.FailSelection = true;
        model.AttemptNextNavigation(byRow: true);
        DispatcherQueue.Pending.Dequeue()();
        Assert.AreSame(Files[1], model.CurrentItem);
        Assert.AreEqual(1, model.DisplayIndex);
        Assert.IsEmpty(FileExplorerHelper.SelectionWrites);
    }

    [TestMethod]
    public void CliPathsUseOwnedDirectoryAndFileFixturesInArgumentOrder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"Peek-session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var file = Path.Combine(root, "image with spaces.png");
            File.WriteAllBytes(file, [1, 2, 3]);
            var model = new MainWindowViewModel(new NeighboringItemsQuery());
            model.Initialize(new SelectedItemsByPaths([root, file]));
            Assert.IsInstanceOfType<FolderItem>(model.CurrentItem);
            Assert.AreEqual(root, model.CurrentItem.Path);
            model.AttemptNextNavigation();
            Assert.IsInstanceOfType<FileItem>(model.CurrentItem);
            Assert.AreEqual(file, model.CurrentItem.Path);
            DispatcherTimer.LastCreated!.Fire();
            model.AttemptNextNavigation();
            Assert.AreEqual(root, model.CurrentItem.Path);
            Assert.AreEqual(0, FileExplorerHelper.FolderReads);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void NeighboringItemsCacheIndexedShellConversions()
    {
        var array = new IShellItemArray(Files);
        var items = new NeighboringItems(array, null);
        Assert.AreSame(Files[2], items[2]);
        Assert.AreSame(Files[2], items[2]);
        Assert.AreEqual(1, array.Reads);
        Assert.AreEqual(3, items.Count);
    }
}
