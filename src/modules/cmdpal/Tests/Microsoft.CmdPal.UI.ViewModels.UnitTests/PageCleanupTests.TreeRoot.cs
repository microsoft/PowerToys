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
    public async Task TreeRootReplacementDuringInitialLoadPreservesTheNewRootAndChildren()
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var first = new Mock<IFormContent>();
        var removed = TrackPropertyRemoval(first);
        first.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        first.SetupGet(f => f.DataJson).Returns("{}");
        var tree = new Mock<ITreeContent>();
        tree.SetupGet(t => t.RootContent).Returns(first.Object);
        tree.Setup(t => t.GetChildren()).Returns([new MarkdownContent { Body = "Child" }]);
        first.SetupAdd(f => f.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() =>
            {
                tree.SetupGet(t => t.RootContent).Returns(new MarkdownContent { Body = "Latest" });
                tree.Raise(t => t.PropChanged += null!, tree.Object, new PropChangedEventArgs(nameof(ITreeContent.RootContent)));
            });

        var viewModel = new ContentTreeViewModel(tree.Object, new(context));
        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            Assert.IsInstanceOfType<ContentMarkdownViewModel>(viewModel.Root[0]);
            Assert.AreEqual("Latest", ((ContentMarkdownViewModel)viewModel.Root[0]).Body);
            Assert.AreEqual("Child", ((ContentMarkdownViewModel)viewModel.Children[0]).Body);
            await removed.WaitAsync(TestTimeout);
            first.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
            tree.VerifyAdd(t => t.ItemsChanged += It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>(), Times.Once);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    public void FailedTreeRootReplacementDuringInitialLoadPreservesTheInitialForm()
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var first = new Mock<IFormContent>();
        first.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        var failed = new Mock<IFormContent>();
        failed.SetupGet(f => f.TemplateJson).Throws(new InvalidOperationException("Failed to load the replacement root."));
        var tree = new TreeContent { RootContent = first.Object };
        first.SetupGet(f => f.DataJson).Returns(() =>
        {
            tree.RootContent = failed.Object;
            return "{}";
        });

        var viewModel = new ContentTreeViewModel(tree, new(context));
        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();

            failed.VerifyGet(f => f.TemplateJson, Times.Once);
            Assert.HasCount(1, viewModel.Root);
            first.SetupGet(f => f.DataJson).Returns("""{"sample":2}""");
            first.Raise(f => f.PropChanged += null!, first.Object, new PropChangedEventArgs(nameof(IFormContent.DataJson)));
            Assert.AreEqual("""{"sample":2}""", ((ContentFormViewModel)viewModel.Root[0]).DataJson);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    public async Task FailedInitialTreeRootReleasesTheTreeSubscription()
    {
        var context = new PageViewModel(Mock.Of<IPage>(), new QueuedTaskScheduler(), new TestHost(), CommandProviderContext.Empty);
        var tree = new Mock<ITreeContent>();
        var removed = TrackPropertyRemoval(tree);
        tree.SetupGet(t => t.RootContent).Throws(new InvalidOperationException("Failed to fetch the root."));
        var viewModel = new ContentTreeViewModel(tree.Object, new(context));
        Assert.ThrowsExactly<InvalidOperationException>(viewModel.InitializeProperties);
        viewModel.SafeCleanup();
        tree.VerifyAdd(t => t.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        await removed.WaitAsync(TestTimeout);
        tree.VerifyRemove(t => t.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        tree.VerifyAdd(t => t.ItemsChanged += It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>(), Times.Never);
        GC.KeepAlive(context);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task TreeRootChangesReleaseTheOldFormAndInitializeTheReplacement(bool replaceBeforeClear)
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var first = new FormContent { TemplateJson = FormTemplate, DataJson = "{}" };
        var second = new Mock<IFormContent>();
        var removed = TrackPropertyRemoval(second);
        second.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        second.SetupGet(f => f.DataJson).Returns("""{"sample":2}""");
        var tree = new TreeContent { RootContent = first };
        var viewModel = new ContentTreeViewModel(tree, new(context));
        try
        {
            viewModel.InitializeProperties();
            scheduler.Drain();
            var previous = (ContentFormViewModel)viewModel.Root[0];
            first.DataJson = """{"sample":1}""";
            Assert.AreEqual(first.DataJson, previous.DataJson);

            tree.RootContent = replaceBeforeClear ? second.Object : null;
            scheduler.Drain();
            first.DataJson = """{"sample":3}""";
            Assert.AreEqual("""{"sample":1}""", previous.DataJson);
            if (replaceBeforeClear)
            {
                var current = (ContentFormViewModel)viewModel.Root[0];
                Assert.AreSame(current, viewModel.RootContent);
                Assert.AreEqual(second.Object.DataJson, current.DataJson);
                second.SetupGet(f => f.DataJson).Returns("""{"sample":4}""");
                second.Raise(f => f.PropChanged += null!, second.Object, new PropChangedEventArgs(nameof(IFormContent.DataJson)));
                Assert.AreEqual(second.Object.DataJson, current.DataJson);

                tree.RootContent = null;
                scheduler.Drain();
                await removed.WaitAsync(TestTimeout);
                second.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
            }

            Assert.IsNull(viewModel.RootContent);
            Assert.IsEmpty(viewModel.Root);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }

        second.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), replaceBeforeClear ? Times.Once() : Times.Never());
    }

    [TestMethod]
    public async Task FailedTreeRootInitializationReleasesTheCandidateAndKeepsThePreviousFormUntilDiscard()
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var first = new FormContent { TemplateJson = FormTemplate, DataJson = "{}" };
        var tree = new TreeContent { RootContent = first };
        var viewModel = new ContentTreeViewModel(tree, new(context));
        var failed = new Mock<IFormContent>();
        var removed = TrackPropertyRemoval(failed);
        failed.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        failed.SetupGet(f => f.DataJson).Returns("{}");
        failed.SetupAdd(f => f.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Throws(new InvalidOperationException("Failed to subscribe to the replacement form."));

        viewModel.InitializeProperties();
        scheduler.Drain();
        var previous = (ContentFormViewModel)viewModel.Root[0];
        try
        {
            tree.RootContent = failed.Object;
            scheduler.Drain();
            await removed.WaitAsync(TestTimeout);
            failed.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
            Assert.AreSame(previous, viewModel.RootContent);
            first.DataJson = """{"sample":1}""";
            Assert.AreEqual(first.DataJson, previous.DataJson);
        }
        finally
        {
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }

        first.DataJson = """{"sample":2}""";
        Assert.AreEqual("""{"sample":1}""", previous.DataJson);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task TreeRootInitializationCannotOverwriteANewerRootOrPublishAfterDiscard(bool discard)
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new PageViewModel(Mock.Of<IPage>(), scheduler, new TestHost(), CommandProviderContext.Empty);
        var tree = new TreeContent();
        var viewModel = new ContentTreeViewModel(tree, new(context));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var pending = new Mock<IFormContent>();
        pending.SetupGet(f => f.TemplateJson).Returns(FormTemplate);
        pending.SetupGet(f => f.DataJson).Returns("{}");
        pending.SetupAdd(f => f.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => Block(entered, release));

        viewModel.InitializeProperties();
        scheduler.Drain();
        var change = Task.Run(() => tree.RootContent = pending.Object);
        try
        {
            await entered.Task.WaitAsync(TestTimeout);
            if (discard)
            {
                await Task.Run(viewModel.SafeCleanup).WaitAsync(TestTimeout);
            }
            else
            {
                await Task.Run(() => tree.RootContent = new MarkdownContent { Body = "Latest" }).WaitAsync(TestTimeout);
            }

            release.Set();
            await change.WaitAsync(TestTimeout);
            scheduler.Drain();
            pending.VerifyRemove(f => f.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
            if (discard)
            {
                Assert.IsEmpty(viewModel.Root);
            }
            else
            {
                Assert.AreEqual("Latest", ((ContentMarkdownViewModel)viewModel.Root[0]).Body);
            }
        }
        finally
        {
            release.Set();
            await change.WaitAsync(TestTimeout);
            viewModel.SafeCleanup();
            GC.KeepAlive(context);
        }
    }
}
