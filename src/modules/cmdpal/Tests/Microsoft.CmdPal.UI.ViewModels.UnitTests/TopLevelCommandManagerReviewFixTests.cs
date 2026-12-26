// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

public partial class TopLevelCommandManagerTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task LoadExternalProvidersAsync_FailsDuringDisposal_LogsOnlyNonCancellation(bool canceled)
    {
        using var services = CreateServices();
        using var output = new StringWriter();
        using var listener = new TextWriterTraceListener(output);
        var release = new TaskCompletionSource<IEnumerable<CommandProviderWrapper>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new Mock<IExtensionService>();
        service.Setup(s => s.LoadProvidersAsync(It.IsAny<CancellationToken>())).Returns(release.Task);
        using var manager = new TopLevelCommandManager(services, [service.Object]);
        Exception failure = canceled
            ? new OperationCanceledException(new CancellationToken(canceled: true))
            : new InvalidOperationException("Startup service failed after cancellation.");
        Trace.Listeners.Add(listener);
        try
        {
            var load = manager.LoadExternalProvidersAsync();
            var disposal = manager.DisposeAsync().AsTask();
            Assert.IsFalse(disposal.IsCompleted);
            release.SetException(failure);
            var exception = await Assert.ThrowsAsync<Exception>(() => load.WaitAsync(LoadingTimeout));
            Assert.AreSame(failure, exception);
            Assert.AreEqual(canceled, load.IsCanceled);
            Assert.AreEqual(!canceled, load.IsFaulted);
            await disposal.WaitAsync(LoadingTimeout);
            Assert.IsFalse(manager.IsLoading);

            var log = output.ToString();
            Assert.AreEqual(!canceled, log.Contains("Failed to load external command providers", StringComparison.Ordinal));
            if (!canceled)
            {
                StringAssert.Contains(log, failure.Message);
            }
        }
        finally
        {
            Trace.Listeners.Remove(listener);
            release.TrySetResult([]);
            await manager.DisposeAsync().AsTask().WaitAsync(LoadingTimeout);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ReloadAllCommandsAsync_ThrowingLoadingObserver_PreservesAcceptedRunOutcome(bool fails)
    {
        using var services = CreateServices();
        using var output = new StringWriter();
        using var listener = new TextWriterTraceListener(output);
        var started = LoadingSignal();
        var release = LoadingSignal();
        var service = new Mock<IExtensionService>();
        service.Setup(s => s.LoadProvidersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<CommandProviderWrapper>());
        service.Setup(s => s.SignalStopAsync()).Returns(() =>
        {
            started.TrySetResult();
            return release.Task;
        });
        using var manager = new TopLevelCommandManager(services, [service.Object]);
        await manager.LoadExternalProvidersAsync();
        manager.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(manager.IsLoading))
            {
                throw new InvalidOperationException("Loading observer failed.");
            }
        };
        Trace.Listeners.Add(listener);
        try
        {
            var request = manager.ReloadAllCommandsAsync();
            await started.Task.WaitAsync(LoadingTimeout);
            Assert.IsFalse(request.IsCompleted, "The accepted run must determine the request's completion.");
            if (fails)
            {
                var failure = new InvalidOperationException("Reload failed.");
                release.SetException(failure);
                var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => request.WaitAsync(LoadingTimeout));
                Assert.AreSame(failure, exception);
            }
            else
            {
                release.SetResult();
                await request.WaitAsync(LoadingTimeout);
            }

            await manager.DisposeAsync().AsTask().WaitAsync(LoadingTimeout);
            Assert.IsFalse(manager.IsLoading);
            StringAssert.Contains(output.ToString(), "Failed to notify the command loading state");
        }
        finally
        {
            Trace.Listeners.Remove(listener);
            release.TrySetResult();
            await manager.DisposeAsync().AsTask().WaitAsync(LoadingTimeout);
        }
    }

    [TestMethod]
    public async Task ItemsChanged_OlderRefreshFinishesLast_KeepsNewerCommandsAndMetadata()
    {
        using var services = CreateServices();
        var provider = new LoadingTestCommandProvider();
        var cache = new Mock<ICommandProviderCache>();
        var wrapper = CreateExtensionWrapper(provider.Id, provider, cache.Object);
        await using var manager = new TopLevelCommandManager(services, [CreateExtensionService(wrapper).Object]);
        await manager.LoadExternalProvidersAsync();

        var initializing = LoadingSignal();
        var published = LoadingSignal();
        var cleaned = LoadingSignal();
        var overwritten = LoadingSignal();
        using var release = new ManualResetEventSlim();
        var old = new Mock<ICommandItem>();
        old.SetupGet(i => i.Command).Returns(new NoOpCommand { Id = "old" });
        old.SetupAdd(i => i.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() =>
            {
                // Both the metadata and the provider's item arrays have been read by this point.
                initializing.TrySetResult();
                release.Wait(LoadingTimeout);
            });
        old.SetupRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>())
            .Callback(() => cleaned.TrySetResult());
        manager.DockBands.CollectionChanged += (_, _) => published.TrySetResult();
        try
        {
            provider.Commands = [old.Object];
            provider.Bands = [new CommandItem(new NoOpCommand { Id = "old-band" })];
            provider.NotifyChanged("Old");
            await initializing.Task.WaitAsync(LoadingTimeout);

            provider.Commands = [new CommandItem(new NoOpCommand { Id = "new" })];
            provider.Bands = [new CommandItem(new NoOpCommand { Id = "new-band" })];
            provider.NotifyChanged("New");
            await published.Task.WaitAsync(LoadingTimeout);
            var current = manager.TopLevelCommands.Single();
            var band = manager.DockBands.Single();
            Assert.AreEqual("new", current.Id);
            Assert.AreEqual("new-band", band.Id);
            manager.TopLevelCommands.CollectionChanged += (_, _) => overwritten.TrySetResult();

            release.Set();
            await Task.WhenAny(cleaned.Task, overwritten.Task).WaitAsync(LoadingTimeout);
            Assert.IsFalse(overwritten.Task.IsCompleted, "The older refresh replaced the current command.");
            Assert.AreSame(current, manager.TopLevelCommands.Single());
            Assert.AreSame(current, wrapper.TopLevelItems.Single());
            Assert.AreSame(band, manager.DockBands.Single());
            Assert.AreSame(band, wrapper.DockBandItems.Single());
            Assert.AreEqual("New", wrapper.DisplayName);
            Assert.AreEqual("New", services.GetRequiredService<ISettingsService>().Settings.ProviderSettings[provider.Id].ProviderDisplayName);
            cache.Verify(c => c.Memorize(provider.Id, new CommandProviderCacheItem("New")), Times.Once);
            cache.Verify(c => c.Memorize(provider.Id, new CommandProviderCacheItem("Old")), Times.Never);
            old.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        }
        finally
        {
            release.Set();
            manager.Receive(new ProviderEnabledStateChangedMessage(provider.Id, false));
        }
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public async Task LoadTopLevelCommands_EnumerationFails_ConnectsWithoutAddingFallbackDefaults(bool previouslyLoaded, bool builtIn)
    {
        using var services = CreateServices();
        var settings = services.GetRequiredService<ISettingsService>();
        var provider = new LoadingTestCommandProvider();
        var cache = new Mock<ICommandProviderCache>();
        cache.Setup(c => c.Recall(provider.Id)).Returns(new CommandProviderCacheItem("Cached name"));
        var wrapper = builtIn
            ? new CommandProviderWrapper(provider, TaskScheduler.Default)
            : CreateExtensionWrapper(provider.Id, provider, cache.Object);
        if (previouslyLoaded)
        {
            provider.Fallbacks = [new FallbackCommandItem(new NoOpCommand(), "Previous", "previous")];
            var previous = await wrapper.LoadTopLevelCommands(services);
            previous.Single().Cleanup();
            settings.UpdateSettings(s => s with { ProviderSettings = s.ProviderSettings.Remove(provider.Id) }, hotReload: false);
        }

        provider.OnLoad = () => throw new InvalidOperationException("Command enumeration failed.");
        await wrapper.LoadTopLevelCommands(services);

        Assert.IsTrue(wrapper.IsActive);
        Assert.IsTrue(settings.Settings.ProviderSettings.TryGetValue(provider.Id, out var connected));
        Assert.AreEqual(builtIn ? provider.DisplayName : "Cached name", connected.ProviderDisplayName);
        Assert.IsTrue(connected.IsEnabled);
        Assert.IsEmpty(connected.FallbackCommands);
    }

    [TestMethod]
    public async Task LoadExternalProvidersAsync_InitialLoadSupersededByEnable_DiscardsInitialCommands()
    {
        using var services = CreateServices();
        var provider = new LoadingTestCommandProvider();
        var wrapper = new CommandProviderWrapper(provider, TaskScheduler.Default);
        await using var manager = new TopLevelCommandManager(services, [CreateExtensionService(wrapper).Object]);
        var entered = LoadingSignal();
        var published = LoadingSignal();
        using var release = new ManualResetEventSlim();
        var initial = new Mock<ICommandItem>();
        initial.SetupGet(i => i.Command).Returns(new NoOpCommand { Id = "initial" });
        provider.OnLoad = () =>
        {
            entered.TrySetResult();
            release.Wait(LoadingTimeout);
            provider.Commands = [initial.Object];
        };
        manager.TopLevelCommands.CollectionChanged += (_, _) => published.TrySetResult();
        var startup = manager.LoadExternalProvidersAsync();
        try
        {
            await entered.Task.WaitAsync(LoadingTimeout);
            provider.OnLoad = null;
            provider.Commands = [new CommandItem(new NoOpCommand { Id = "enabled" })];
            manager.Receive(new ProviderEnabledStateChangedMessage(provider.Id, true));
            await published.Task.WaitAsync(LoadingTimeout);

            release.Set();
            await startup.WaitAsync(LoadingTimeout);
            await manager.WaitForCurrentLoadAsync().WaitAsync(LoadingTimeout);
            Assert.AreEqual("enabled", manager.TopLevelCommands.Single().Id);
            Assert.AreSame(manager.TopLevelCommands.Single(), wrapper.TopLevelItems.Single());
            initial.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
        }
        finally
        {
            release.Set();
            manager.Receive(new ProviderEnabledStateChangedMessage(provider.Id, false));
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task LoadExternalProvidersAsync_RefreshWhileWaitingForPeer_PublishesOnlyLastAvailableItems(bool refreshFails)
    {
        using var services = CreateServices();
        using var releasePeer = new ManualResetEventSlim();
        var peer = new LoadingTestCommandProvider { OnLoad = () => releasePeer.Wait(LoadingTimeout) };
        var initial = new Mock<ICommandItem>();
        initial.SetupGet(i => i.Command).Returns(new NoOpCommand { Id = "initial" });
        var provider = new LoadingTestCommandProvider
        {
            Commands = [initial.Object],
            Bands = [new CommandItem(new NoOpCommand { Id = "initial-band" })],
        };
        var wrapper = CreateExtensionWrapper("ready", provider, Mock.Of<ICommandProviderCache>());
        var ready = LoadingSignal();

        // The manager reads the package name for the load summary after hooking CommandsChanged.
        Mock.Get(wrapper.Extension!).SetupGet(e => e.PackageFullName).Returns(() =>
        {
            ready.TrySetResult();
            return "ready";
        });
        var service = new Mock<IExtensionService>();
        service.Setup(s => s.LoadProvidersAsync(It.IsAny<CancellationToken>())).ReturnsAsync([wrapper, new CommandProviderWrapper(peer, TaskScheduler.Default)]);
        await using var manager = new TopLevelCommandManager(services, [service.Object]);
        var published = LoadingSignal();
        manager.DockBands.CollectionChanged += (_, _) => published.TrySetResult();
        var startup = manager.LoadExternalProvidersAsync();
        try
        {
            await ready.Task.WaitAsync(LoadingTimeout);
            if (refreshFails)
            {
                provider.OnLoad = () => throw new InvalidOperationException("Command enumeration failed.");
                await wrapper.LoadTopLevelCommands(services).WaitAsync(LoadingTimeout);
            }
            else
            {
                provider.Commands = [new CommandItem(new NoOpCommand { Id = "current" })];
                provider.Bands = [new CommandItem(new NoOpCommand { Id = "current-band" })];
                provider.NotifyChanged("Updated");
                await published.Task.WaitAsync(LoadingTimeout);
            }

            Assert.IsFalse(startup.IsCompleted);
            releasePeer.Set();
            await startup.WaitAsync(LoadingTimeout);

            Assert.AreEqual(refreshFails ? "initial" : "current", manager.TopLevelCommands.Single().Id);
            Assert.AreEqual(refreshFails ? "initial-band" : "current-band", manager.DockBands.Single().Id);
            initial.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), refreshFails ? Times.Never() : Times.Once());
        }
        finally
        {
            releasePeer.Set();
            manager.Receive(new ProviderEnabledStateChangedMessage(wrapper.ProviderId, false));
        }
    }

    [TestMethod]
    public async Task LoadTopLevelCommands_RepeatedLoads_ReturnsOnlyEachLoadsCreatedViewModels()
    {
        using var services = CreateServices();
        var firstItem = new Mock<ICommandItem>();
        firstItem.SetupGet(i => i.Command).Returns(new NoOpCommand { Id = "first-command" });
        var nextItem = new Mock<ICommandItem>();
        nextItem.SetupGet(i => i.Command).Returns(new NoOpCommand { Id = "next-command" });
        var provider = new LoadingTestCommandProvider { Commands = [firstItem.Object] };
        var wrapper = new CommandProviderWrapper(provider, TaskScheduler.Default);
        var first = await wrapper.LoadTopLevelCommands(services);
        IReadOnlyList<TopLevelViewModel> next = [];
        try
        {
            provider.Commands = [nextItem.Object];
            next = await wrapper.LoadTopLevelCommands(services);
            Assert.HasCount(1, first);
            Assert.HasCount(1, next);
            Assert.AreEqual("first-command", first[0].Id);
            Assert.AreEqual("next-command", next[0].Id);
            Assert.AreSame(next[0], wrapper.TopLevelItems[0]);
            first[0].Cleanup();
            firstItem.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
            nextItem.VerifyAdd(i => i.PropChanged += It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Once);
            nextItem.VerifyRemove(i => i.PropChanged -= It.IsAny<TypedEventHandler<object, IPropChangedEventArgs>>(), Times.Never);
        }
        finally
        {
            foreach (var command in first)
            {
                command.Cleanup();
            }

            foreach (var command in next)
            {
                command.Cleanup();
            }
        }
    }
}
