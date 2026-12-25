// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Properties;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
[DoNotParallelize]
public sealed class SettingsExtensionsViewModelTests
{
    [TestMethod]
    public async Task Dispose_DetachesCommandManagerAndReloadFinishedMessage()
    {
        var settingsService = CreateSettingsService().Object;
        var scheduler = new QueuedTaskScheduler();
        var (serviceProvider, manager, extensionService) = await CreateCommandManagerAsync(
            settingsService,
            CreateBuiltinWrapper("ext.one", "Calculator"));
        using var _1 = serviceProvider;
        using var _2 = manager;

        var viewModel = new SettingsExtensionsViewModel(manager, settingsService, scheduler);
        viewModel.ReloadExtensionsCommand.Execute(null);
        Assert.IsTrue(viewModel.ShowManualReloadOverlay);

        var changedProperties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        viewModel.Dispose();
        viewModel.Dispose();

        extensionService
            .Setup(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([CreateBuiltinWrapper("ext.two", "Clipboard")]);
        await manager.LoadExternalProvidersAsync();
        WeakReferenceMessenger.Default.Send(new ReloadFinishedMessage());

        Assert.AreEqual(0, scheduler.PendingCount);
        scheduler.ExecuteAllAvailable();

        Assert.AreEqual(0, viewModel.FilteredProviders.Count);
        Assert.IsTrue(viewModel.ShowManualReloadOverlay);
        Assert.AreEqual(0, changedProperties.Count);
    }

    [TestMethod]
    public void Dispose_BeforeQueuedReloadFinishedMessageExecutes_NoOps()
    {
        var settingsService = CreateSettingsService().Object;
        var scheduler = new QueuedTaskScheduler();
        using var serviceProvider = new ServiceCollection()
            .AddSingleton(TaskScheduler.Default)
            .AddSingleton(settingsService)
            .BuildServiceProvider();
        using var manager = new TopLevelCommandManager(serviceProvider, []);
        using var viewModel = new SettingsExtensionsViewModel(manager, settingsService, scheduler);

        viewModel.ReloadExtensionsCommand.Execute(null);
        Assert.IsTrue(viewModel.ShowManualReloadOverlay);

        WeakReferenceMessenger.Default.Send(new ReloadFinishedMessage());
        Assert.AreEqual(1, scheduler.PendingCount);

        var overlayChanged = false;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsExtensionsViewModel.ShowManualReloadOverlay))
            {
                overlayChanged = true;
            }
        };

        viewModel.Dispose();
        scheduler.ExecuteAllAvailable();

        Assert.IsTrue(viewModel.ShowManualReloadOverlay);
        Assert.IsFalse(overlayChanged);
    }

    [TestMethod]
    public async Task CommandManagerPropertyChanged_UpdatesFilteredProvidersViaScheduler()
    {
        var settingsService = CreateSettingsService().Object;
        var scheduler = new QueuedTaskScheduler();
        var (serviceProvider, manager, extensionService) = await CreateCommandManagerAsync(
            settingsService,
            CreateBuiltinWrapper("ext.one", "Alpha"));
        using var _1 = serviceProvider;
        using var _2 = manager;

        using var viewModel = new SettingsExtensionsViewModel(manager, settingsService, scheduler);
        Assert.AreEqual(1, viewModel.FilteredProviders.Count);
        AssertCounterContains(viewModel.ItemCounterText, 1);

        extensionService
            .Setup(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                CreateBuiltinWrapper("ext.one", "Alpha"),
                CreateBuiltinWrapper("ext.two", "Beta"),
            ]);
        await manager.LoadExternalProvidersAsync();

        Assert.IsTrue(scheduler.PendingCount > 0);
        scheduler.ExecuteAllAvailable();

        Assert.AreEqual(2, viewModel.FilteredProviders.Count);
        CollectionAssert.AreEqual(
            new[] { "ext.one", "ext.two" },
            viewModel.FilteredProviders.Select(p => p.ProviderId).ToArray());
        AssertCounterContains(viewModel.ItemCounterText, 2);
    }

    [TestMethod]
    public async Task SearchText_FiltersByDisplayNameAndExtensionNameAndUpdatesStates()
    {
        var settingsService = CreateSettingsService().Object;
        var scheduler = new QueuedTaskScheduler();
        var builtin = CreateBuiltinWrapper("com.microsoft.cmdpal.builtin.calc", "Calculator");
        var extension = CreateExtensionWrapper("lin-ycv.EverythingCmdPal", "Everything", "Everything Search Extension");
        var (serviceProvider, manager, _) = await CreateCommandManagerAsync(settingsService, builtin, extension);
        using var _1 = serviceProvider;
        using var _2 = manager;

        using var viewModel = new SettingsExtensionsViewModel(manager, settingsService, scheduler);

        Assert.AreEqual(2, viewModel.FilteredProviders.Count);
        Assert.IsTrue(viewModel.HasResults);
        Assert.IsFalse(viewModel.ShowNoResultsPanel);
        AssertCounterContains(viewModel.ItemCounterText, 2);
        var installedText = viewModel.ItemCounterText;

        viewModel.SearchText = "calc";
        Assert.AreEqual(1, viewModel.FilteredProviders.Count);
        Assert.AreEqual("Calculator", viewModel.FilteredProviders[0].DisplayName);
        Assert.IsTrue(viewModel.HasResults);
        Assert.IsFalse(viewModel.ShowNoResultsPanel);
        AssertCounterContains(viewModel.ItemCounterText, 1);

        viewModel.SearchText = "search extension";
        Assert.AreEqual(1, viewModel.FilteredProviders.Count);
        Assert.AreEqual("Everything", viewModel.FilteredProviders[0].DisplayName);
        Assert.IsTrue(viewModel.HasResults);
        Assert.IsFalse(viewModel.ShowNoResultsPanel);
        AssertCounterContains(viewModel.ItemCounterText, 1);

        viewModel.SearchText = "nonexistent-provider-query";
        Assert.AreEqual(0, viewModel.FilteredProviders.Count);
        Assert.IsFalse(viewModel.HasResults);
        Assert.IsTrue(viewModel.ShowNoResultsPanel);
        AssertCounterContains(viewModel.ItemCounterText, 0);

        viewModel.SearchText = "   ";
        Assert.AreEqual(2, viewModel.FilteredProviders.Count);
        Assert.IsTrue(viewModel.HasResults);
        Assert.IsFalse(viewModel.ShowNoResultsPanel);
        Assert.AreEqual(installedText, viewModel.ItemCounterText);
    }

    [TestMethod]
    public async Task ToggleIsEnabled_UpdatesDisabledSubtextAndPersistsSetting()
    {
        var settingsService = CreateSettingsService();
        var scheduler = new QueuedTaskScheduler();
        var (serviceProvider, manager, _) = await CreateCommandManagerAsync(
            settingsService.Object,
            CreateBuiltinWrapper("lin-ycv.EverythingCmdPal", "Everything"));
        using var _1 = serviceProvider;
        using var _2 = manager;

        using var viewModel = new SettingsExtensionsViewModel(manager, settingsService.Object, scheduler);
        var provider = viewModel.FilteredProviders[0];

        Assert.IsTrue(provider.IsEnabled);
        provider.IsEnabled = false;

        Assert.IsFalse(provider.IsEnabled);
        Assert.IsFalse(settingsService.Object.Settings.ProviderSettings["lin-ycv.EverythingCmdPal"].IsEnabled);
        Assert.IsTrue(provider.ExtensionSubtext.Contains(Resources.builtin_disabled_extension, StringComparison.OrdinalIgnoreCase));

        provider.IsEnabled = true;
        Assert.IsTrue(provider.IsEnabled);
        Assert.IsTrue(settingsService.Object.Settings.ProviderSettings["lin-ycv.EverythingCmdPal"].IsEnabled);
    }

    private static async Task<(ServiceProvider ServiceProvider, TopLevelCommandManager Manager, Mock<IExtensionService> ExtensionService)> CreateCommandManagerAsync(
        ISettingsService settingsService,
        params CommandProviderWrapper[] wrappers)
    {
        var extensionService = new Mock<IExtensionService>();
        extensionService
            .Setup(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(wrappers);

        var serviceProvider = new ServiceCollection()
            .AddSingleton(TaskScheduler.Default)
            .AddSingleton(settingsService)
            .BuildServiceProvider();
        var manager = new TopLevelCommandManager(serviceProvider, [extensionService.Object]);
        await manager.LoadExternalProvidersAsync();
        return (serviceProvider, manager, extensionService);
    }

    private static CommandProviderWrapper CreateBuiltinWrapper(string id, string displayName)
    {
        var commandProvider = new TestCommandProvider(id, displayName);
        return new CommandProviderWrapper(commandProvider, TaskScheduler.Default);
    }

    private static CommandProviderWrapper CreateExtensionWrapper(string uniqueId, string displayName, string extensionDisplayName)
    {
        var commandProvider = new TestCommandProvider(uniqueId, displayName);
        var extensionObject = new Mock<IExtension>();
        extensionObject.Setup(e => e.GetProvider(ProviderType.Commands)).Returns(commandProvider);

        var extensionWrapper = new Mock<IExtensionWrapper>();
        extensionWrapper.SetupGet(w => w.ExtensionUniqueId).Returns(uniqueId);
        extensionWrapper.SetupGet(w => w.ExtensionDisplayName).Returns(extensionDisplayName);
        extensionWrapper.SetupGet(w => w.PackageFamilyName).Returns($"{uniqueId}_family");
        extensionWrapper.Setup(w => w.IsRunning()).Returns(true);
        extensionWrapper.Setup(w => w.GetExtensionObject()).Returns(extensionObject.Object);

        var cache = new Mock<ICommandProviderCache>();
        var wrapper = new CommandProviderWrapper(extensionWrapper.Object, TaskScheduler.Default, cache.Object);
        typeof(CommandProviderWrapper).GetProperty(nameof(CommandProviderWrapper.DisplayName))!.SetValue(wrapper, displayName);
        return wrapper;
    }

    private static Mock<ISettingsService> CreateSettingsService()
    {
        var settings = new SettingsModel();
        var service = new Mock<ISettingsService>();
        service.SetupGet(sender => sender.Settings).Returns(() => settings);
        service.Setup(sender => sender.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()))
            .Callback<Func<SettingsModel, SettingsModel>, bool>((transform, hotReload) =>
            {
                settings = transform(settings);
                if (hotReload)
                {
                    service.Raise(sender => sender.SettingsChanged += null, service.Object, settings);
                }
            });
        return service;
    }

    private static void AssertCounterContains(string itemCounterText, int expectedCount)
    {
        Assert.IsTrue(
            itemCounterText.Contains(expectedCount.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal),
            $"Expected counter '{itemCounterText}' to contain '{expectedCount}'.");
    }

    private sealed class QueuedTaskScheduler : TaskScheduler
    {
        private readonly ConcurrentQueue<Task> _tasks = [];

        public int PendingCount => _tasks.Count;

        protected override IEnumerable<Task> GetScheduledTasks() => _tasks.ToArray();

        protected override void QueueTask(Task task) => _tasks.Enqueue(task);

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

        public void ExecuteAllAvailable()
        {
            while (_tasks.TryDequeue(out var task))
            {
                TryExecuteTask(task);
                task.GetAwaiter().GetResult();
            }
        }
    }

    private sealed partial class TestCommandProvider : CommandProvider
    {
        public TestCommandProvider(string id, string displayName)
        {
            Id = id;
            DisplayName = displayName;
        }

        public override ICommandItem[] TopLevelCommands() => [];
    }
}
