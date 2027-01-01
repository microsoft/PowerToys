// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
    public async Task FailedContentRefreshReleasesStagedContentWithoutFetchingThePageNameAgain()
    {
        var scheduler = new QueuedTaskScheduler();
        var page = new Mock<IContentPage>();
        page.SetupGet(p => p.Name).Returns("Cached name");
        page.Setup(p => p.GetContent()).Returns([]);
        var viewModel = new CommandPaletteContentPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty);
        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            page.Invocations.Clear();

            var first = new Mock<IMarkdownContent>();
            first.SetupGet(m => m.Body).Returns("First");
            var removed = TrackPropertyRemoval(first);
            var second = new Mock<IMarkdownContent>();
            var failure = new InvalidOperationException("Failed to load the second item.");
            second.SetupGet(m => m.Body).Throws(failure);
            page.Setup(p => p.GetContent()).Returns([first.Object, second.Object]);

            var error = Assert.ThrowsExactly<InvalidOperationException>(() =>
                page.Raise(p => p.ItemsChanged += null!, page.Object, new ItemsChangedEventArgs(-1)));

            Assert.AreSame(failure, error);
            page.VerifyGet(p => p.Name, Times.Never);
            await removed.WaitAsync(TestTimeout);
            first.VerifyAdd(m => m.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
            first.VerifyRemove(m => m.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        }
        finally
        {
            await viewModel.CleanupAsync().WaitAsync(TestTimeout);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CleanupDuringPublicationReleasesEveryForm(bool details)
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var first = new FormContent { TemplateJson = FormTemplate, DataJson = "{}" };
        var last = new Mock<IFormContent>();
        var detached = new TaskCompletionSource<TaskScheduler>(TaskCreationOptions.RunContinuationsAsynchronously);
        last.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        last.SetupGet(f => f.DataJson).Returns("{}");
        last.SetupRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => detached.TrySetResult(TaskScheduler.Current));
        IContent[] forms = [first, last.Object];
        ExtensionObjectViewModel owner;
        ObservableCollection<ContentViewModel> items;
        if (details)
        {
            var pane = new DetailsViewModel(new Details { Content = forms }, new(context));
            owner = pane;
            items = pane.Content;
        }
        else
        {
            var tree = new ContentTreeViewModel(new TreeContent { Children = forms }, new(context));
            owner = tree;
            items = tree.Children;
        }

        items.CollectionChanged += (_, _) =>
        {
            if (items.Count == 1)
            {
                owner.SafeCleanup();
            }
        };

        try
        {
            owner.InitializeProperties();
            scheduler.Drain();

            first.DataJson = """{"sample":1}""";
            Assert.AreEqual("{}", ((ContentFormViewModel)items[0]).DataJson);
            Assert.AreNotSame(scheduler, await detached.Task.WaitAsync(TestTimeout));
            last.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        }
        finally
        {
            owner.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SlowContentRefreshReleasesItsFormWithoutReplacingNewerContent(bool nested)
    {
        var scheduler = new QueuedTaskScheduler();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var detached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var pending = new Mock<IFormContent>();
        pending.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        pending.SetupGet(f => f.DataJson).Returns("{}");
        pending.SetupAdd(f => f.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => Block(entered, release));
        pending.SetupRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => detached.TrySetResult());
        var page = new Mock<IContentPage>();
        var tree = new Mock<ITreeContent>();
        IContent[] content = [];
        tree.Setup(t => t.GetChildren()).Returns(() => content);
        page.Setup(p => p.GetContent()).Returns(() => nested ? [tree.Object] : content);
        var viewModel = new CommandPaletteContentPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty);

        void ChangeContent(IContent item)
        {
            content = [item];
            if (nested)
            {
                tree.Raise(t => t.ItemsChanged += null!, tree.Object, new ItemsChangedEventArgs(1));
            }
            else
            {
                page.Raise(p => p.ItemsChanged += null!, page.Object, new ItemsChangedEventArgs(1));
            }
        }

        viewModel.InitializeProperties();
        scheduler.Drain();
        var visible = nested ? ((ContentTreeViewModel)viewModel.Content[0]).Children : viewModel.Content;
        var refresh = Task.Run(() => ChangeContent(pending.Object));
        try
        {
            await entered.Task.WaitAsync(TestTimeout);
            var latest = new FormContent { TemplateJson = FormTemplate, DataJson = """{"sample":1}""" };
            await Task.Run(() => ChangeContent(latest)).WaitAsync(TestTimeout);
            scheduler.Drain();
            var current = (ContentFormViewModel)visible[0];
            Assert.AreEqual(latest.DataJson, current.DataJson);

            release.Set();
            await refresh.WaitAsync(TestTimeout);
            scheduler.Drain();
            Assert.AreSame(current, visible[0]);
            await detached.Task.WaitAsync(TestTimeout);
            latest.DataJson = """{"sample":2}""";
            Assert.AreEqual(latest.DataJson, current.DataJson);
        }
        finally
        {
            release.Set();
            await refresh.WaitAsync(TestTimeout);
            await viewModel.CleanupAsync().WaitAsync(TestTimeout);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RejectedContentPublicationReleasesTheUnpublishedForm(bool nested)
    {
        var scheduler = new RejectingTaskScheduler();
        var page = new Mock<IContentPage>();
        var context = new CommandPaletteContentPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty);
        var form = new Mock<IFormContent>();
        var removed = TrackPropertyRemoval(form);
        form.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        form.SetupGet(f => f.DataJson).Returns("{}");
        form.SetupAdd(f => f.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => scheduler.Reject = true);
        page.Setup(p => p.GetContent()).Returns([form.Object]);
        var tree = new ContentTreeViewModel(new TreeContent { Children = [form.Object] }, new(context));
        try
        {
            ExtensionObjectViewModel owner = nested ? tree : context;
            Assert.ThrowsExactly<TaskSchedulerException>(owner.InitializeProperties);
        }
        finally
        {
            tree.SafeCleanup();
            await context.CleanupAsync().WaitAsync(TestTimeout);
        }

        form.VerifyAdd(f => f.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        await removed.WaitAsync(TestTimeout);
        form.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }

    private sealed class RejectingTaskScheduler : TaskScheduler
    {
        internal bool Reject { get; set; }

        protected override IEnumerable<Task> GetScheduledTasks()
        {
            return [];
        }

        protected override void QueueTask(Task task)
        {
            if (Reject)
            {
                throw new TaskSchedulerException("UI dispatch rejected.");
            }

            TryExecuteTask(task);
        }

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued)
        {
            return false;
        }
    }
}
