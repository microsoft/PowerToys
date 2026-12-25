// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public partial class ProviderSettingsViewModelTests
{
    [TestMethod]
    [DataRow(false, 1)]
    [DataRow(true, 2)]
    public async Task SettingsPage_RefreshesOnlyOptedInContentOncePerVisitAsync(bool dynamicSettings, int expectedFetches)
    {
        var page = new CountingPage();
        var settings = dynamicSettings
            ? Mock.Of<IDynamicCommandSettings>(model => model.SettingsPage == page && model.RefreshOnOpen)
            : Mock.Of<ICommandSettings>(model => model.SettingsPage == page);
        var provider = Mock.Of<ICommandProvider>(model => model.Settings == settings);
        var wrapper = new CommandProviderWrapper(provider, TaskScheduler.Default);
        var service = Mock.Of<ISettingsService>();
        using var first = new ProviderSettingsViewModel(wrapper, new ProviderSettings(), service);
        var original = await OpenAsync(first);
        try
        {
            Assert.AreEqual(1, page.Fetches);
            Assert.AreSame(original, first.SettingsPage);
            using var second = new ProviderSettingsViewModel(wrapper, new ProviderSettings(), service);
            var reopened = await OpenAsync(second);
            if (dynamicSettings)
            {
                Assert.AreNotSame(original, reopened);
            }
            else
            {
                Assert.AreSame(original, reopened);
            }

            Assert.AreSame(reopened, second.SettingsPage);
            Assert.AreEqual(expectedFetches, page.Fetches);
        }
        finally
        {
            if (!dynamicSettings)
            {
                original.SafeCleanup();
            }
        }
    }

    [TestMethod]
    public async Task SettingsPage_LateFetchFromDisposedVisitCannotReplaceCurrentContentAsync()
    {
        var timeout = TimeSpan.FromSeconds(10);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleaned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var page = new Mock<IContentPage>();
        var attempts = 0;
        page.Setup(model => model.GetContent()).Returns(() =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                started.SetResult();
                release.Wait(timeout);
                return new IContent[] { new PlainTextContent("Old") };
            }

            return new IContent[] { new PlainTextContent("Current") };
        });
        page.SetupRemove(model => model.ItemsChanged -= It.IsAny<TypedEventHandler<object, IItemsChangedEventArgs>>())
            .Callback(() => cleaned.TrySetResult());
        var settings = Mock.Of<IDynamicCommandSettings>(model => model.SettingsPage == page.Object && model.RefreshOnOpen);
        var wrapper = new CommandProviderWrapper(Mock.Of<ICommandProvider>(model => model.Settings == settings), new ImmediateScheduler());
        var service = Mock.Of<ISettingsService>();
        using var first = new ProviderSettingsViewModel(wrapper, new ProviderSettings(), service);
        _ = first.SettingsPage;
        await started.Task.WaitAsync(timeout);
        first.Dispose();

        using var second = new ProviderSettingsViewModel(wrapper, new ProviderSettings(), service);
        try
        {
            var current = await OpenAsync(second);
            var original = Assert.IsInstanceOfType<ContentPlainTextViewModel>(current.Content[0]);
            Assert.AreEqual("Current", original.Text);
            release.Set();
            await cleaned.Task.WaitAsync(timeout);
            Assert.AreSame(original, current.Content[0]);
        }
        finally
        {
            release.Set();
        }
    }

    private sealed class ImmediateScheduler : TaskScheduler
    {
        protected override IEnumerable<Task> GetScheduledTasks()
        {
            return [];
        }

        protected override void QueueTask(Task task)
        {
            TryExecuteTask(task);
        }

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued)
        {
            return TryExecuteTask(task);
        }
    }

    private static async Task<ContentPageViewModel> OpenAsync(ProviderSettingsViewModel viewModel)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ProviderSettingsViewModel.SettingsPage))
            {
                ready.TrySetResult();
            }
        };

        if (viewModel.SettingsPage is null)
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.IsFalse(viewModel.LoadingSettings);
        var page = viewModel.SettingsPage;
        Assert.IsNotNull(page);
        return page;
    }

    private sealed partial class CountingPage : ContentPage
    {
        private int _fetches;

        public int Fetches => Volatile.Read(ref _fetches);

        public override IContent[] GetContent()
        {
            Interlocked.Increment(ref _fetches);
            return [];
        }
    }
}
