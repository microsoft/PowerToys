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
    public async Task MetadataChangeReachesTheUiWhileTheOldCommandUnsubscribeIsBlocked()
    {
        var scheduler = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var command = new Mock<ICommand>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        command.SetupRemove(c => c.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => Block(entered, release));
        var details = new Details { Metadata = [CommandElement(command.Object)] };
        var viewModel = DetailsViewModel.CreateInitialized(details, context)!;
        var notified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DetailsViewModel.Metadata))
            {
                notified.TrySetResult();
            }
        };

        // A pool worker detaches inline, so the extension can block the refresh.
        var refresh = Task.Run(() => details.Metadata = []);
        try
        {
            await entered.Task.WaitAsync(TestTimeout);
            Assert.IsEmpty(viewModel.Metadata);
            await notified.Task.WaitAsync(TestTimeout);
        }
        finally
        {
            release.Set();
            await refresh.WaitAsync(TestTimeout);
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }

        VerifyCommandDetached(command);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task MetadataReplacementReleasesCommandsOnClearOrDiscard(bool clear)
    {
        var context = new PageViewModel(Mock.Of<IPage>(), new QueuedTaskScheduler(), new TestHost(), CommandProviderContext.Empty);
        var original = new Mock<ICommand>();
        var originalRemoved = TrackPropertyRemoval(original);
        var first = new Mock<ICommand>();
        var firstRemoved = TrackPropertyRemoval(first);
        var second = new Mock<ICommand>();
        var secondRemoved = TrackPropertyRemoval(second);
        var details = new Details { Metadata = [CommandElement(original.Object)] };
        var viewModel = DetailsViewModel.CreateInitialized(details, context)!;
        try
        {
            details.Metadata = [CommandElement(first.Object, second.Object)];
            await originalRemoved.WaitAsync(TestTimeout);
            VerifyCommandDetached(original);
            var commands = ((DetailsCommandsViewModel)viewModel.Metadata[0]).Commands;
            Assert.HasCount(2, commands);
            AssertCommandStillUpdates(second, commands[1]);

            if (clear)
            {
                details.Metadata = [];
                Assert.IsEmpty(viewModel.Metadata);
            }
            else
            {
                viewModel.SafeCleanup();
            }

            await firstRemoved.WaitAsync(TestTimeout);
            VerifyCommandDetached(first);
            await secondRemoved.WaitAsync(TestTimeout);
            VerifyCommandDetached(second);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task FailedMetadataRefreshReleasesOnlyThePartialReplacement(bool failSecondCommand)
    {
        var context = new PageViewModel(Mock.Of<IPage>(), new QueuedTaskScheduler(), new TestHost(), CommandProviderContext.Empty);
        var original = new Mock<ICommand>();
        var originalRemoved = TrackPropertyRemoval(original);
        var details = new Details { Metadata = [CommandElement(original.Object)] };
        var viewModel = DetailsViewModel.CreateInitialized(details, context)!;
        try
        {
            var previous = viewModel.Metadata[0];
            var first = new Mock<ICommand>();
            var firstRemoved = TrackPropertyRemoval(first);
            if (failSecondCommand)
            {
                var second = new Mock<ICommand>();
                var secondRemoved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                TypedEventHandler<object, IPropChangedEventArgs>? subscribed = null;
                second.SetupAdd(c => c.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
                    .Callback<TypedEventHandler<object, IPropChangedEventArgs>>(handler =>
                    {
                        subscribed += handler;
                        throw new InvalidOperationException("Failed after subscribing.");
                    });
                second.SetupRemove(c => c.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
                    .Callback<TypedEventHandler<object, IPropChangedEventArgs>>(handler =>
                    {
                        subscribed -= handler;
                        secondRemoved.TrySetResult();
                    });

                details.Metadata = [CommandElement(first.Object, second.Object)];
                await secondRemoved.Task.WaitAsync(TestTimeout);
                VerifyCommandDetached(second);
                Assert.IsNull(subscribed);
            }
            else
            {
                var broken = new Mock<IDetailsElement>();
                broken.SetupGet(e => e.Data).Throws(new InvalidOperationException("Failed to load the next element."));
                details.Metadata = [CommandElement(first.Object), broken.Object];
                broken.VerifyGet(e => e.Data, Times.Once);
            }

            await firstRemoved.WaitAsync(TestTimeout);
            VerifyCommandDetached(first);
            Assert.AreSame(previous, viewModel.Metadata[0]);
            AssertCommandStillUpdates(original, ((DetailsCommandsViewModel)previous).Commands[0]);
            original.VerifyRemove(c => c.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Never);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }

        await originalRemoved.WaitAsync(TestTimeout);
        VerifyCommandDetached(original);
    }

    [TestMethod]
    public async Task FailedDetailsFormInitializationReleasesMetadataCommands()
    {
        var context = new PageViewModel(Mock.Of<IPage>(), new QueuedTaskScheduler(), new TestHost(), CommandProviderContext.Empty);
        var command = new Mock<ICommand>();
        var commandRemoved = TrackPropertyRemoval(command);
        var broken = new Mock<IFormContent>();
        broken.SetupGet(f => f.TemplateJson).Throws(new InvalidOperationException("Failed to load the form."));
        var details = new Details { Metadata = [CommandElement(command.Object)], Content = [broken.Object] };

        Assert.ThrowsExactly<InvalidOperationException>(() => DetailsViewModel.CreateInitialized(details, context));
        broken.VerifyGet(f => f.TemplateJson, Times.Once);
        await commandRemoved.WaitAsync(TestTimeout);
        VerifyCommandDetached(command);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ReentrantReplacementDuringCommandSubscriptionReleasesStaleMetadata(bool replaceDetails)
    {
        var context = new PageViewModel(Mock.Of<IPage>(), new QueuedTaskScheduler(), new TestHost(), CommandProviderContext.Empty);
        var item = new ListItem();
        var viewModel = new ListItemViewModel(item, new(context), DefaultContextMenuFactory.Instance);
        var stale = new Mock<ICommand>();
        var staleRemoved = TrackPropertyRemoval(stale);
        var current = new Mock<ICommand>();
        var currentRemoved = TrackPropertyRemoval(current);
        var pending = new Details { Metadata = [CommandElement(stale.Object)] };
        stale.SetupAdd(c => c.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>()).Callback(() =>
        {
            if (replaceDetails)
            {
                item.Details = new Details { Metadata = [CommandElement(current.Object)] };
            }
            else
            {
                pending.Metadata = [CommandElement(current.Object)];
            }
        });

        try
        {
            viewModel.SlowInitializeProperties();
            item.Details = pending;

            await staleRemoved.WaitAsync(TestTimeout);
            VerifyCommandDetached(stale);
            var commands = (DetailsCommandsViewModel)viewModel.Details!.Metadata[0];
            Assert.AreSame(current.Object, commands.Commands[0].Model.Unsafe);
            AssertCommandStillUpdates(current, commands.Commands[0]);
            current.VerifyRemove(c => c.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Never);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }

        await currentRemoved.WaitAsync(TestTimeout);
        VerifyCommandDetached(current);
    }

    [TestMethod]
    public async Task CleanupDuringCommandSubscriptionRejectsPendingMetadata()
    {
        var context = new PageViewModel(Mock.Of<IPage>(), new QueuedTaskScheduler(), new TestHost(), CommandProviderContext.Empty);
        var original = new Mock<ICommand>();
        var originalRemoved = TrackPropertyRemoval(original);
        var pending = new Mock<ICommand>();
        var pendingRemoved = TrackPropertyRemoval(pending);
        var details = new Details { Metadata = [CommandElement(original.Object)] };
        var viewModel = DetailsViewModel.CreateInitialized(details, context)!;
        try
        {
            var previous = viewModel.Metadata;
            pending.SetupAdd(c => c.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
                .Callback(viewModel.SafeCleanup);

            details.Metadata = [CommandElement(pending.Object)];

            Assert.AreSame(previous, viewModel.Metadata);
            await originalRemoved.WaitAsync(TestTimeout);
            VerifyCommandDetached(original);
            await pendingRemoved.WaitAsync(TestTimeout);
            VerifyCommandDetached(pending);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    private static DetailsElement CommandElement(params ICommand[] commands)
    {
        return new DetailsElement { Key = "Action", Data = new DetailsCommands { Commands = commands } };
    }

    private static void AssertCommandStillUpdates(Mock<ICommand> command, CommandViewModel owner)
    {
        var updatedName = owner.Name + " (updated)";
        command.SetupGet(c => c.Name).Returns(updatedName);
        command.Raise(c => c.PropChanged += null!, command.Object, new PropChangedEventArgs(nameof(ICommand.Name)));
        Assert.AreEqual(updatedName, owner.Name);
    }

    private static void VerifyCommandDetached(Mock<ICommand> command)
    {
        command.VerifyAdd(c => c.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        command.VerifyRemove(c => c.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }
}
