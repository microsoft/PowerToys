// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading.Tasks;
using Microsoft.CommandPalette.Extensions;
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
}
