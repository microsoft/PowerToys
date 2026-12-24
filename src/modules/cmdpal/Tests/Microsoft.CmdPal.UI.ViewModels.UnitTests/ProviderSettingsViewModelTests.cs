// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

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
            Assert.AreSame(original, await OpenAsync(second));
            Assert.AreSame(original, second.SettingsPage);
            Assert.AreEqual(expectedFetches, page.Fetches);
        }
        finally
        {
            original.SafeCleanup();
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
