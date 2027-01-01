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
    [DataRow(false)]
    [DataRow(true)]
    public async Task TreeCleanupDuringEventAddDetachesOnWorker(bool duringItemsChanged)
    {
        var ui = new TaskFactory(new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);
        var context = new PageViewModel(Mock.Of<IPage>(), ui.Scheduler!, new TestHost(), CommandProviderContext.Empty);
        var tree = new Mock<ITreeContent>();
        tree.Setup(t => t.GetChildren()).Returns([]);
        var viewModel = new ContentTreeViewModel(tree.Object, new(context));
        var propertyRemoved = new TaskCompletionSource<TaskScheduler>(TaskCreationOptions.RunContinuationsAsynchronously);
        var itemsRemoved = new TaskCompletionSource<TaskScheduler>(TaskCreationOptions.RunContinuationsAsynchronously);
        tree.SetupRemove(t => t.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => propertyRemoved.TrySetResult(TaskScheduler.Current));
        tree.SetupRemove(t => t.ItemsChanged -= It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>())
            .Callback(() => itemsRemoved.TrySetResult(TaskScheduler.Current));
        if (duringItemsChanged)
        {
            tree.SetupAdd(t => t.ItemsChanged += It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>())
                .Callback(viewModel.SafeCleanup);
        }
        else
        {
            tree.SetupAdd(t => t.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
                .Callback(viewModel.SafeCleanup);
        }

        await ui.StartNew(viewModel.InitializeProperties).WaitAsync(TestTimeout);
        Assert.AreNotSame(ui.Scheduler, await propertyRemoved.Task.WaitAsync(TestTimeout));
        if (duringItemsChanged)
        {
            Assert.AreNotSame(ui.Scheduler, await itemsRemoved.Task.WaitAsync(TestTimeout));
        }

        tree.VerifyRemove(t => t.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        tree.VerifyRemove(t => t.ItemsChanged -= It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>(), duringItemsChanged ? Times.Once() : Times.Never());
        GC.KeepAlive(context);
    }

    [TestMethod]
    [DataRow("Refresh")]
    [DataRow("Rollback")]
    [DataRow("DiscardCommand")]
    [DataRow("DiscardDetails")]
    public async Task MetadataCleanupKeepsTheUiResponsiveDuringUnsubscribe(string scenario)
    {
        var ui = new TaskFactory(new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);
        var context = new PageViewModel(Mock.Of<IPage>(), ui.Scheduler!, new TestHost(), CommandProviderContext.Empty);
        var details = new Mock<IDetails>();
        var events = details.As<INotifyPropChanged>();
        var command = new Mock<ICommand>();
        var blocked = scenario == "DiscardDetails" ? events : command.As<INotifyPropChanged>();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource<TaskScheduler>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        blocked.SetupRemove(m => m.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() =>
            {
                entered.TrySetResult(TaskScheduler.Current);
                finished.TrySetResult(release.Wait(TestTimeout * 2));
            });

        var rollback = scenario == "Rollback";
        IDetailsElement[] metadata = [CommandElement(command.Object)];
        details.SetupGet(d => d.Metadata).Returns(rollback ? [] : metadata);
        if (rollback)
        {
            command.SetupAdd(c => c.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
                .Throws(new InvalidOperationException("Failed during subscription."));
        }

        var viewModel = DetailsViewModel.CreateInitialized(details.Object, context)!;
        var operation = ui.StartNew(() =>
        {
            if (scenario == "Refresh" || rollback)
            {
                details.SetupGet(d => d.Metadata).Returns(rollback ? metadata : []);
                events.Raise(d => d.PropChanged += null!, details.Object, new PropChangedEventArgs(nameof(IDetails.Metadata)));
            }
            else
            {
                viewModel.SafeCleanup();
            }
        });

        try
        {
            Assert.AreNotSame(ui.Scheduler, await entered.Task.WaitAsync(TestTimeout));
            await ui.StartNew(() => { }).WaitAsync(TestTimeout);
            Assert.IsFalse(finished.Task.IsCompleted);
        }
        finally
        {
            release.Set();
            await operation.WaitAsync(TestTimeout);
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }

        Assert.IsTrue(await finished.Task.WaitAsync(TestTimeout));
        blocked.VerifyRemove(m => m.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }
}
