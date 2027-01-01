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
    public async Task DiscardingDetailsReleasesTheReplacementTreeRoot()
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var replacement = new Mock<IMarkdownContent>();
        replacement.SetupGet(m => m.Body).Returns("Replacement");
        var removed = TrackPropertyRemoval(replacement);
        var tree = new TreeContent();
        var viewModel = new DetailsViewModel(new Details { Content = [tree] }, new(context));
        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            Assert.HasCount(1, viewModel.Content);

            tree.RootContent = replacement.Object;
            scheduler.Drain();
            var content = (ContentTreeViewModel)viewModel.Content[0];
            Assert.IsInstanceOfType<ContentMarkdownViewModel>(content.RootContent);
            replacement.VerifyAdd(m => m.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }

        await removed.WaitAsync(TestTimeout);
        replacement.VerifyRemove(m => m.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DetailsFormStopsReceivingChangesAfterReplacementOrDiscard(bool replace)
    {
        var scheduler = new QueuedTaskScheduler();
        var detached = new TaskCompletionSource<TaskScheduler>(TaskCreationOptions.RunContinuationsAsynchronously);
        var form = new Mock<IFormContent>();
        Mock<IFormContent>? replacement = null;
        form.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        form.SetupGet(f => f.DataJson).Returns("{}");
        form.SetupRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => detached.TrySetResult(TaskScheduler.Current));
        var details = new Details { Content = [form.Object] };
        var page = new Mock<IContentPage>();
        page.SetupGet(p => p.Details).Returns(details);
        page.Setup(p => p.GetContent()).Returns([]);
        var viewModel = new CommandPaletteContentPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty);
        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            var content = viewModel.Details!.Content;
            var previous = (ContentFormViewModel)content[0];
            form.SetupGet(f => f.DataJson).Returns("""{"sample":1}""");
            form.Raise(f => f.PropChanged += null!, form.Object, new PropChangedEventArgs(nameof(IFormContent.DataJson)));
            Assert.AreEqual("""{"sample":1}""", previous.DataJson);

            if (replace)
            {
                replacement = new Mock<IFormContent>();
                replacement.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
                replacement.SetupGet(f => f.DataJson).Returns("{}");
                details.Content = [replacement.Object];
                scheduler.Drain();
                replacement.SetupGet(f => f.DataJson).Returns("""{"sample":3}""");
                replacement.Raise(f => f.PropChanged += null!, replacement.Object, new PropChangedEventArgs(nameof(IFormContent.DataJson)));
                Assert.AreEqual("""{"sample":3}""", ((ContentFormViewModel)content[0]).DataJson);
            }
            else
            {
                await viewModel.CleanupAsync().WaitAsync(TestTimeout);
                Assert.AreSame(previous, content[0]);
            }

            Assert.AreNotSame(scheduler, await detached.Task.WaitAsync(TestTimeout));
            form.SetupGet(f => f.DataJson).Returns("""{"sample":2}""");
            form.Raise(f => f.PropChanged += null!, form.Object, new PropChangedEventArgs(nameof(IFormContent.DataJson)));
            Assert.AreEqual("""{"sample":1}""", previous.DataJson);
        }
        finally
        {
            await viewModel.CleanupAsync().WaitAsync(TestTimeout);
        }

        form.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        replacement?.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }

    [TestMethod]
    public async Task DetailsCleanupRejectsAndReleasesUnpublishedForms()
    {
        var scheduler = new QueuedTaskScheduler();
        var detached = new TaskCompletionSource<TaskScheduler>(TaskCreationOptions.RunContinuationsAsynchronously);
        var form = new Mock<IFormContent>();
        form.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        form.SetupGet(f => f.DataJson).Returns("{}");
        form.SetupRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => detached.TrySetResult(TaskScheduler.Current));
        var page = new Mock<IContentPage>();
        page.SetupGet(p => p.Details).Returns(new Details { Content = [form.Object] });
        page.Setup(p => p.GetContent()).Returns([]);
        var viewModel = new CommandPaletteContentPageViewModel(page.Object, scheduler, new TestHost(), CommandProviderContext.Empty);
        viewModel.InitializeProperties();
        var content = viewModel.Details!.Content;
        Assert.IsEmpty(content);

        await viewModel.CleanupAsync().WaitAsync(TestTimeout);
        scheduler.Drain();

        Assert.IsEmpty(content);
        Assert.AreNotSame(scheduler, await detached.Task.WaitAsync(TestTimeout));
        form.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }

    [TestMethod]
    public async Task SlowDetailsRefreshReleasesItsFormsWithoutReplacingNewerContent()
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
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
        var details = new Details();
        var viewModel = new DetailsViewModel(details, new(context));
        viewModel.InitializeProperties();
        scheduler.Drain();
        var refresh = Task.Run(() => details.Content = [pending.Object]);
        try
        {
            await entered.Task.WaitAsync(TestTimeout);
            var latest = new FormContent { TemplateJson = FormTemplate, DataJson = "{}" };
            await Task.Run(() => details.Content = [latest]).WaitAsync(TestTimeout);
            scheduler.Drain();
            var current = (ContentFormViewModel)viewModel.Content[0];

            release.Set();
            await refresh.WaitAsync(TestTimeout);
            scheduler.Drain();
            Assert.AreSame(current, viewModel.Content[0]);
            await detached.Task.WaitAsync(TestTimeout);
            latest.DataJson = """{"sample":2}""";
            Assert.AreEqual(latest.DataJson, current.DataJson);
        }
        finally
        {
            release.Set();
            await refresh.WaitAsync(TestTimeout);
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    public void FailedDetailsRefreshPreservesQueuedContent()
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var first = new FormContent { TemplateJson = FormTemplate, DataJson = "{}" };
        var failed = new Mock<IFormContent>();
        failed.SetupGet(f => f.TemplateJson).Throws(new InvalidOperationException("Failed to load the replacement form."));
        var details = new Details { Content = [first] };
        var viewModel = new DetailsViewModel(details, new(context));
        try
        {
            viewModel.InitializeProperties();
            Assert.IsEmpty(viewModel.Content);
            details.Content = [failed.Object];
            scheduler.Drain();

            failed.VerifyGet(f => f.TemplateJson, Times.Once);
            Assert.HasCount(1, viewModel.Content);
            first.DataJson = """{"sample":2}""";
            Assert.AreEqual(first.DataJson, ((ContentFormViewModel)viewModel.Content[0]).DataJson);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    public async Task DetailsInitializationFailureReleasesPartiallyInitializedForms()
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var form = new Mock<IFormContent>();
        form.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        form.SetupGet(f => f.DataJson).Returns("{}");
        var failed = new Mock<IFormContent>();
        failed.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        failed.SetupGet(f => f.DataJson).Returns("{}");
        failed.SetupAdd(f => f.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Throws(new InvalidOperationException("Failed to subscribe to the form."));
        var removed = Task.WhenAll(TrackPropertyRemoval(form), TrackPropertyRemoval(failed));
        var details = new Details { Content = [form.Object, failed.Object] };
        var viewModel = new DetailsViewModel(details, new(context));
        try
        {
            Assert.ThrowsExactly<InvalidOperationException>(viewModel.InitializeProperties);
            scheduler.Drain();
            Assert.IsEmpty(viewModel.Content);
            await removed.WaitAsync(TestTimeout);
            form.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
            failed.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }
    }
}
