// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public partial class TrayPaletteViewModelTests
{
    private sealed class QueuedTaskScheduler : TaskScheduler
    {
        private readonly ConcurrentQueue<Task> _tasks = [];

        protected override IEnumerable<Task> GetScheduledTasks()
        {
            return _tasks.ToArray();
        }

        protected override void QueueTask(Task task)
        {
            _tasks.Enqueue(task);
        }

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued)
        {
            return false;
        }

        public bool TryExecuteNext(TimeSpan timeout)
        {
            return SpinWait.SpinUntil(() => !_tasks.IsEmpty, timeout) &&
                _tasks.TryDequeue(out var task) &&
                TryExecuteTask(task);
        }
    }

    private sealed partial class NestedPage : ListPage
    {
        public override IListItem[] GetItems()
        {
            return [new ListItem(new NoOpCommand { Id = "child", Name = "Child action" })];
        }
    }

    private sealed partial class TestProvider : CommandProvider
    {
        public TestProvider(string id)
        {
            Id = id;
        }

        public ICommandItem Item { get; init; } = new CommandItem(new AnonymousCommand(() => { }) { Id = "command" })
        {
            Title = "Quick action",
        };

        public bool IncludeTopLevelCommand { get; set; }

        public Func<string, ICommandItem?>? Lookup { get; init; }

        public int LookupCount { get; private set; }

        public void RefreshCommands()
        {
            RaiseItemsChanged();
        }

        public override ICommandItem[] TopLevelCommands() => IncludeTopLevelCommand ? [Item] : [];

        public override ICommandItem? GetCommandItem(string id)
        {
            LookupCount++;
            return Lookup is { } lookup ? lookup(id) : id == "command" ? Item : null;
        }
    }

    [TestMethod]
    public async Task ResolvesPinsInOrderAndPreservesProviderContext()
    {
        var first = new TestProvider("first");
        var second = new TestProvider("second");
        var settings = new SettingsModel
        {
            TrayPalette = new() { Commands = [new("second", "command"), new("missing", "command"), new("first", "missing"), new("first", "command")] },
        };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(() => settings);
        service.Setup(s => s.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()))
            .Callback<Func<SettingsModel, SettingsModel>, bool>((update, _) => settings = update(settings));
        using var services = new ServiceCollection()
            .AddSingleton(service.Object)
            .AddSingleton(TaskScheduler.Default)
            .AddSingleton<IContextMenuFactory>(DefaultContextMenuFactory.Instance)
            .BuildServiceProvider();
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([first, second], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        using var model = new TrayPaletteViewModel(service.Object, manager, DefaultContextMenuFactory.Instance);

        await model.RefreshAsync();

        Assert.HasCount(2, model.Items);
        Assert.AreEqual("second", model.Items[0].Pin.ProviderId);
        Assert.AreSame(second.Item, model.Items[0].Item.Model.Unsafe);
        Assert.AreEqual(model.Items[0].Pin, model.Items[0].PageContext.Pin);
        Assert.IsTrue(model.Items[0].Item.PageContext.TryGetTarget(out var context));
        Assert.AreSame(model.Items[0].PageContext, context);
        Assert.AreSame(first.Item, model.Items[1].Item.Model.Unsafe);
        Assert.AreEqual("second", model.Items[0].CreateMessage().Context?.ProviderContext.ProviderId);
        Assert.IsNotNull(model.Items[0].CreateMessage().Context?.ExtensionHost);
        Assert.IsFalse(model.HasLoadError);
        Assert.IsFalse(model.IsEmpty);
        Assert.IsFalse(model.IsLoading);

        var original = model.Items[0];
        var changes = 0;
        model.Items.CollectionChanged += (_, _) => changes++;
        await model.RefreshAsync();
        Assert.AreSame(original, model.Items[0]);
        Assert.AreEqual(0, changes, "Reopening must not reset the grid or recreate its tiles.");

        manager.TopLevelCommands.Clear();
        changes = 0;
        NotifyCollectionChangedAction? action = null;
        model.Items.CollectionChanged += (_, e) => action = e.Action;
        await model.RefreshAsync();
        Assert.AreNotSame(original, model.Items[0], "Provider command changes must invalidate cached tiles.");
        Assert.AreEqual(1, changes, "Replacing the tiles must raise only one collection notification.");
        Assert.AreEqual(NotifyCollectionChangedAction.Reset, action);

        model.Items.Move(1, 0);
        model.SaveOrder();
        Assert.AreEqual("first", settings.TrayPalette.Commands[0].ProviderId);
        Assert.AreEqual("missing", settings.TrayPalette.Commands[1].ProviderId);
        Assert.AreEqual("second", settings.TrayPalette.Commands[3].ProviderId);

        await model.RefreshAsync();
        Assert.AreEqual("first", model.Items[0].Pin.ProviderId);
        settings = settings with { TrayPalette = settings.TrayPalette.Unpin(model.Items[0].Pin) };
        await model.RefreshAsync();
        Assert.HasCount(1, model.Items);
        Assert.AreEqual("second", model.Items[0].Pin.ProviderId);
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public async Task Dock2GoResolvesAndReleasesANestedCommand(bool useTrayPins, bool promoteToTopLevel)
    {
        using var cleanupFinished = new SemaphoreSlim(0);
        var item = new Mock<ICommandItem>();
        item.SetupGet(i => i.Command).Returns(new NoOpCommand { Id = "command", Name = "Tray action" });
        item.SetupRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback<TypedEventHandler<object, IPropChangedEventArgs>>(_ => cleanupFinished.Release());
        var provider = new TestProvider("provider") { Item = item.Object };
        var pin = new PinnedCommandSettings("provider", "command");
        var settings = new SettingsModel { EnableDock2Go = true, UseTrayPinsForDock2Go = useTrayPins }.WithDock2GoPin(pin, pin: true);
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(() => settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();

        var scheduler = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
        using var model = new Dock2GoViewModel(manager, service.Object, DefaultContextMenuFactory.Instance, scheduler);
        var loaded = WaitForFirstDockItemAsync(model);

        await Task.Factory.StartNew(() => model.UpdatePins(settings), CancellationToken.None, TaskCreationOptions.None, scheduler);
        var dockItem = await loaded;
        Assert.AreEqual(pin, dockItem.Dock2GoPin);
        Assert.AreSame(item.Object, dockItem.Model.Unsafe);
        Assert.AreEqual(1, provider.LookupCount);
        var presented = model.Bands[0];
        model.RetainBand(presented);

        if (promoteToTopLevel)
        {
            var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            manager.ProviderCommandsLoaded += (_, _) => refreshed.TrySetResult();
            provider.IncludeTopLevelCommand = true;
            provider.RefreshCommands();
            await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Factory.StartNew(() => Assert.HasCount(1, model.Bands), CancellationToken.None, TaskCreationOptions.None, scheduler);
            Assert.AreEqual(1, provider.LookupCount);
        }
        else
        {
            settings = settings.WithDock2GoPin(pin, pin: false);
            await Task.Factory.StartNew(() => model.UpdatePins(settings), CancellationToken.None, TaskCreationOptions.None, scheduler);
            Assert.IsEmpty(model.Bands);
        }

        Assert.IsFalse(await cleanupFinished.WaitAsync(TimeSpan.FromMilliseconds(200)), "The tile is still in the visual tree.");
        await Task.Factory.StartNew(() => model.ReleaseBand(presented), CancellationToken.None, TaskCreationOptions.None, scheduler);
        Assert.IsTrue(await cleanupFinished.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.IsTrue(await cleanupFinished.WaitAsync(TimeSpan.FromSeconds(5)), "The owned command resolution must also be released.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Dock2GoDraftKeepsItsSaveListAfterTraySharingChanges(bool startWithTrayPins)
    {
        var trayPin = new PinnedCommandSettings("provider", "tray-pin");
        var privatePin = new PinnedCommandSettings("provider", "private-pin");
        var settings = new SettingsModel { TrayPalette = new() { Commands = [trayPin] } }
            .WithDock2GoPin(privatePin, pin: true) with { UseTrayPinsForDock2Go = startWithTrayPins };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(() => settings);
        service.Setup(s => s.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()))
            .Callback<Func<SettingsModel, SettingsModel>, bool>((update, _) => settings = update(settings));
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, []);
        using var model = new Dock2GoViewModel(manager, service.Object, DefaultContextMenuFactory.Instance, TaskScheduler.Default);

        model.UpdatePins(settings);
        model.BeginEditing();
        model.SetDraftPin(startWithTrayPins ? trayPin : privatePin, pin: false);
        settings = settings with { UseTrayPinsForDock2Go = !startWithTrayPins };
        model.UpdatePins(settings);

        Assert.IsTrue(model.IsEditing);
        Assert.AreEqual(startWithTrayPins, model.IsEditingTrayPins);
        Assert.IsEmpty(model.DisplayedPins);

        model.EndEditing(save: true);

        Assert.IsFalse(model.IsEditing);
        Assert.HasCount(1, model.DisplayedPins);
        Assert.IsFalse(settings.IsDock2GoPinned(startWithTrayPins ? trayPin : privatePin));
        Assert.IsTrue(settings.IsDock2GoPinned(startWithTrayPins ? privatePin : trayPin));
        var originalList = settings with { UseTrayPinsForDock2Go = startWithTrayPins };
        Assert.IsEmpty(originalList.GetActiveDock2GoPins());
    }

    [TestMethod]
    public async Task Dock2GoResolvesALateProviderWithoutShadowingTheDesktopBand()
    {
        var timeout = TimeSpan.FromSeconds(5);
        var provider = new TestProvider("private");
        var desktop = new TestProvider("desktop");
        var pin = new PinnedCommandSettings(provider.Id, "command");
        var settings = new SettingsModel
        {
            EnableDock2Go = true,
            DockSettings = new() { StartBands = [new() { ProviderId = desktop.Id, CommandId = pin.CommandId }] },
        }.WithDock2GoPin(pin, pin: true);
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider, desktop], TaskScheduler.Default)]);
        var scheduler = new QueuedTaskScheduler();
        using var model = new Dock2GoViewModel(manager, service.Object, DefaultContextMenuFactory.Instance, scheduler);
        model.UpdatePins(settings);
        Assert.IsEmpty(model.Bands);

        await manager.LoadBuiltInProvidersAsync();
        await manager.LoadExternalProvidersAsync();
        while (model.Bands.Count == 0)
        {
            Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        }

        Assert.AreEqual(desktop.Id, manager.LookupDockBand(pin.CommandId)?.CommandProviderId);
        Assert.IsNull(manager.LookupDockBand(provider.Id, pin.CommandId));
        Assert.AreEqual(pin, model.Bands[0].Dock2GoPin);
        Assert.AreEqual(1, provider.LookupCount);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task Dock2GoNestedPagePresentationIsIndependentOfDesktopPins(bool useTrayPins, bool onDesktop)
    {
        var page = new NestedPage { Id = "command", Name = "Page" };
        var provider = new TestProvider("provider") { Item = new CommandItem(page) };
        var pin = new PinnedCommandSettings(provider.Id, page.Id);
        var settings = new SettingsModel
        {
            EnableDock2Go = true,
            UseTrayPinsForDock2Go = useTrayPins,
            DockSettings = new() { StartBands = onDesktop ? [new() { ProviderId = provider.Id, CommandId = page.Id }] : [] },
        }.WithDock2GoPin(pin, pin: true);
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        await manager.LoadExternalProvidersAsync();
        Assert.AreEqual(onDesktop, manager.LookupDockBand(provider.Id, page.Id) is not null);
        var scheduler = new QueuedTaskScheduler();
        using var model = new Dock2GoViewModel(manager, service.Object, DefaultContextMenuFactory.Instance, scheduler);
        var loaded = WaitForFirstDockItemAsync(model);

        model.UpdatePins(settings);
        if (!onDesktop)
        {
            Assert.IsTrue(scheduler.TryExecuteNext(TimeSpan.FromSeconds(5)));
        }

        var displayed = await loaded;
        Assert.AreEqual(useTrayPins ? page.Id : "child", displayed.Command.Model.Unsafe?.Id);
    }

    private static Task<DockItemViewModel> WaitForFirstDockItemAsync(Dock2GoViewModel model)
    {
        var loaded = new TaskCompletionSource<DockItemViewModel>(TaskCreationOptions.RunContinuationsAsynchronously);
        model.Bands.CollectionChanged += (_, e) =>
        {
            if (e.NewItems?[0] is DockBandViewModel band)
            {
                band.Items.CollectionChanged += (_, items) =>
                {
                    if (items.NewItems?[0] is DockItemViewModel command)
                    {
                        loaded.TrySetResult(command);
                    }
                };
            }
        };

        return loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [TestMethod]
    public async Task Dock2GoOnlyRefreshesNestedPinsOfTheChangedProvider()
    {
        var timeout = TimeSpan.FromSeconds(5);
        ICommandItem? current = new CommandItem(new NoOpCommand { Id = "command", Name = "First" });
        var provider = new TestProvider("provider") { Lookup = _ => current };
        var other = new TestProvider("other");
        var settings = new SettingsModel
        {
            EnableDock2Go = true,
            UseTrayPinsForDock2Go = true,
            TrayPalette = new() { Commands = [new("provider", "command"), new("other", "command")] },
        };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider, other], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        await manager.LoadExternalProvidersAsync();
        var scheduler = new QueuedTaskScheduler();
        using var model = new Dock2GoViewModel(manager, service.Object, DefaultContextMenuFactory.Instance, scheduler);
        model.UpdatePins(settings);
        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.HasCount(2, model.Bands);
        var first = model.Bands[0];
        var unaffected = model.Bands[1];

        current = new CommandItem(new NoOpCommand { Id = "command", Name = "Updated" });
        provider.RefreshCommands();
        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.HasCount(2, model.Bands);
        Assert.AreSame(first, model.Bands[0], "Keep the old band until the replacement lookup completes.");
        Assert.AreEqual(0, model.PendingPinCount);
        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.HasCount(2, model.Bands);
        Assert.AreNotSame(first, model.Bands[0]);
        Assert.AreSame(unaffected, model.Bands[1]);

        current = null;
        provider.RefreshCommands();
        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.HasCount(2, model.Bands);
        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.HasCount(1, model.Bands);
        Assert.AreSame(unaffected, model.Bands[0]);
        Assert.AreEqual(3, provider.LookupCount);
        Assert.AreEqual(1, other.LookupCount);
    }

    [TestMethod]
    public async Task Dock2GoRetriesALookupThatMissesAfterLoadingFinished()
    {
        var timeout = TimeSpan.FromSeconds(5);
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var provider = new TestProvider("provider")
        {
            Lookup = id =>
            {
                if (!started.IsSet)
                {
                    started.Set();
                    release.Wait(timeout);
                    return null;
                }

                return new CommandItem(new NoOpCommand { Id = id, Name = "Available" });
            },
        };
        var settings = new SettingsModel { EnableDock2Go = true }.WithDock2GoPin(new("provider", "command"), pin: true);
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        var scheduler = new QueuedTaskScheduler();
        using var model = new Dock2GoViewModel(manager, service.Object, DefaultContextMenuFactory.Instance, scheduler);
        model.UpdatePins(settings);
        try
        {
            Assert.IsTrue(started.Wait(timeout));
            await manager.LoadExternalProvidersAsync();
            Assert.IsTrue(scheduler.TryExecuteNext(timeout));
            Assert.AreEqual(1, provider.LookupCount);
        }
        finally
        {
            release.Set();
        }

        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.AreEqual(2, provider.LookupCount);
        Assert.HasCount(1, model.Bands);
    }

    [TestMethod]
    public async Task Dock2GoRetriesMissingTrayPinsWhenLoadingFinishes()
    {
        var timeout = TimeSpan.FromSeconds(5);
        var provider = new TestProvider("provider") { Lookup = _ => null };
        var settings = new SettingsModel
        {
            EnableDock2Go = true,
            UseTrayPinsForDock2Go = true,
            TrayPalette = new() { Commands = [new("provider", "missing")] },
        };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();

        var scheduler = new QueuedTaskScheduler();
        using var model = new Dock2GoViewModel(manager, service.Object, DefaultContextMenuFactory.Instance, scheduler);
        model.UpdatePins(settings);
        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.AreEqual(1, provider.LookupCount);

        manager.TopLevelCommands.Clear();
        manager.DockBands.Clear();
        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.IsFalse(scheduler.TryExecuteNext(TimeSpan.FromMilliseconds(500)), "Collection changes must not restart a missing pin lookup.");

        await manager.LoadExternalProvidersAsync();
        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.IsTrue(scheduler.TryExecuteNext(timeout));
        Assert.AreEqual(2, provider.LookupCount);
    }

    [TestMethod]
    public async Task DisabledProviderDoesNotResolvePins()
    {
        var provider = new TestProvider("disabled");
        var settings = new SettingsModel
        {
            TrayPalette = new() { Commands = [new("disabled", "command")] },
        };
        settings = settings with
        {
            ProviderSettings = settings.ProviderSettings.SetItem("disabled", new() { IsEnabled = false }),
        };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(settings);
        using var services = new ServiceCollection()
            .AddSingleton(service.Object)
            .AddSingleton(TaskScheduler.Default)
            .AddSingleton<IContextMenuFactory>(DefaultContextMenuFactory.Instance)
            .BuildServiceProvider();
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        using var model = new TrayPaletteViewModel(service.Object, manager, DefaultContextMenuFactory.Instance);

        await model.RefreshAsync();

        Assert.IsEmpty(model.Items);
        Assert.IsTrue(model.IsEmpty);
        Assert.IsFalse(model.HasLoadError);
        Assert.HasCount(1, settings.TrayPalette.Commands);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ReleasesOwnedResolutionButPreservesBorrowedTopLevelItem(bool includeTopLevelCommand)
    {
        using var cleanupFinished = new SemaphoreSlim(0);
        var item = new Mock<ICommandItem>();
        item.SetupGet(i => i.Command).Returns(new NoOpCommand { Id = "command", Name = "Quick action" });
        item.SetupRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback<TypedEventHandler<object, IPropChangedEventArgs>>(_ => cleanupFinished.Release());
        var provider = new TestProvider("provider") { Item = item.Object, IncludeTopLevelCommand = includeTopLevelCommand };
        var settings = new SettingsModel { TrayPalette = new() { Commands = [new("provider", "command")] } };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        using var model = new TrayPaletteViewModel(service.Object, manager, DefaultContextMenuFactory.Instance);

        await model.RefreshAsync();

        Assert.HasCount(1, model.Items);
        Assert.AreEqual(includeTopLevelCommand ? 0 : 1, provider.LookupCount);
        var trayItem = model.Items[0];
        var topLevel = manager.LookupCommand("provider", "command");
        if (includeTopLevelCommand)
        {
            Assert.IsNotNull(topLevel);
            Assert.AreNotSame(topLevel.ItemViewModel, trayItem.Item);
            Assert.AreNotSame(topLevel.ItemViewModel.Command, trayItem.Item.Command);
        }

        model.Dispose();

        Assert.IsTrue(await cleanupFinished.WaitAsync(TimeSpan.FromSeconds(2)), "The Tray presentation must be cleaned up.");
        if (includeTopLevelCommand)
        {
            item.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
            Assert.AreSame(topLevel, manager.LookupCommand("provider", "command"));
            Assert.AreEqual("Quick action", topLevel!.ItemViewModel.Title);
        }
        else
        {
            Assert.IsTrue(await cleanupFinished.WaitAsync(TimeSpan.FromSeconds(2)), "The owned resolution must also be cleaned up.");
            item.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Exactly(2));
        }
    }

    [TestMethod]
    public async Task ResolvesGeneratedTopLevelIdWithoutProviderLookup()
    {
        var provider = new TestProvider("provider")
        {
            IncludeTopLevelCommand = true,
            Item = new CommandItem(new NoOpCommand { Name = "Generated identity" }),
        };
        var settings = new SettingsModel();
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(() => settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        var command = manager.TopLevelCommands[0];
        settings = settings with { TrayPalette = new() { Commands = [new("provider", command.Id)] } };
        using var model = new TrayPaletteViewModel(service.Object, manager, DefaultContextMenuFactory.Instance);

        await model.RefreshAsync();

        Assert.HasCount(1, model.Items);
        Assert.AreEqual(command.Id, model.Items[0].Pin.CommandId);
        Assert.AreEqual(0, provider.LookupCount);
        Assert.IsFalse(model.HasLoadError);
    }

    [TestMethod]
    public async Task RejectsMismatchedProviderResult()
    {
        var provider = new TestProvider("provider")
        {
            Item = new CommandItem(new NoOpCommand { Id = "different-command", Name = "Wrong command" }),
        };
        var settings = new SettingsModel { TrayPalette = new() { Commands = [new("provider", "command")] } };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        using var model = new TrayPaletteViewModel(service.Object, manager, DefaultContextMenuFactory.Instance);

        await model.RefreshAsync();

        Assert.IsEmpty(model.Items);
        Assert.AreEqual(1, provider.LookupCount);
        Assert.HasCount(1, settings.TrayPalette.Commands);
    }

    [TestMethod]
    public async Task DisablingLoadedProviderInvalidatesCachedTiles()
    {
        var provider = new TestProvider("provider");
        var settings = new SettingsModel { TrayPalette = new() { Commands = [new("provider", "command")] } };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(() => settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        using var model = new TrayPaletteViewModel(service.Object, manager, DefaultContextMenuFactory.Instance);
        await model.RefreshAsync();
        Assert.HasCount(1, model.Items);

        settings = settings with
        {
            ProviderSettings = settings.ProviderSettings.SetItem("provider", new() { IsEnabled = false }),
        };
        await model.RefreshAsync();

        Assert.IsEmpty(model.Items);
        Assert.AreEqual(1, provider.LookupCount, "A disabled provider must not be queried again.");
        Assert.IsFalse(model.HasLoadError);
    }

    [TestMethod]
    public async Task ReplacesItemsWithOneResetAndStandardPropertyNotifications()
    {
        var provider = new TestProvider("provider");
        var settings = new SettingsModel { TrayPalette = new() { Commands = [new("provider", "command")] } };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(() => settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        using var model = new TrayPaletteViewModel(service.Object, manager, DefaultContextMenuFactory.Instance);
        var resets = 0;
        var countChanges = 0;
        var indexerChanges = 0;
        ((INotifyPropertyChanged)model.Items).PropertyChanged += (_, e) =>
        {
            countChanges += e.PropertyName == "Count" ? 1 : 0;
            indexerChanges += e.PropertyName == "Item[]" ? 1 : 0;
        };
        model.Items.CollectionChanged += (_, e) =>
        {
            Assert.AreEqual(NotifyCollectionChangedAction.Reset, e.Action);
            resets++;
            Assert.AreEqual(settings.TrayPalette.Commands.Count, model.Items.Count);
        };

        await model.RefreshAsync();
        settings = settings with { TrayPalette = new() { Commands = [] } };
        await model.RefreshAsync();

        Assert.AreEqual(2, resets);
        Assert.AreEqual(2, countChanges);
        Assert.AreEqual(2, indexerChanges);
        Assert.IsTrue(model.IsEmpty);
    }

    [TestMethod]
    public async Task RefreshDoesNotWaitForExtensionCleanup()
    {
        using var releaseCleanup = new ManualResetEventSlim();
        var cleanupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var item = new Mock<ICommandItem>();
        item.SetupGet(i => i.Command).Returns(new NoOpCommand { Id = "command", Name = "Quick action" });
        item.SetupRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback<TypedEventHandler<object, IPropChangedEventArgs>>(_ =>
            {
                cleanupStarted.TrySetResult();
                releaseCleanup.Wait(TimeSpan.FromSeconds(10));
                cleanupFinished.TrySetResult();
            });
        var provider = new TestProvider("provider") { Item = item.Object, IncludeTopLevelCommand = true };
        var settings = new SettingsModel { TrayPalette = new() { Commands = [new("provider", "command")] } };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(() => settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([provider], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        using var model = new TrayPaletteViewModel(service.Object, manager, DefaultContextMenuFactory.Instance);
        await model.RefreshAsync();
        var trayItem = model.Items[0];

        try
        {
            settings = settings with { TrayPalette = new() { Commands = [] } };
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await cleanupStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.IsFalse(cleanupFinished.Task.IsCompleted, "Extension cleanup must still be blocked.");
            Assert.IsFalse(model.IsLoading, "The grid must finish refreshing without waiting for an extension RPC.");
            Assert.IsEmpty(model.Items);
            trayItem.Dispose();
        }
        finally
        {
            releaseCleanup.Set();
            await cleanupFinished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }

        item.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SlowExtensionDoesNotBlockOtherPinsAndLateItemsAreCleanedUp(bool includeTopLevelCommand)
    {
        using var releaseLoad = new ManualResetEventSlim();
        using var cleanupFinished = new SemaphoreSlim(0);
        var loadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockTitle = false;
        var item = new Mock<ICommandItem>();
        item.SetupGet(i => i.Command).Returns(new NoOpCommand { Id = "command", Name = "Slow action" });
        item.SetupGet(i => i.Title).Returns(() =>
        {
            if (Volatile.Read(ref blockTitle))
            {
                loadStarted.TrySetResult();
                releaseLoad.Wait(TimeSpan.FromSeconds(10));
            }

            return "Slow action";
        });
        item.SetupRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback<TypedEventHandler<object, IPropChangedEventArgs>>(_ => cleanupFinished.Release());
        var slow = new TestProvider("slow")
        {
            Item = item.Object,
            IncludeTopLevelCommand = includeTopLevelCommand,
            Lookup = _ =>
            {
                loadStarted.TrySetResult();
                releaseLoad.Wait(TimeSpan.FromSeconds(10));
                return item.Object;
            },
        };
        var healthy = new TestProvider("healthy");
        var settings = new SettingsModel { TrayPalette = new() { Commands = [new("slow", "command"), new("healthy", "command")] } };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([slow, healthy], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        using var model = new TrayPaletteViewModel(service.Object, manager, DefaultContextMenuFactory.Instance);
        Volatile.Write(ref blockTitle, includeTopLevelCommand);

        try
        {
            var refresh = model.RefreshAsync(TimeSpan.FromMilliseconds(250));
            await loadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await refresh.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.HasCount(1, model.Items);
            Assert.AreEqual("healthy", model.Items[0].Pin.ProviderId);
            Assert.IsTrue(model.HasLoadError);
            Assert.IsFalse(model.IsLoading);
            Assert.HasCount(2, settings.TrayPalette.Commands, "A timeout must not remove the saved pin.");
        }
        finally
        {
            releaseLoad.Set();
            Assert.IsTrue(await cleanupFinished.WaitAsync(TimeSpan.FromSeconds(5)), "A late result must release its extension subscriptions.");
        }

        item.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
    }

    [TestMethod]
    public async Task OlderRefreshCannotReplaceNewerItems()
    {
        using var releaseLoad = new ManualResetEventSlim();
        var loadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new TestProvider("slow")
        {
            Lookup = _ =>
            {
                loadStarted.TrySetResult();
                releaseLoad.Wait(TimeSpan.FromSeconds(10));
                return new CommandItem(new NoOpCommand { Id = "command", Name = "Old action" });
            },
        };
        var healthy = new TestProvider("healthy");
        var settings = new SettingsModel { TrayPalette = new() { Commands = [new("slow", "command")] } };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(() => settings);
        using var services = CreateServices(service.Object);
        using var manager = new TopLevelCommandManager(services, [new BuiltInExtensionService([slow, healthy], TaskScheduler.Default)]);
        await manager.LoadBuiltInProvidersAsync();
        using var model = new TrayPaletteViewModel(service.Object, manager, DefaultContextMenuFactory.Instance);
        var olderRefresh = model.RefreshAsync();
        try
        {
            await loadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            settings = settings with { TrayPalette = new() { Commands = [new("healthy", "command")] } };
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5));
            var currentItem = model.Items[0];
            releaseLoad.Set();
            await olderRefresh.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.HasCount(1, model.Items);
            Assert.AreSame(currentItem, model.Items[0]);
            Assert.AreEqual("healthy", model.Items[0].Pin.ProviderId);
            Assert.IsFalse(model.IsLoading);
        }
        finally
        {
            releaseLoad.Set();
            await olderRefresh.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static ServiceProvider CreateServices(ISettingsService settingsService) => new ServiceCollection()
        .AddSingleton(settingsService)
        .AddSingleton(TaskScheduler.Default)
        .AddSingleton<IContextMenuFactory>(DefaultContextMenuFactory.Instance)
        .BuildServiceProvider();
}
