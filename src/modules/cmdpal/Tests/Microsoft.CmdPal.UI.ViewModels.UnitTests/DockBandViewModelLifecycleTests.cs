// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public partial class DockBandViewModelLifecycleTests
{
    private sealed class TestPageContext : IPageContext
    {
        public TaskScheduler Scheduler => TaskScheduler.Default;

        public ICommandProviderContext ProviderContext => CommandProviderContext.Empty;

        public void ShowException(Exception ex, string? extensionHint = null)
        {
            throw new AssertFailedException($"Unexpected exception from view model: {ex}");
        }
    }

    private sealed partial class BlockingListPage : ListPage, IListPage, IDisposable, IPresentationLifecycle
    {
        private readonly ManualResetEventSlim _getItemsEntered = new();
        private readonly ManualResetEventSlim _releaseGetItems = new();
        private int _blockNextGetItems;
        private int _getItemsCallCount;

        internal Action? Subscribing { get; init; }

        internal Func<int, IListItem[]>? FetchItems { get; init; }

        event global::Windows.Foundation.TypedEventHandler<object, IItemsChangedEventArgs> INotifyItemsChanged.ItemsChanged
        {
            add
            {
                Subscribing?.Invoke();
                ItemsChanged += value;
            }

            remove
            {
                ItemsChanged -= value;
            }
        }

        internal TaskCompletionSource<Guid> PresentationStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<Guid> PresentationEnded { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int GetItemsCallCount => Volatile.Read(ref _getItemsCallCount);

        public void OnPresentationStarted(Guid presentationId, IPresentationContext? context)
        {
            PresentationStarted.SetResult(presentationId);
        }

        public void OnPresentationEnded(Guid presentationId)
        {
            PresentationEnded.SetResult(presentationId);
        }

        public override IListItem[] GetItems()
        {
            var call = Interlocked.Increment(ref _getItemsCallCount);
            if (Interlocked.Exchange(ref _blockNextGetItems, 0) != 0)
            {
                _getItemsEntered.Set();
                if (!_releaseGetItems.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new TimeoutException("Timed out waiting to resume Dock band initialization.");
                }
            }

            return FetchItems?.Invoke(call) ?? [];
        }

        public void BlockNextGetItems()
        {
            _getItemsEntered.Reset();
            _releaseGetItems.Reset();
            Interlocked.Exchange(ref _blockNextGetItems, 1);
        }

        public bool WaitForGetItems() => _getItemsEntered.Wait(TimeSpan.FromSeconds(5));

        public void ReleaseGetItems() => _releaseGetItems.Set();

        public void TriggerItemsChanged() => RaiseItemsChanged();

        public void Dispose()
        {
            _getItemsEntered.Dispose();
            _releaseGetItems.Dispose();
        }
    }

    private sealed partial class SharedPage : ListPage, IPresentationLifecycle
    {
        private readonly Channel<Guid> _started = Channel.CreateUnbounded<Guid>();
        private readonly Channel<Guid> _stopped = Channel.CreateUnbounded<Guid>();

        public void OnPresentationStarted(Guid presentationId, IPresentationContext? context)
        {
            _started.Writer.TryWrite(presentationId);
        }

        public void OnPresentationEnded(Guid presentationId)
        {
            _stopped.Writer.TryWrite(presentationId);
        }

        public async Task<Guid> ExpectAsync(bool active)
        {
            return await (active ? _started : _stopped).Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [TestMethod]
    public async Task DisposingOneDockAndRestoringAnEditBalanceSharedVisits()
    {
        var context = new TestPageContext();
        var page = new SharedPage { Id = "test.dock.shared", Name = "Shared" };
        var root = new CommandItemViewModel(
            new(new CommandItem(page)),
            new WeakReference<IPageContext>(context),
            DefaultContextMenuFactory.Instance);
        root.SlowInitializeProperties();
        var settings = new DockBandSettings { ProviderId = "test", CommandId = page.Id };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(new SettingsModel
        {
            DockSettings = new DockSettings { StartBands = [settings], CenterBands = [], EndBands = [] },
        });
        using var services = new ServiceCollection()
            .AddSingleton(service.Object)
            .AddSingleton(TaskScheduler.Default)
            .AddSingleton<IContextMenuFactory>(DefaultContextMenuFactory.Instance)
            .BuildServiceProvider();
        using var manager = new TopLevelCommandManager(services, []);
        using var a = new DockViewModel(manager, DefaultContextMenuFactory.Instance, TaskScheduler.Default, service.Object);
        using var b = new DockViewModel(manager, DefaultContextMenuFactory.Instance, TaskScheduler.Default, service.Object);

        async Task<Guid> MountAsync(DockViewModel dock)
        {
            var band = new DockBandViewModel(root, new(context), settings, service.Object, DefaultContextMenuFactory.Instance);
            dock.StartItems.Add(band);
            await Task.Run(band.InitializeProperties);
            return await page.ExpectAsync(true);
        }

        try
        {
            var first = await MountAsync(a);
            var second = await MountAsync(b);
            Assert.AreNotEqual(first, second);
            a.Dispose();
            Assert.AreEqual(first, await page.ExpectAsync(false));

            b.SnapshotBandOrder();
            b.UnpinBand(b.StartItems[0]);
            Assert.AreEqual(second, await page.ExpectAsync(false));
            var added = await MountAsync(b);
            b.RestoreBandOrder();
            Assert.AreEqual(added, await page.ExpectAsync(false));
            var restored = await page.ExpectAsync(true);
            Assert.AreNotEqual(second, restored);

            b.SnapshotBandOrder();
            b.RemoveBandById(page.Id);
            b.SaveBandOrder();
            Assert.AreEqual(restored, await page.ExpectAsync(false));
        }
        finally
        {
            root.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task QueuedBandReplacementSurvivesEditing(bool save)
    {
        var context = new TestPageContext();
        var oldPage = new SharedPage { Id = "test.dock.replaced", Name = "Old" };
        var newPage = new SharedPage { Id = oldPage.Id, Name = "New" };
        var settings = new SettingsModel
        {
            DockSettings = new DockSettings
            {
                StartBands = [new DockBandSettings { ProviderId = "test", CommandId = oldPage.Id }],
                CenterBands = [],
                EndBands = [],
            },
        };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(() => settings);
        service.Setup(s => s.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()))
            .Callback<Func<SettingsModel, SettingsModel>, bool>((transform, _) => settings = transform(settings));
        using var services = new ServiceCollection()
            .AddSingleton(service.Object)
            .AddSingleton(TaskScheduler.Default)
            .AddSingleton<IContextMenuFactory>(DefaultContextMenuFactory.Instance)
            .BuildServiceProvider();
        using var manager = new TopLevelCommandManager(services, []);
        var ui = new TaskFactory(new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);

        TopLevelViewModel CreateBand(SharedPage page)
        {
            var item = new CommandItemViewModel(new(new CommandItem(page)), new(context), DefaultContextMenuFactory.Instance);
            item.SlowInitializeProperties();
            return new TopLevelViewModel(item, TopLevelType.DockBand, CommandPaletteHost.Instance, CommandProviderContext.Empty, new(), services, DefaultContextMenuFactory.Instance);
        }

        var oldBand = CreateBand(oldPage);
        var newBand = CreateBand(newPage);
        manager.DockBands.Add(oldBand);
        using var dock = new DockViewModel(manager, DefaultContextMenuFactory.Instance, ui.Scheduler!, service.Object);
        try
        {
            dock.InitializeBands();
            var first = await oldPage.ExpectAsync(true);
            var editing = await ui.StartNew(() =>
            {
                dock.SnapshotBandOrder();
                var current = dock.StartItems[0];
                manager.DockBands.ReplaceWith([newBand]);
                return current;
            });
            await ui.StartNew(() =>
            {
                Assert.AreSame(editing, dock.StartItems[0]);
                Assert.IsEmpty(dock.GetAvailableBandsToAdd());

                if (save)
                {
                    dock.SaveBandOrder();
                }
                else
                {
                    dock.RestoreBandOrder();
                }
            });

            Assert.HasCount(1, settings.DockSettings.StartBands);
            Assert.AreEqual(first, await oldPage.ExpectAsync(false));
            var second = await newPage.ExpectAsync(true);

            dock.Dispose();
            Assert.AreEqual(second, await newPage.ExpectAsync(false));
        }
        finally
        {
            oldBand.Cleanup();
            newBand.Cleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    public async Task UnmountDoesNotWaitForAnExtensionEventAccessor()
    {
        var context = new TestPageContext();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var page = new BlockingListPage
        {
            Subscribing = () =>
            {
                entered.SetResult();
                release.Wait(TimeSpan.FromSeconds(10));
            },
        };
        var root = new CommandItemViewModel(
            new(new CommandItem(page)),
            new WeakReference<IPageContext>(context),
            DefaultContextMenuFactory.Instance);
        root.SlowInitializeProperties();
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(new SettingsModel());
        var band = new DockBandViewModel(root, new(context), new DockBandSettings { CommandId = "test", ProviderId = "test" }, service.Object, DefaultContextMenuFactory.Instance);
        var initialization = Task.Run(band.InitializeProperties);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Run(() => band.SetMounted(false)).WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            release.Set();
            await initialization;
            band.SafeCleanup();
            root.SafeCleanup();
            GC.KeepAlive(context);
        }

        Assert.IsFalse(page.PresentationStarted.Task.IsCompleted);
    }

    [TestMethod]
    public async Task BandRemainsActiveAfterFirstFetchFailsAndItemsRecover()
    {
        var context = new TestPageContext();
        var failure = new InvalidOperationException("First fetch failed.");
        var item = new ListItem(new NoOpCommand()) { Title = "Recovered" };
        using var page = new BlockingListPage
        {
            Id = "test.dock.recovery",
            FetchItems = call => call == 1 ? throw failure : [item],
        };
        var root = new CommandItemViewModel(new(new CommandItem(page)), new(context), DefaultContextMenuFactory.Instance);
        root.SlowInitializeProperties();
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(new SettingsModel());
        var settings = new DockBandSettings { ProviderId = "test", CommandId = page.Id };
        var band = new DockBandViewModel(root, new(context), settings, service.Object, DefaultContextMenuFactory.Instance);
        var published = new TaskCompletionSource<ICommandItem?>(TaskCreationOptions.RunContinuationsAsynchronously);
        band.Items.CollectionChanged += (_, args) =>
        {
            if (args.NewItems?[0] is DockItemViewModel added)
            {
                published.TrySetResult(added.Model.Unsafe);
            }
        };

        try
        {
            Assert.AreSame(failure, Assert.ThrowsExactly<InvalidOperationException>(band.InitializeProperties));
            page.TriggerItemsChanged();
            Assert.AreSame(item, await published.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.AreEqual(2, page.GetItemsCallCount);

            var id = await page.PresentationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            band.SafeCleanup();
            Assert.AreEqual(id, await page.PresentationEnded.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            band.SafeCleanup();
            root.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task BandPresentationFollowsInitializationAndCleanup(bool cleanupDuringFetch)
    {
        var context = new TestPageContext();
        var page = new BlockingListPage
        {
            Id = "test.dock.lifecycle",
            Name = "Lifecycle test",
            Title = "Lifecycle test",
        };
        var root = new CommandItemViewModel(
            new(new CommandItem(page) { Title = page.Title }),
            new WeakReference<IPageContext>(context),
            DefaultContextMenuFactory.Instance);
        root.SlowInitializeProperties();

        var settingsService = new Mock<ISettingsService>();
        settingsService.SetupGet(service => service.Settings).Returns(new SettingsModel());
        var band = new DockBandViewModel(
            root,
            new WeakReference<IPageContext>(context),
            new DockBandSettings { ProviderId = "test", CommandId = page.Id },
            settingsService.Object,
            DefaultContextMenuFactory.Instance);

        try
        {
            if (!cleanupDuringFetch)
            {
                await Task.Run(band.InitializeProperties);
                var id = await page.PresentationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                band.SafeCleanup();
                Assert.AreEqual(id, await page.PresentationEnded.Task.WaitAsync(TimeSpan.FromSeconds(5)));
                return;
            }

            page.BlockNextGetItems();
            var initialization = Task.Run(band.InitializeProperties);

            Assert.IsTrue(page.WaitForGetItems(), "Dock band initialization did not reach GetItems().");
            band.SafeCleanup();
            page.ReleaseGetItems();

            using var timeoutCts = new CancellationTokenSource();
            var completed = await Task.WhenAny(initialization, Task.Delay(TimeSpan.FromSeconds(5), timeoutCts.Token));
            timeoutCts.Cancel();
            Assert.AreSame(initialization, completed, "Dock band initialization did not finish.");
            await initialization;
            Assert.IsFalse(page.PresentationStarted.Task.IsCompleted);

            var callsAfterInitialization = page.GetItemsCallCount;
            page.TriggerItemsChanged();

            Assert.AreEqual(callsAfterInitialization, page.GetItemsCallCount);
        }
        finally
        {
            page.ReleaseGetItems();
            band.SafeCleanup();
            root.SafeCleanup();
            page.Dispose();
            GC.KeepAlive(context);
        }
    }
}
