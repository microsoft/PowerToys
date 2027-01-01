// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

public sealed partial class PageCleanupTests
{
    [TestMethod]
    public async Task FailedRowUnsubscribeStillReleasesDetailsCommands()
    {
        var context = new PageViewModel(Mock.Of<IPage>(), new QueuedTaskScheduler(), new TestHost(), CommandProviderContext.Empty);
        var command = new Mock<ICommand>();
        var item = new Mock<IListItem>();
        item.SetupGet(i => i.Command).Returns(new NoOpCommand());
        item.SetupGet(i => i.Details).Returns(new Details { Metadata = [CommandElement(command.Object)] });
        item.SetupRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Throws(new InvalidOperationException("Failed to unsubscribe the row."));
        var row = new ListItemViewModel(item.Object, new(context), DefaultContextMenuFactory.Instance);
        try
        {
            row.SlowInitializeProperties();
        }
        finally
        {
            await Task.Run(row.SafeCleanup).WaitAsync(TestTimeout);
            GC.KeepAlive(context);
        }

        item.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        VerifyCommandDetached(command);
    }

    [TestMethod]
    public async Task BlockingRowUnsubscribeDoesNotBlockQueuedListPublication()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = new QueuedTaskScheduler();
        var item = new Mock<IListItem>();
        item.SetupGet(i => i.Command).Returns(new NoOpCommand());
        item.SetupRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => Block(entered, release));
        var page = CreateListPage();
        page.Setup(p => p.GetItems()).Returns([item.Object]);
        var viewModel = new ListViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty, DefaultContextMenuFactory.Instance);
        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            var boundItems = viewModel.FilteredItems;
            Assert.HasCount(1, boundItems);

            // Leave a publication queued on the UI scheduler while the cleanup worker detaches the row.
            page.Raise(p => p.ItemsChanged += null!, page.Object, new ItemsChangedEventArgs(-1));
            page.Verify(p => p.GetItems(), Times.Exactly(2));
            var cleanup = viewModel.CleanupAsync();
            await entered.Task.WaitAsync(TestTimeout);
            await Task.Run(scheduler.Drain).WaitAsync(TestTimeout);

            Assert.IsFalse(cleanup.IsCompleted);
            Assert.HasCount(1, boundItems);
            Assert.IsEmpty(viewModel.FilteredItems);
        }
        finally
        {
            release.Set();
            await viewModel.CleanupAsync().WaitAsync(TestTimeout);
        }

        item.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }
}
