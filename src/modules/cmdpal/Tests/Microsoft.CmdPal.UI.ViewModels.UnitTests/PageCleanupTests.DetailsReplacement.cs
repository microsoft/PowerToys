// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CmdPal.UI.ViewModels.Commands;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

public sealed partial class PageCleanupTests
{
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public async Task SlowDetailsLoadDoesNotReplaceNewerDetails(bool listItem, bool initialLoad)
    {
        var scheduler = new QueuedTaskScheduler();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var pending = new Mock<IDetails>();
        var observable = pending.As<INotifyPropChanged>();
        if (!initialLoad)
        {
            pending.SetupGet(d => d.Title).Callback(() => Block(entered, release)).Returns("Loading");
        }

        IDetails details = new Details();
        IDetails ReadDetails()
        {
            var value = details;
            if (initialLoad && ReferenceEquals(value, pending.Object))
            {
                Block(entered, release);
            }

            return value;
        }

        var page = new Mock<IContentPage>();
        page.Setup(p => p.GetContent()).Returns([]);
        page.SetupGet(p => p.Details).Returns(ReadDetails);
        var item = new Mock<IListItem>();
        item.SetupGet(i => i.Details).Returns(ReadDetails);
        var context = new CommandPaletteContentPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty);
        var row = new ListItemViewModel(item.Object, new(context), DefaultContextMenuFactory.Instance);
        Action initialize = listItem ? row.SlowInitializeProperties : context.InitializeProperties;

        void ChangeDetails(IDetails replacement)
        {
            details = replacement;
            var args = new PropChangedEventArgs(nameof(IListItem.Details));
            if (listItem)
            {
                item.Raise(i => i.PropChanged += null!, item.Object, args);
            }
            else
            {
                page.Raise(p => p.PropChanged += null!, page.Object, args);
            }
        }

        if (!initialLoad)
        {
            initialize();
            scheduler.Drain();
        }

        details = pending.Object;
        var load = initialLoad ? Task.Run(initialize) : Task.Run(() => ChangeDetails(pending.Object));
        try
        {
            await entered.Task.WaitAsync(TestTimeout);
            var latest = new FormContent { TemplateJson = FormTemplate, DataJson = "{}" };
            await Task.Run(() => ChangeDetails(new Details { Content = [latest] })).WaitAsync(TestTimeout);
            scheduler.Drain();
            var current = listItem ? row.Details : context.Details;
            Assert.IsNotNull(current);
            var currentForm = (ContentFormViewModel)current.Content[0];

            release.Set();
            await load.WaitAsync(TestTimeout);
            scheduler.Drain();
            Assert.AreSame(current, listItem ? row.Details : context.Details);
            observable.VerifyRemove(d => d.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
            latest.DataJson = """{"sample":2}""";
            Assert.AreEqual(latest.DataJson, currentForm.DataJson);
        }
        finally
        {
            release.Set();
            await load.WaitAsync(TestTimeout);
            row.SafeCleanup();
            await context.CleanupAsync().WaitAsync(TestTimeout);
        }
    }

    [TestMethod]
    public async Task ListItemDiscardDuringInitialDetailsReadLeavesNoSubscription()
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var subscriptions = 0;
        var details = new Mock<IDetails>();
        var observable = details.As<INotifyPropChanged>();
        observable.SetupAdd(d => d.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => Interlocked.Increment(ref subscriptions));
        observable.SetupRemove(d => d.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => Interlocked.Decrement(ref subscriptions));
        var item = new Mock<IListItem>();
        item.SetupGet(i => i.Details).Callback(() => Block(entered, release)).Returns(details.Object);
        var row = new ListItemViewModel(item.Object, new(context), DefaultContextMenuFactory.Instance);
        var load = Task.Run(row.SlowInitializeProperties);
        try
        {
            await entered.Task.WaitAsync(TestTimeout);
            await Task.Run(row.SafeCleanup).WaitAsync(TestTimeout);
            release.Set();
            await load.WaitAsync(TestTimeout);
            scheduler.Drain();

            Assert.AreEqual(0, subscriptions);
            Assert.IsNull(row.Details);
        }
        finally
        {
            release.Set();
            await load.WaitAsync(TestTimeout);
            row.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    public async Task FailedDetailsReplacementKeepsTheOriginalFormUntilPageDiscard()
    {
        var scheduler = new QueuedTaskScheduler();
        var form = new FormContent { TemplateJson = FormTemplate, DataJson = "{}" };
        var failed = new Mock<IFormContent>();
        failed.SetupGet(f => f.TemplateJson).Throws(new InvalidOperationException("Failed details replacement."));
        var rejected = CreateObservableDetails(failed.Object, out var rejectedEvents);
        var rejectedRemoved = TrackPropertyRemoval(rejectedEvents);
        var page = new Mock<IContentPage>();
        page.Setup(p => p.GetContent()).Returns([]);
        page.SetupGet(p => p.Details).Returns(new Details { Content = [form] });
        var viewModel = new CommandPaletteContentPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty);
        var detailsUpdates = 0;
        viewModel.DetailsChanged += (_, _) => detailsUpdates++;
        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            Assert.AreEqual(1, detailsUpdates);
            var original = viewModel.Details!;
            var originalForm = (ContentFormViewModel)original.Content[0];

            page.SetupGet(p => p.Details).Returns(rejected);
            page.Raise(p => p.PropChanged += null!, page.Object, new PropChangedEventArgs(nameof(IContentPage.Details)));
            scheduler.Drain();
            failed.VerifyGet(f => f.TemplateJson, Times.Once);
            Assert.AreSame(original, viewModel.Details);
            Assert.AreEqual(1, detailsUpdates);
            rejectedEvents.VerifyAdd(d => d.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);

            // The rejected details must no longer react to content changes.
            rejectedEvents.Raise(d => d.PropChanged += null!, rejected, new PropChangedEventArgs(nameof(Details.Content)));
            failed.VerifyGet(f => f.TemplateJson, Times.Once);
            form.DataJson = """{"sample":1}""";
            Assert.AreEqual(form.DataJson, originalForm.DataJson);
            await rejectedRemoved.WaitAsync(TestTimeout);
            rejectedEvents.VerifyRemove(d => d.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);

            await viewModel.CleanupAsync().WaitAsync(TestTimeout);
            form.DataJson = """{"sample":2}""";
            Assert.AreEqual("""{"sample":1}""", originalForm.DataJson);
        }
        finally
        {
            await viewModel.CleanupAsync().WaitAsync(TestTimeout);
        }
    }

    [TestMethod]
    public async Task FailedDetailsReplacementKeepsTheChangedTreeRootUntilPageDiscard()
    {
        var scheduler = new QueuedTaskScheduler();
        var tree = new TreeContent();
        var root = new Mock<IMarkdownContent>();
        root.SetupGet(m => m.Body).Returns("Current root");
        var removed = TrackPropertyRemoval(root);
        var page = new Mock<IContentPage>();
        page.Setup(p => p.GetContent()).Returns([]);
        page.SetupGet(p => p.Details).Returns(new Details { Content = [tree] });
        var viewModel = new CommandPaletteContentPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty);
        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            var original = viewModel.Details;
            Assert.IsNotNull(original);

            tree.RootContent = root.Object;
            scheduler.Drain();
            root.VerifyAdd(m => m.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);

            var failed = new Mock<IMarkdownContent>();
            failed.SetupGet(m => m.Body).Throws(new InvalidOperationException("Failed details replacement."));
            page.SetupGet(p => p.Details).Returns(new Details { Content = [failed.Object] });
            page.Raise(p => p.PropChanged += null!, page.Object, new PropChangedEventArgs(nameof(IContentPage.Details)));
            scheduler.Drain();
            failed.VerifyGet(m => m.Body, Times.Once);
            Assert.AreSame(original, viewModel.Details);
            root.VerifyRemove(m => m.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Never);
        }
        finally
        {
            await viewModel.CleanupAsync().WaitAsync(TestTimeout);
        }

        await removed.WaitAsync(TestTimeout);
        root.VerifyRemove(m => m.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }

    [TestMethod]
    public async Task ListItemDetailsKeepTheOriginalFormUntilReplacementSucceeds()
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var form = new FormContent { TemplateJson = FormTemplate, DataJson = "{}" };
        var item = new ListItem { Details = CreateObservableDetails(form, out var originalEvents) };
        var originalRemoved = TrackPropertyRemoval(originalEvents);
        var viewModel = new ListItemViewModel(item, new(context), DefaultContextMenuFactory.Instance);
        try
        {
            viewModel.SlowInitializeProperties();
            scheduler.Drain();
            var original = viewModel.Details!;
            var originalForm = (ContentFormViewModel)original.Content[0];

            var failed = new Mock<IFormContent>();
            failed.SetupGet(f => f.TemplateJson).Throws(new InvalidOperationException("Failed details replacement."));
            item.Details = new Details { Content = [failed.Object] };
            scheduler.Drain();
            failed.VerifyGet(f => f.TemplateJson, Times.Once);
            Assert.AreSame(original, viewModel.Details);
            originalEvents.VerifyRemove(d => d.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Never);
            form.DataJson = """{"sample":1}""";
            Assert.AreEqual(form.DataJson, originalForm.DataJson);

            var next = new FormContent { TemplateJson = FormTemplate, DataJson = "{}" };
            item.Details = CreateObservableDetails(next, out var nextEvents);
            var nextRemoved = TrackPropertyRemoval(nextEvents);
            scheduler.Drain();
            nextEvents.VerifyRemove(d => d.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Never);
            var current = (ContentFormViewModel)viewModel.Details!.Content[0];
            form.DataJson = """{"sample":2}""";
            Assert.AreEqual("""{"sample":1}""", originalForm.DataJson);
            next.DataJson = """{"sample":3}""";
            Assert.AreEqual(next.DataJson, current.DataJson);
            await originalRemoved.WaitAsync(TestTimeout);
            originalEvents.VerifyRemove(d => d.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);

            item.Details = null;
            Assert.IsNull(viewModel.Details);
            next.DataJson = """{"sample":4}""";
            Assert.AreEqual("""{"sample":3}""", current.DataJson);
            await nextRemoved.WaitAsync(TestTimeout);
            nextEvents.VerifyRemove(d => d.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    public async Task ClearingListItemDetailsRemovesTheShowDetailsCommandUntilDetailsReturn()
    {
        var context = CreateListViewModel(CreateListPage().Object);
        var item = new ListItem(new NoOpCommand { Name = "Primary" }) { Details = new Details() };
        var row = new ListItemViewModel(item, new(context), DefaultContextMenuFactory.Instance);
        try
        {
            row.SlowInitializeProperties();
            Assert.IsFalse(context.ShowDetails);
            Assert.HasCount(2, row.AllCommands);
            var original = row.SecondaryCommand;
            Assert.IsInstanceOfType<ShowDetailsCommand>(original?.Command.Model.Unsafe);

            item.Details = null;
            Assert.IsNull(row.Details);
            Assert.IsNull(row.SecondaryCommand);
            Assert.HasCount(1, row.AllCommands);
            Assert.AreSame(row.PrimaryMenuItem, row.AllCommands[0]);

            item.Details = new Details();
            Assert.HasCount(2, row.AllCommands);
            Assert.IsInstanceOfType<ShowDetailsCommand>(row.SecondaryCommand?.Command.Model.Unsafe);
            Assert.AreNotSame(original, row.SecondaryCommand);
        }
        finally
        {
            row.SafeCleanup();
            await context.CleanupAsync().WaitAsync(TestTimeout);
        }
    }

    [TestMethod]
    public async Task ClearingListItemDetailsPreservesAnExtensionCommandWithTheSameId()
    {
        var context = CreateListViewModel(CreateListPage().Object);
        var item = new ListItem { Details = new Details() };
        var row = new ListItemViewModel(item, new(context), DefaultContextMenuFactory.Instance);
        try
        {
            row.SlowInitializeProperties();
            var command = new NoOpCommand { Id = ShowDetailsCommand.ShowDetailsCommandId, Name = "Extension action" };
            item.MoreCommands = [new CommandContextItem(command)];
            Assert.AreSame(command, row.SecondaryCommand?.Command.Model.Unsafe);

            item.Details = null;
            Assert.AreSame(command, row.SecondaryCommand?.Command.Model.Unsafe);
        }
        finally
        {
            row.SafeCleanup();
            await context.CleanupAsync().WaitAsync(TestTimeout);
        }
    }

    private static IDetails CreateObservableDetails(IFormContent form, out Mock<INotifyPropChanged> events)
    {
        var details = new Mock<IDetails>();
        events = details.As<INotifyPropChanged>();
        details.As<IDetails2>().Setup(d => d.GetContent()).Returns([form]);
        return details.Object;
    }
}
