// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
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
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
[DoNotParallelize]
public sealed class SettingsExtensionsViewModelTests
{
    [TestMethod]
    public void Dispose_DetachesSourceCollectionChangedAndReloadFinishedMessage()
    {
        var settingsService = CreateSettingsService().Object;
        var scheduler = new QueuedTaskScheduler();
        using var initialProvider = CreateBuiltinProvider("ext.one", "Calculator", settingsService, scheduler);
        using var addedProvider = CreateBuiltinProvider("ext.two", "Clipboard", settingsService, scheduler);
        var source = new ObservableCollection<ProviderSettingsViewModel> { initialProvider };

        var viewModel = CreateExtensionsViewModel(source, scheduler, syncContext: null);
        viewModel.ReloadExtensionsCommand.Execute(null);
        Assert.IsTrue(viewModel.ShowManualReloadOverlay);

        var changedProperties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        viewModel.Dispose();
        viewModel.Dispose();

        source.Add(addedProvider);
        source.Remove(initialProvider);
        WeakReferenceMessenger.Default.Send(new ReloadFinishedMessage());

        Assert.AreEqual(0, scheduler.PendingCount);
        scheduler.ExecuteAllAvailable();

        Assert.AreEqual(1, viewModel.FilteredProviders.Count);
        Assert.AreSame(initialProvider, viewModel.FilteredProviders[0]);
        Assert.IsTrue(viewModel.ShowManualReloadOverlay);
        Assert.AreEqual(0, changedProperties.Count);
    }

    [TestMethod]
    public void Dispose_BeforeQueuedReloadFinishedMessageExecutes_NoOps()
    {
        var settingsService = CreateSettingsService().Object;
        var scheduler = new QueuedTaskScheduler();
        var source = new ObservableCollection<ProviderSettingsViewModel>();
        using var viewModel = CreateExtensionsViewModel(source, scheduler, syncContext: null);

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
    public async Task SourceCollectionChanged_OffUiSyncContextMarshalsToSchedulerAndMatchesSyncContextUpdatesInline()
    {
        var settingsService = CreateSettingsService().Object;
        var scheduler = new QueuedTaskScheduler();
        var uiSyncContext = new SynchronizationContext();
        using var provider1 = CreateBuiltinProvider("ext.one", "Alpha", settingsService, scheduler);
        using var provider2 = CreateBuiltinProvider("ext.two", "Beta", settingsService, scheduler);
        using var provider3 = CreateBuiltinProvider("ext.three", "Gamma", settingsService, scheduler);
        var source = new ObservableCollection<ProviderSettingsViewModel> { provider1 };

        using var viewModel = CreateExtensionsViewModel(source, scheduler, uiSyncContext);
        Assert.AreEqual(1, viewModel.FilteredProviders.Count);

        // Mutation on the captured UI SynchronizationContext updates synchronously without queuing.
        var previousContext = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(uiSyncContext);
            source.Add(provider2);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        Assert.AreEqual(0, scheduler.PendingCount);
        CollectionAssert.AreEqual(new[] { provider1, provider2 }, viewModel.FilteredProviders);
        AssertCounterContains(viewModel.ItemCounterText, 2);

        // Mutation off the captured UI SynchronizationContext marshals via _uiScheduler instead of mutating inline.
        var observedSchedulerOnPropertyChanged = new List<TaskScheduler?>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsExtensionsViewModel.ItemCounterText))
            {
                observedSchedulerOnPropertyChanged.Add(TaskScheduler.Current);
            }
        };

        await Task.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(null);
            source.Add(provider3);
        });

        Assert.AreEqual(2, viewModel.FilteredProviders.Count);
        Assert.AreEqual(1, scheduler.PendingCount);
        Assert.AreEqual(0, observedSchedulerOnPropertyChanged.Count);

        scheduler.ExecuteAllAvailable();

        CollectionAssert.AreEqual(new[] { provider1, provider2, provider3 }, viewModel.FilteredProviders);
        AssertCounterContains(viewModel.ItemCounterText, 3);
        CollectionAssert.AreEqual(new TaskScheduler?[] { scheduler }, observedSchedulerOnPropertyChanged);
    }

    [TestMethod]
    public async Task Dispose_BeforeQueuedCollectionChangedExecutes_NoOps()
    {
        var settingsService = CreateSettingsService().Object;
        var scheduler = new QueuedTaskScheduler();
        var uiSyncContext = new SynchronizationContext();
        using var provider1 = CreateBuiltinProvider("ext.one", "Alpha", settingsService, scheduler);
        using var provider2 = CreateBuiltinProvider("ext.two", "Beta", settingsService, scheduler);
        var source = new ObservableCollection<ProviderSettingsViewModel> { provider1 };

        using var viewModel = CreateExtensionsViewModel(source, scheduler, uiSyncContext);

        await Task.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(null);
            source.Add(provider2);
        });

        Assert.AreEqual(1, scheduler.PendingCount);
        Assert.AreEqual(1, viewModel.FilteredProviders.Count);

        viewModel.Dispose();
        scheduler.ExecuteAllAvailable();

        Assert.AreEqual(1, viewModel.FilteredProviders.Count);
        Assert.AreSame(provider1, viewModel.FilteredProviders[0]);
    }

    [TestMethod]
    public void SettingsViewModelDispose_DisposesExtensions()
    {
        var settingsService = CreateSettingsService();
        var scheduler = new QueuedTaskScheduler();
        using var provider1 = CreateBuiltinProvider("ext.one", "Alpha", settingsService.Object, scheduler);
        using var provider2 = CreateBuiltinProvider("ext.two", "Beta", settingsService.Object, scheduler);

        var viewModel = CreateSettingsViewModel(settingsService.Object, scheduler, provider1);
        viewModel.Extensions.ReloadExtensionsCommand.Execute(null);
        Assert.IsTrue(viewModel.Extensions.ShowManualReloadOverlay);

        viewModel.Dispose();

        viewModel.CommandProviders.Add(provider2);
        WeakReferenceMessenger.Default.Send(new ReloadFinishedMessage());
        Assert.AreEqual(0, scheduler.PendingCount);
        scheduler.ExecuteAllAvailable();

        Assert.AreEqual(1, viewModel.Extensions.FilteredProviders.Count);
        Assert.IsTrue(viewModel.Extensions.ShowManualReloadOverlay);
    }

    [TestMethod]
    public void SearchText_FiltersByDisplayNameExtensionNameAndSubtextAndUpdatesStates()
    {
        var settingsService = CreateSettingsService().Object;
        var scheduler = new QueuedTaskScheduler();
        using var builtin = CreateBuiltinProvider("com.microsoft.cmdpal.builtin.calc", "Calculator", settingsService, scheduler);
        using var extension = CreateExtensionProvider(
            "lin-ycv.EverythingCmdPal",
            "Everything",
            "Everything Search Extension",
            settingsService,
            scheduler);
        var source = new ObservableCollection<ProviderSettingsViewModel> { builtin, extension };

        using var viewModel = CreateExtensionsViewModel(source, scheduler, new SynchronizationContext());

        Assert.AreEqual(2, viewModel.FilteredProviders.Count);
        Assert.IsTrue(viewModel.HasResults);
        Assert.IsFalse(viewModel.ShowNoResultsPanel);
        AssertCounterContains(viewModel.ItemCounterText, 2);
        var installedText = viewModel.ItemCounterText;

        // Match by DisplayName (case-insensitive)
        viewModel.SearchText = "calc";
        CollectionAssert.AreEqual(new[] { builtin }, viewModel.FilteredProviders);
        Assert.IsTrue(viewModel.HasResults);
        Assert.IsFalse(viewModel.ShowNoResultsPanel);
        AssertCounterContains(viewModel.ItemCounterText, 1);

        // Match by ExtensionName
        viewModel.SearchText = "search extension";
        CollectionAssert.AreEqual(new[] { extension }, viewModel.FilteredProviders);
        Assert.IsTrue(viewModel.HasResults);
        Assert.IsFalse(viewModel.ShowNoResultsPanel);
        AssertCounterContains(viewModel.ItemCounterText, 1);

        // No match -> ShowNoResultsPanel = true, HasResults = false, count = 0
        viewModel.SearchText = "nonexistent-provider-query";
        Assert.AreEqual(0, viewModel.FilteredProviders.Count);
        Assert.IsFalse(viewModel.HasResults);
        Assert.IsTrue(viewModel.ShowNoResultsPanel);
        AssertCounterContains(viewModel.ItemCounterText, 0);

        // Clearing search restores all providers and "installed" counter
        viewModel.SearchText = "   ";
        CollectionAssert.AreEqual(new[] { builtin, extension }, viewModel.FilteredProviders);
        Assert.IsTrue(viewModel.HasResults);
        Assert.IsFalse(viewModel.ShowNoResultsPanel);
        Assert.AreEqual(installedText, viewModel.ItemCounterText);
    }

    [TestMethod]
    public void ToggleIsEnabledAndAddProvider_UpdatesFilteredProvidersAndDisabledSubtextDeterministically()
    {
        var settingsService = CreateSettingsService();
        var scheduler = new QueuedTaskScheduler();
        var uiSyncContext = new SynchronizationContext();
        using var provider = CreateBuiltinProvider("lin-ycv.EverythingCmdPal", "Everything", settingsService.Object, scheduler);
        using var extraProvider = CreateBuiltinProvider("PowerTranslator", "PowerTranslator", settingsService.Object, scheduler);
        var source = new ObservableCollection<ProviderSettingsViewModel> { provider };

        var previousContext = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(uiSyncContext);
            using var viewModel = new SettingsExtensionsViewModel(source, scheduler);

            Assert.IsTrue(provider.IsEnabled);
            provider.IsEnabled = false;

            Assert.IsFalse(provider.IsEnabled);
            Assert.IsFalse(settingsService.Object.Settings.ProviderSettings["lin-ycv.EverythingCmdPal"].IsEnabled);
            Assert.IsTrue(provider.ExtensionSubtext.Contains(Resources.builtin_disabled_extension, StringComparison.OrdinalIgnoreCase));

            viewModel.SearchText = Resources.builtin_disabled_extension;
            CollectionAssert.AreEqual(new[] { provider }, viewModel.FilteredProviders);
            Assert.IsTrue(viewModel.HasResults);
            Assert.IsFalse(viewModel.ShowNoResultsPanel);

            // Adding an enabled provider while filtering on disabled text does not include it until re-enabled/cleared
            source.Add(extraProvider);
            CollectionAssert.AreEqual(new[] { provider }, viewModel.FilteredProviders);
            AssertCounterContains(viewModel.ItemCounterText, 1);

            extraProvider.IsEnabled = false;
            viewModel.SearchText = string.Empty;
            CollectionAssert.AreEqual(new[] { provider, extraProvider }, viewModel.FilteredProviders);
            AssertCounterContains(viewModel.ItemCounterText, 2);

            provider.IsEnabled = true;
            Assert.IsTrue(provider.IsEnabled);
            Assert.IsTrue(settingsService.Object.Settings.ProviderSettings["lin-ycv.EverythingCmdPal"].IsEnabled);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    [TestMethod]
    public async Task FindOrAddCommandProvider_ReturnsExistingAddsLateProviderAndReturnsNullWhenUnknown()
    {
        var settingsService = CreateSettingsService();
        var scheduler = new QueuedTaskScheduler();
        var uiSyncContext = new SynchronizationContext();
        using var initialProvider = CreateBuiltinProvider("ext.one", "Alpha", settingsService.Object, scheduler);

        var lateCommandProvider = new TestCommandProvider("ext.late", "LateExtension");
        var lateWrapper = new CommandProviderWrapper(lateCommandProvider, TaskScheduler.Default);
        var extensionService = new Mock<IExtensionService>();
        extensionService
            .Setup(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([lateWrapper]);

        using var serviceProvider = new ServiceCollection()
            .AddSingleton(TaskScheduler.Default)
            .AddSingleton(settingsService.Object)
            .BuildServiceProvider();
        using var manager = new TopLevelCommandManager(serviceProvider, [extensionService.Object]);
        await manager.LoadExternalProvidersAsync();

        var previousContext = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(uiSyncContext);
            using var viewModel = CreateSettingsViewModel(settingsService.Object, scheduler, manager, initialProvider);

            Assert.AreSame(initialProvider, viewModel.FindOrAddCommandProvider("ext.one"));
            Assert.AreEqual(1, viewModel.CommandProviders.Count);

            var added = viewModel.FindOrAddCommandProvider("ext.late");
            Assert.IsNotNull(added);
            Assert.AreEqual("ext.late", added.ProviderId);
            Assert.AreEqual(2, viewModel.CommandProviders.Count);
            CollectionAssert.AreEqual(new[] { initialProvider, added }, viewModel.Extensions.FilteredProviders);

            Assert.IsNull(viewModel.FindOrAddCommandProvider("ext.missing"));
            Assert.AreEqual(2, viewModel.CommandProviders.Count);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private static SettingsExtensionsViewModel CreateExtensionsViewModel(
        ObservableCollection<ProviderSettingsViewModel> source,
        TaskScheduler scheduler,
        SynchronizationContext? syncContext)
    {
        var previousContext = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(syncContext);
            return new SettingsExtensionsViewModel(source, scheduler);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private static SettingsViewModel CreateSettingsViewModel(
        ISettingsService settingsService,
        TaskScheduler scheduler,
        params ProviderSettingsViewModel[] initialProviders) =>
        CreateSettingsViewModel(settingsService, scheduler, topLevelCommandManager: null, initialProviders);

    private static SettingsViewModel CreateSettingsViewModel(
        ISettingsService settingsService,
        TaskScheduler scheduler,
        TopLevelCommandManager? topLevelCommandManager,
        params ProviderSettingsViewModel[] initialProviders)
    {
        var providers = new ObservableCollection<ProviderSettingsViewModel>(initialProviders);
        var extensions = CreateExtensionsViewModel(providers, scheduler, SynchronizationContext.Current ?? new SynchronizationContext());

        var viewModel = (SettingsViewModel)RuntimeHelpers.GetUninitializedObject(typeof(SettingsViewModel));
        typeof(SettingsViewModel).GetField("_settingsService", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(viewModel, settingsService);
        typeof(SettingsViewModel).GetField("_uiScheduler", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(viewModel, scheduler);
        if (topLevelCommandManager is not null)
        {
            typeof(SettingsViewModel).GetField("_topLevelCommandManager", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(viewModel, topLevelCommandManager);
        }

        typeof(SettingsViewModel).GetField("<CommandProviders>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(viewModel, providers);
        typeof(SettingsViewModel).GetField("<Extensions>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(viewModel, extensions);

        var handler = typeof(SettingsViewModel).GetMethod("SettingsService_SettingsChanged", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(handler);
        settingsService.SettingsChanged += handler.CreateDelegate<TypedEventHandler<ISettingsService, SettingsModel>>(viewModel);
        return viewModel;
    }

    private static ProviderSettingsViewModel CreateBuiltinProvider(
        string id,
        string displayName,
        ISettingsService settingsService,
        TaskScheduler scheduler)
    {
        var commandProvider = new TestCommandProvider(id, displayName);
        var wrapper = new CommandProviderWrapper(commandProvider, scheduler);
        return new ProviderSettingsViewModel(wrapper, new ProviderSettings(), settingsService);
    }

    private static ProviderSettingsViewModel CreateExtensionProvider(
        string uniqueId,
        string displayName,
        string extensionDisplayName,
        ISettingsService settingsService,
        TaskScheduler scheduler)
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
        var wrapper = new CommandProviderWrapper(extensionWrapper.Object, scheduler, cache.Object);
        typeof(CommandProviderWrapper).GetProperty(nameof(CommandProviderWrapper.DisplayName))!.SetValue(wrapper, displayName);
        return new ProviderSettingsViewModel(wrapper, new ProviderSettings(), settingsService);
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
