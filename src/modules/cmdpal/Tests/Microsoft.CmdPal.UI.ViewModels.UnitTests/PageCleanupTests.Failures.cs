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
    public async Task ContentCleanupReleasesFormsBeforeItemsUnsubscribeBlocks()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = new QueuedTaskScheduler();
        var form = new Mock<IFormContent>();
        form.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        form.SetupGet(f => f.DataJson).Returns("{}");
        var page = new Mock<IContentPage>();
        page.Setup(p => p.GetContent()).Returns([form.Object]);
        page.SetupRemove(p => p.ItemsChanged -= It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>())
            .Callback(() => Block(entered, release));
        var viewModel = new CommandPaletteContentPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty);
        viewModel.InitializeProperties();
        scheduler.Drain();

        var cleanup = viewModel.CleanupAsync();
        try
        {
            await entered.Task.WaitAsync(TestTimeout);
            Assert.IsFalse(cleanup.IsCompleted);
            form.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        }
        finally
        {
            release.Set();
            await cleanup.WaitAsync(TestTimeout);
        }
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task QueuedErrorsAreRetainedForSuspendedPagesAndIgnoredAfterDiscard(bool showException, bool discardPage)
    {
        var scheduler = new QueuedTaskScheduler();
        var viewModel = new CleanupFailurePageViewModel(Mock.Of<IPage>(), scheduler, failStopHook: false);
        const string errorMessage = "The requested page could not be opened.";

        try
        {
            if (showException)
            {
                viewModel.ShowException(new InvalidOperationException(errorMessage));
            }
            else
            {
                viewModel.QueueErrorMessage(errorMessage);
            }

            Assert.AreEqual(string.Empty, viewModel.ErrorMessage);
            if (discardPage)
            {
                await viewModel.CleanupAsync().WaitAsync(TestTimeout);
            }
            else
            {
                viewModel.SuspendForNavigation();
            }

            scheduler.Drain();
            if (discardPage)
            {
                Assert.AreEqual(string.Empty, viewModel.ErrorMessage);
            }
            else
            {
                StringAssert.Contains(viewModel.ErrorMessage, errorMessage);
            }
        }
        finally
        {
            await viewModel.CleanupAsync().WaitAsync(TestTimeout);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ContentCleanupDetachesPageAndFormEvenWhenOneCleanupStepThrows(bool failItemsUnsubscribe)
    {
        var scheduler = new QueuedTaskScheduler();
        var form = new Mock<IFormContent>();
        form.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        form.SetupGet(f => f.DataJson).Returns("{}");
        var page = new Mock<IContentPage>();
        page.Setup(p => p.GetContent()).Returns([form.Object]);
        var viewModel = new CommandPaletteContentPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty);
        viewModel.InitializeProperties();
        scheduler.Drain();
        Assert.HasCount(1, viewModel.Content);
        var notifications = 0;
        viewModel.Content.CollectionChanged += (_, _) => Interlocked.Increment(ref notifications);
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.Content))
            {
                Interlocked.Increment(ref notifications);
            }
        };
        if (failItemsUnsubscribe)
        {
            page.SetupRemove(p => p.ItemsChanged -= It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>())
                .Throws(new InvalidOperationException("Failed to unsubscribe from the page."));
        }
        else
        {
            page.SetupRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
                .Throws(new InvalidOperationException("Failed to unsubscribe from the page properties."));
        }

        await viewModel.CleanupAsync().WaitAsync(TestTimeout);

        page.VerifyRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        page.VerifyRemove(p => p.ItemsChanged -= It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>(), Times.Once);
        form.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        Assert.IsEmpty(viewModel.Content);
        Assert.AreEqual(0, notifications);
    }

    [TestMethod]
    public async Task FailedPageUnsubscribeStillReleasesListRowsAndItemsChanged()
    {
        var scheduler = new QueuedTaskScheduler();
        var item = new Mock<IListItem>();
        item.SetupGet(i => i.Command).Returns(new NoOpCommand());
        var page = CreateListPage();
        page.Setup(p => p.GetItems()).Returns([item.Object]);
        page.SetupRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Throws(new InvalidOperationException("Failed to unsubscribe from the page properties."));
        var viewModel = new ListViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty, DefaultContextMenuFactory.Instance);
        viewModel.InitializeProperties();
        scheduler.Drain();
        Assert.HasCount(1, viewModel.FilteredItems);

        await viewModel.CleanupAsync().WaitAsync(TestTimeout);

        Assert.IsEmpty(viewModel.FilteredItems);
        page.VerifyRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        page.VerifyRemove(p => p.ItemsChanged -= It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>(), Times.Once);
        item.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }

    [TestMethod]
    public async Task FailedPageUnsubscribeStillReleasesParameterRunsAndCommand()
    {
        var scheduler = new QueuedTaskScheduler();
        var parameter = new Mock<ILabelRun>();
        var command = new Mock<IListItem>();
        command.SetupGet(c => c.Command).Returns(new NoOpCommand());
        var page = new Mock<IParametersPage>();
        page.SetupGet(p => p.Command).Returns(command.Object);
        page.SetupGet(p => p.Parameters).Returns([parameter.Object]);
        page.SetupRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Throws(new InvalidOperationException("Failed to unsubscribe from the page properties."));
        var viewModel = new ParametersPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty, DefaultContextMenuFactory.Instance);
        viewModel.InitializeProperties();
        scheduler.Drain();
        Assert.HasCount(1, viewModel.Items);

        await viewModel.CleanupAsync().WaitAsync(TestTimeout);

        Assert.IsEmpty(viewModel.Items);
        page.VerifyRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        parameter.VerifyRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        command.VerifyRemove(c => c.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }

    [TestMethod]
    public async Task FailedParameterUnsubscribeStillReleasesSelectValueCommand()
    {
        var scheduler = new QueuedTaskScheduler();
        var command = new Mock<IInvokableCommand>();
        var parameter = new Mock<ICommandParameterRun>();
        TypedEventHandler<object, IPropChangedEventArgs>? notification = null;
        parameter.Setup(p => p.GetSelectValueCommand(It.IsAny<ulong>())).Returns(command.Object);
        parameter.SetupAdd(p => p.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback<TypedEventHandler<object, IPropChangedEventArgs>>(handler => notification = handler);
        parameter.SetupRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Throws(new InvalidOperationException("Failed to unsubscribe from the command parameter."));
        var page = new Mock<IParametersPage>();
        page.SetupGet(p => p.Command).Returns(new ListItem(new NoOpCommand()));
        page.SetupGet(p => p.Parameters).Returns([parameter.Object]);
        var viewModel = new ParametersPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty, DefaultContextMenuFactory.Instance);
        viewModel.InitializeProperties();
        scheduler.Drain();
        Assert.HasCount(1, viewModel.Items);
        command.VerifyAdd(c => c.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);

        await viewModel.CleanupAsync().WaitAsync(TestTimeout);

        parameter.VerifyRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        command.VerifyRemove(c => c.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);

        // The extension may still hold the handler after the failed unsubscribe.
        Assert.IsNotNull(notification);
        notification(parameter.Object, new PropChangedEventArgs(nameof(ICommandParameterRun.DisplayText)));
        parameter.VerifyGet(p => p.DisplayText, Times.Once);
    }

    [TestMethod]
    public async Task FailedParameterUnsubscribeStillCancelsQueuedTextWrite()
    {
        using var release = new ManualResetEventSlim();
        var writing = new TaskCompletionSource<TaskScheduler>(TaskCreationOptions.RunContinuationsAsynchronously);
        var parameter = new Mock<IStringParameterRun>();
        parameter.SetupSet(p => p.Text = "first").Callback(() =>
        {
            writing.SetResult(TaskScheduler.Current);
            release.Wait(TestTimeout * 2);
        });
        parameter.SetupRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Throws(new InvalidOperationException("Failed to unsubscribe from the string parameter."));
        var context = new PageViewModel(Mock.Of<IPage>(), new QueuedTaskScheduler(), new TestHost(), CommandProviderContext.Empty);
        var viewModel = new StringParameterRunViewModel(parameter.Object, new(context));
        viewModel.InitializeProperties();
        TaskScheduler scheduler;
        try
        {
            viewModel.SetTextFromUi("first");
            scheduler = await writing.Task.WaitAsync(TestTimeout);
            viewModel.SetTextFromUi("queued");
            await Task.Run(viewModel.SafeCleanup).WaitAsync(TestTimeout);
        }
        finally
        {
            release.Set();
        }

        // Wait for the exclusive scheduler to pass the queued write.
        await new TaskFactory(scheduler).StartNew(() => { }).WaitAsync(TestTimeout);
        parameter.VerifyRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        parameter.VerifySet(p => p.Text = "queued", Times.Never);
        GC.KeepAlive(context);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ContentInitializationFailureReleasesTheWholeUnpublishedBatch(bool failDuringSubscription)
    {
        var scheduler = new QueuedTaskScheduler();
        var firstContent = new Mock<IMarkdownContent>();
        var failingContent = new Mock<IMarkdownContent>();
        var firstRemoved = TrackPropertyRemoval(firstContent);
        var failedRemoved = failDuringSubscription ? TrackPropertyRemoval(failingContent) : Task.CompletedTask;
        var failure = new InvalidOperationException("Failed to initialize markdown content.");
        if (failDuringSubscription)
        {
            failingContent.SetupAdd(c => c.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>()).Throws(failure);
        }
        else
        {
            failingContent.SetupGet(c => c.Body).Throws(failure);
        }

        var page = new Mock<IContentPage>();
        page.Setup(p => p.GetContent()).Returns([firstContent.Object, failingContent.Object]);
        var viewModel = new CommandPaletteContentPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty);
        var publications = 0;
        viewModel.Content.CollectionChanged += (_, _) => publications++;

        try
        {
            Assert.AreSame(failure, Assert.ThrowsExactly<InvalidOperationException>(viewModel.InitializeProperties));
            scheduler.Drain();
            Assert.AreEqual(0, publications);
            Assert.AreEqual(0, viewModel.Content.Count);
        }
        finally
        {
            await viewModel.CleanupAsync().WaitAsync(TestTimeout);
        }

        Assert.IsTrue(viewModel.IsDiscarded);
        firstContent.VerifyAdd(c => c.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        failingContent.VerifyGet(c => c.Body, Times.Once);
        var attempts = failDuringSubscription ? Times.Once() : Times.Never();
        failingContent.VerifyAdd(c => c.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), attempts);
        await Task.WhenAll(firstRemoved, failedRemoved).WaitAsync(TestTimeout);
        firstContent.VerifyRemove(c => c.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        failingContent.VerifyRemove(c => c.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), attempts);
        page.VerifyRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CleanupCompletesAndRemainsTerminalWhenTeardownThrows(bool failStopHook)
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = new QueuedTaskScheduler();
        var page = new Mock<IPage>();
        TypedEventHandler<object, IPropChangedEventArgs>? notification = null;
        page.SetupAdd(p => p.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback<TypedEventHandler<object, IPropChangedEventArgs>>(handler => notification = handler);
        if (!failStopHook)
        {
            page.SetupRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
                .Throws(new InvalidOperationException("Extension disconnected during cleanup."));
        }

        var viewModel = new CleanupFailurePageViewModel(page.Object, scheduler, failStopHook);
        viewModel.InitializeProperties();
        Assert.IsNotNull(notification);
        page.SetupGet(p => p.Title).Returns(() =>
        {
            Block(entered, release);
            return "Updated title";
        });

        var update = Task.Run(() => notification(page.Object, new PropChangedEventArgs(nameof(IPage.Title))));
        Task? cleanup = null;
        try
        {
            await entered.Task.WaitAsync(TestTimeout);
            cleanup = viewModel.CleanupAsync();
            Assert.IsTrue(viewModel.IsDiscarded);
            Assert.IsFalse(cleanup.IsCompleted);
            Assert.AreSame(cleanup, viewModel.CleanupAsync());
            page.VerifyRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Never);
        }
        finally
        {
            release.Set();
            await update.WaitAsync(TestTimeout);
            await (cleanup ?? viewModel.CleanupAsync()).WaitAsync(TestTimeout);
        }

        Assert.AreSame(cleanup, viewModel.CleanupAsync());
        await viewModel.ResumeAfterNavigation().WaitAsync(TestTimeout);
        viewModel.InitializeProperties();
        notification(page.Object, new PropChangedEventArgs(nameof(IPage.Title)));
        scheduler.Drain();

        Assert.IsTrue(viewModel.IsDiscarded);
        Assert.IsFalse(viewModel.IsActive);
        Assert.AreEqual(1, viewModel.CleanupRequestCount);
        page.VerifyGet(p => p.Title, Times.Exactly(2));
        page.VerifyAdd(p => p.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        page.VerifyRemove(p => p.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }

    private static Task TrackPropertyRemoval<T>(Mock<T> model)
        where T : class, INotifyPropChanged
    {
        var removed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.SetupRemove(m => m.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => removed.TrySetResult());
        return removed.Task;
    }

    private sealed partial class CleanupFailurePageViewModel(IPage page, TaskScheduler scheduler, bool failStopHook)
        : PageViewModel(page, scheduler, new TestHost(), CommandProviderContext.Empty)
    {
        internal bool IsActive => IsPageActive;

        internal int CleanupRequestCount { get; private set; }

        internal void QueueErrorMessage(string message) => ShowErrorMessage(message);

        protected override void OnCleanupRequested()
        {
            CleanupRequestCount++;
            if (failStopHook)
            {
                throw new InvalidOperationException("Failed to stop page work.");
            }
        }
    }
}
