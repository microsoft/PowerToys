// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public class SettingsViewModelTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void MultilineSearchInputDefaultsOnAndPersistsPreference(bool enabled)
    {
        Assert.IsTrue(new SettingsModel().MultilineSearchInput);
        var oldSettings = JsonSerializer.Deserialize("{}", JsonSerializationContext.Default.SettingsModel);
        Assert.IsNotNull(oldSettings);
        Assert.IsTrue(oldSettings.MultilineSearchInput);
        var service = CreateSettingsService();
        var scheduler = new QueuedTaskScheduler();
        using var viewModel = CreateViewModel(service.Object, scheduler);
        Assert.IsTrue(viewModel.MultilineSearchInput);

        viewModel.MultilineSearchInput = enabled;
        scheduler.ExecuteAllAvailable();

        Assert.AreEqual(enabled, service.Object.Settings.MultilineSearchInput);
        Assert.AreEqual(enabled, viewModel.MultilineSearchInput);
        var json = JsonSerializer.Serialize(service.Object.Settings, JsonSerializationContext.Default.SettingsModel);
        var restored = JsonSerializer.Deserialize(json, JsonSerializationContext.Default.SettingsModel);
        Assert.IsNotNull(restored);
        Assert.AreEqual(enabled, restored.MultilineSearchInput);
    }

    [TestMethod]
    public void ExternalMultilineSearchInputChangesRefreshBindingsWithoutSavingAgain()
    {
        var service = CreateSettingsService();
        var scheduler = new QueuedTaskScheduler();
        using var viewModel = CreateViewModel(service.Object, scheduler);
        var properties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => properties.Add(args.PropertyName);

        service.Object.UpdateSettings(settings => settings with { MultilineSearchInput = false });
        scheduler.ExecuteAllAvailable();

        Assert.IsFalse(viewModel.MultilineSearchInput);
        CollectionAssert.Contains(properties, nameof(SettingsViewModel.MultilineSearchInput));
        service.Verify(
            settings => settings.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()),
            Times.Once);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WindowsKeyModeForcesHookCheckboxWithoutChangingSavedPreference(bool savedPreference)
    {
        var featureEnabled = SettingsModel.IsWindowsKeyHotkeyFeatureEnabled;
        var service = CreateSettingsService();
        service.Object.UpdateSettings(settings => settings with { UseLowLevelGlobalHotkey = savedPreference });
        var scheduler = new QueuedTaskScheduler();
        using var viewModel = CreateViewModel(service.Object, scheduler);
        var properties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => properties.Add(args.PropertyName);
        Assert.AreEqual(savedPreference, viewModel.UseLowLevelGlobalHotkey);
        Assert.IsTrue(viewModel.CanEditLowLevelGlobalHotkey);
        service.Invocations.Clear();

        service.Object.UpdateSettings(settings => settings with { UseWindowsKey = true });
        scheduler.ExecuteAllAvailable();

        Assert.AreEqual(featureEnabled || savedPreference, viewModel.UseLowLevelGlobalHotkey);
        Assert.AreEqual(!featureEnabled, viewModel.CanEditLowLevelGlobalHotkey);
        CollectionAssert.Contains(properties, nameof(SettingsViewModel.UseLowLevelGlobalHotkey));
        CollectionAssert.Contains(properties, nameof(SettingsViewModel.CanEditLowLevelGlobalHotkey));
        if (featureEnabled)
        {
            viewModel.UseLowLevelGlobalHotkey = true;
            viewModel.UseLowLevelGlobalHotkey = false;
        }

        service.Verify(
            settings => settings.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()),
            Times.Once);
        var json = JsonSerializer.Serialize(service.Object.Settings, JsonSerializationContext.Default.SettingsModel);
        var restored = JsonSerializer.Deserialize(json, JsonSerializationContext.Default.SettingsModel);
        Assert.IsNotNull(restored);
        Assert.AreEqual(savedPreference, restored.UseLowLevelGlobalHotkey);
        Assert.IsTrue(restored.UseWindowsKey);

        properties.Clear();
        service.Object.UpdateSettings(settings => settings with { UseWindowsKey = false });
        scheduler.ExecuteAllAvailable();

        Assert.AreEqual(savedPreference, viewModel.UseLowLevelGlobalHotkey);
        Assert.IsTrue(viewModel.CanEditLowLevelGlobalHotkey);
        CollectionAssert.Contains(properties, nameof(SettingsViewModel.UseLowLevelGlobalHotkey));
        CollectionAssert.Contains(properties, nameof(SettingsViewModel.CanEditLowLevelGlobalHotkey));
        viewModel.UseLowLevelGlobalHotkey = !savedPreference;
        Assert.AreEqual(!savedPreference, service.Object.Settings.UseLowLevelGlobalHotkey);
    }

    [TestMethod]
    public void WindowsKeyModeIsOptInAndPersistsWithoutReplacingCustomShortcut()
    {
        var oldSettings = JsonSerializer.Deserialize("{}", JsonSerializationContext.Default.SettingsModel);
        Assert.IsNotNull(oldSettings);
        Assert.IsFalse(oldSettings.UseWindowsKey);
        var customHotkey = new HotkeySettings(false, true, false, true, 0x4B);
        var settings = oldSettings with { UseWindowsKey = true, Hotkey = customHotkey };

        var json = JsonSerializer.Serialize(settings, JsonSerializationContext.Default.SettingsModel);
        var restored = JsonSerializer.Deserialize(json, JsonSerializationContext.Default.SettingsModel);
        Assert.IsNotNull(restored);
        Assert.IsTrue(restored.UseWindowsKey);
        Assert.AreEqual(SettingsModel.IsWindowsKeyHotkeyFeatureEnabled, restored.IsWindowsKeyHotkeyActive);
        Assert.IsFalse(json.Contains(nameof(SettingsModel.IsWindowsKeyHotkeyActive), StringComparison.Ordinal));
        Assert.AreEqual(customHotkey, restored.Hotkey);
    }

    [TestMethod]
    public void WindowsKeyModePreservesCustomShortcutForDialogEditing()
    {
        var service = CreateSettingsService();
        var customHotkey = new HotkeySettings(false, true, true, false, 0x4B);
        service.Object.UpdateSettings(settings => settings with { Hotkey = customHotkey });
        using var viewModel = CreateViewModel(service.Object, new QueuedTaskScheduler());
        Assert.IsFalse(viewModel.UseWindowsKey);

        viewModel.UseWindowsKey = true;
        Assert.AreEqual(SettingsModel.IsWindowsKeyHotkeyFeatureEnabled, service.Object.Settings.UseWindowsKey);
        Assert.AreEqual(customHotkey, viewModel.Hotkey);
        Assert.IsFalse(service.Object.Settings.UseLowLevelGlobalHotkey);

        viewModel.Hotkey = viewModel.Hotkey;
        Assert.AreEqual(customHotkey, service.Object.Settings.Hotkey);
        viewModel.UseWindowsKey = false;
        Assert.AreEqual(customHotkey, viewModel.Hotkey);
    }

    [TestMethod]
    public void ExternalWindowsKeyModeChangesRefreshBindingsWithoutSavingAgain()
    {
        var service = CreateSettingsService();
        var scheduler = new QueuedTaskScheduler();
        using var viewModel = CreateViewModel(service.Object, scheduler);
        var properties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => properties.Add(args.PropertyName);

        service.Object.UpdateSettings(settings => settings with { UseWindowsKey = true });
        scheduler.ExecuteAllAvailable();

        CollectionAssert.Contains(properties, nameof(SettingsViewModel.UseWindowsKey));
        CollectionAssert.Contains(properties, nameof(SettingsViewModel.UseLowLevelGlobalHotkey));
        CollectionAssert.Contains(properties, nameof(SettingsViewModel.CanEditLowLevelGlobalHotkey));
        CollectionAssert.Contains(properties, nameof(SettingsViewModel.Hotkey));
        Assert.AreEqual(SettingsModel.IsWindowsKeyHotkeyFeatureEnabled, viewModel.UseWindowsKey);
        Assert.AreEqual(SettingsModel.IsWindowsKeyHotkeyFeatureEnabled, viewModel.UseLowLevelGlobalHotkey);
        Assert.AreEqual(!SettingsModel.IsWindowsKeyHotkeyFeatureEnabled, viewModel.CanEditLowLevelGlobalHotkey);
        service.Verify(
            settings => settings.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()),
            Times.Once);
    }

    [TestMethod]
    public void DialogCanSaveCustomShortcutWhenLeavingWindowsKeyMode()
    {
        var service = CreateSettingsService();
        service.Object.UpdateSettings(settings => settings with { UseWindowsKey = true });
        using var viewModel = CreateViewModel(service.Object, new QueuedTaskScheduler());
        var shortcut = new HotkeySettings(false, true, false, true, 0x4B);

        viewModel.Hotkey = shortcut;
        viewModel.UseWindowsKey = false;

        Assert.AreEqual(!SettingsModel.IsWindowsKeyHotkeyFeatureEnabled, service.Object.Settings.UseWindowsKey);
        Assert.AreEqual(shortcut, service.Object.Settings.Hotkey);
    }

    [TestMethod]
    public void WindowsKeyFeatureRequiresExactEnvironmentOptIn()
    {
        var expected = Environment.GetEnvironmentVariable("CMDPAL_ENABLE_WIN_HOTKEY") == "1";
        Assert.AreEqual(expected, SettingsModel.IsWindowsKeyHotkeyFeatureEnabled);
        var settings = new SettingsModel { UseWindowsKey = true };
        Assert.AreEqual(expected, settings.IsWindowsKeyHotkeyActive);

        var service = CreateSettingsService();
        service.Object.UpdateSettings(current => current with { UseWindowsKey = true });
        using var viewModel = CreateViewModel(service.Object, new QueuedTaskScheduler());
        Assert.AreEqual(expected, viewModel.IsWindowsKeyHotkeyAvailable);
        Assert.AreEqual(expected, viewModel.UseWindowsKey);
        service.Invocations.Clear();

        // Hidden controls must not clear an existing saved opt-in through binding feedback.
        viewModel.UseWindowsKey = false;
        Assert.AreEqual(!expected, service.Object.Settings.UseWindowsKey);
        if (!expected)
        {
            viewModel.UseWindowsKey = true;
            service.Verify(
                current => current.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()),
                Times.Never);
        }
    }

    [TestMethod]
    public async Task SettingsChanges_RefreshShelfBindingsOnSuppliedSchedulerWithoutSavingAgain()
    {
        var settingsService = CreateSettingsService();
        var scheduler = new QueuedTaskScheduler();
        using var viewModel = CreateViewModel(settingsService.Object, scheduler);
        var boundCompactMode = viewModel.CompactMode;
        var boundOpeningModeIndex = viewModel.CommandPaletteOpeningModeIndex;
        var boundShowShelf = viewModel.ShowQuickAccessShelf;
        var boundCanConfigureShelf = viewModel.CanConfigureQuickAccessShelf;
        TaskScheduler? notificationScheduler = null;

        viewModel.PropertyChanged += (_, args) =>
        {
            notificationScheduler = TaskScheduler.Current;
            if (args.PropertyName == nameof(SettingsViewModel.CompactMode))
            {
                boundCompactMode = viewModel.CompactMode;
            }
            else if (args.PropertyName == nameof(SettingsViewModel.CommandPaletteOpeningModeIndex))
            {
                boundOpeningModeIndex = viewModel.CommandPaletteOpeningModeIndex;
            }
            else if (args.PropertyName == nameof(SettingsViewModel.ShowQuickAccessShelf))
            {
                boundShowShelf = viewModel.ShowQuickAccessShelf;
            }
            else if (args.PropertyName == nameof(SettingsViewModel.CanConfigureQuickAccessShelf))
            {
                boundCanConfigureShelf = viewModel.CanConfigureQuickAccessShelf;
            }
        };

        var expectedSaves = 0;
        foreach (var (compactMode, showShelf) in new[] { (true, true), (true, false), (false, true), (true, true) })
        {
            var previousCompactMode = boundCompactMode;
            var previousOpeningModeIndex = boundOpeningModeIndex;
            var previousShowShelf = boundShowShelf;
            await Task.Run(() => settingsService.Object.UpdateSettings(
                settings => settings with { CompactMode = compactMode, ShowQuickAccessShelf = showShelf }));
            expectedSaves++;

            Assert.AreEqual(previousCompactMode, boundCompactMode);
            Assert.AreEqual(previousOpeningModeIndex, boundOpeningModeIndex);
            Assert.AreEqual(previousShowShelf, boundShowShelf);
            scheduler.ExecuteAllAvailable();

            Assert.AreEqual(compactMode, boundCompactMode);
            Assert.AreEqual(compactMode ? 1 : 0, boundOpeningModeIndex);
            Assert.AreEqual(showShelf, boundShowShelf);
            Assert.AreEqual(compactMode && showShelf, boundCanConfigureShelf);
            Assert.AreSame(scheduler, notificationScheduler);

            viewModel.CompactMode = boundCompactMode;
            viewModel.ShowQuickAccessShelf = boundShowShelf;
            settingsService.Verify(
                service => service.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()),
                Times.Exactly(expectedSaves));
        }
    }

    [TestMethod]
    public void QueuedSettingsChanges_ReadLatestSettings()
    {
        var settingsService = CreateSettingsService();
        var scheduler = new QueuedTaskScheduler();
        using var viewModel = CreateViewModel(settingsService.Object, scheduler);
        var shelfValues = new List<bool>();
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsViewModel.ShowQuickAccessShelf))
            {
                shelfValues.Add(viewModel.ShowQuickAccessShelf);
            }
        };

        settingsService.Object.UpdateSettings(settings => settings with { ShowQuickAccessShelf = true });
        settingsService.Object.UpdateSettings(settings => settings with { ShowQuickAccessShelf = false });
        scheduler.ExecuteAllAvailable();

        Assert.AreEqual(2, shelfValues.Count);
        CollectionAssert.DoesNotContain(shelfValues, true);
    }

    [TestMethod]
    public void Dispose_UnsubscribesOnceAndIgnoresQueuedRefresh()
    {
        var settingsService = CreateSettingsService();
        var scheduler = new QueuedTaskScheduler();
        using var viewModel = CreateViewModel(settingsService.Object, scheduler);
        var notifications = 0;
        viewModel.PropertyChanged += (_, _) => notifications++;

        settingsService.Object.UpdateSettings(settings => settings with { ShowQuickAccessShelf = true });
        Assert.AreEqual(1, scheduler.PendingCount);

        viewModel.Dispose();
        viewModel.Dispose();
        scheduler.ExecuteAllAvailable();
        Assert.AreEqual(0, notifications);

        settingsService.Object.UpdateSettings(settings => settings with { ShowQuickAccessShelf = false });
        Assert.AreEqual(0, scheduler.PendingCount);
        settingsService.VerifyRemove(
            service => service.SettingsChanged -= It.IsAny<TypedEventHandler<ISettingsService, SettingsModel>>(),
            Times.Once);
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(3)]
    public void RecentPlacementIndexes_IgnoreInvalidSelections(int index)
    {
        var settingsService = CreateSettingsService();
        using var viewModel = CreateViewModel(settingsService.Object, new QueuedTaskScheduler());
        var originalSettings = settingsService.Object.Settings;

        viewModel.RecentCommandsOnQuickAccessShelfIndex = index;
        viewModel.RecentCommandsOnHomeIndex = index;

        Assert.AreSame(originalSettings, settingsService.Object.Settings);
        settingsService.Verify(
            service => service.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()),
            Times.Never);
    }

    [TestMethod]
    [DataRow(RecentCommandsPlacement.Hidden)]
    [DataRow(RecentCommandsPlacement.BeforePinned)]
    [DataRow(RecentCommandsPlacement.AfterPinned)]
    public void RecentPlacementIndexes_SaveValidSelections(RecentCommandsPlacement placement)
    {
        var settingsService = CreateSettingsService();
        using var viewModel = CreateViewModel(settingsService.Object, new QueuedTaskScheduler());

        viewModel.RecentCommandsOnQuickAccessShelfIndex = (int)placement;
        viewModel.RecentCommandsOnHomeIndex = (int)placement;

        Assert.AreEqual(placement, settingsService.Object.Settings.RecentCommandsOnQuickAccessShelf);
        Assert.AreEqual(placement, settingsService.Object.Settings.RecentCommandsOnHome);
    }

    [TestMethod]
    public void Dispose_ReleasesOwnedProvidersWithoutDisposingAnotherPagesProvider()
    {
        var settingsService = CreateSettingsService();
        using var viewModel = CreateViewModel(settingsService.Object, new QueuedTaskScheduler());
        var provider = (CommandProviderWrapper)RuntimeHelpers.GetUninitializedObject(typeof(CommandProviderWrapper));
        typeof(CommandProviderWrapper).GetProperty(nameof(CommandProviderWrapper.Id))!.SetValue(provider, "test-provider");
        typeof(CommandProviderWrapper).GetProperty(nameof(CommandProviderWrapper.FallbackItems))!.SetValue(provider, Array.Empty<TopLevelViewModel>());
        typeof(CommandProviderWrapper).GetProperty(nameof(CommandProviderWrapper.TopLevelItems))!.SetValue(provider, Array.Empty<TopLevelViewModel>());
        var ownedProvider = new ProviderSettingsViewModel(provider, new ProviderSettings(), settingsService.Object);
        viewModel.CommandProviders.Add(ownedProvider);
        using var otherPageProvider = new ProviderSettingsViewModel(provider, new ProviderSettings(), settingsService.Object);
        ownedProvider.IsEnabled = true;
        otherPageProvider.IsEnabled = true;
        var ownedNotifications = 0;
        var otherNotifications = 0;
        ownedProvider.PropertyChanged += (_, _) => ownedNotifications++;
        otherPageProvider.PropertyChanged += (_, _) => otherNotifications++;

        var eventField = typeof(CommandProviderWrapper).GetField(nameof(CommandProviderWrapper.CommandsChanged), BindingFlags.Instance | BindingFlags.NonPublic)!;
        var pendingNotification = (TypedEventHandler<CommandProviderWrapper, IItemsChangedEventArgs>)eventField.GetValue(provider)!;
        Assert.AreEqual(2, pendingNotification.GetInvocationList().Length);

        viewModel.Dispose();
        var remainingHandler = (Delegate)eventField.GetValue(provider)!;
        Assert.AreSame(otherPageProvider, remainingHandler.Target);
        pendingNotification(provider, new ItemsChangedEventArgs());
        Assert.AreEqual(0, ownedNotifications);
        Assert.AreEqual(2, otherNotifications);

        otherPageProvider.Dispose();
        otherPageProvider.IsEnabled = false;
        pendingNotification(provider, new ItemsChangedEventArgs());
        Assert.IsNull(eventField.GetValue(provider));
        Assert.IsTrue(otherPageProvider.IsEnabled);
        Assert.AreEqual(2, otherNotifications);
        settingsService.Verify(
            service => service.UpdateSettings(It.IsAny<Func<SettingsModel, SettingsModel>>(), It.IsAny<bool>()),
            Times.Never);
    }

    [TestMethod]
    public async Task ExtensionsPage_UpdatesAnOpenFilteredListOnInstallAndRemoval()
    {
        var settings = CreateSettingsService().Object;
        using var services = new ServiceCollection().AddSingleton(TaskScheduler.Default).AddSingleton(settings).BuildServiceProvider();
        var extensions = new Mock<IExtensionService>();
        var existing = CreateProvider("existing", "Calculator");
        extensions.Setup(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>())).ReturnsAsync([existing]);
        using var manager = new TopLevelCommandManager(services, [extensions.Object]);
        await manager.LoadExternalProvidersAsync();
        var scheduler = new QueuedTaskScheduler();
        using var page = new SettingsExtensionsViewModel(manager, settings, scheduler);
        var results = page.FilteredProviders;
        var original = results[0];
        page.SearchText = "sample";
        Assert.IsTrue(page.ShowNoResultsPanel);

        var added = CreateProvider("sample", "Sample Pages");
        await WaitForProvidersChangedAsync(manager, () =>
            extensions.Raise(service => service.OnProviderAdded += null, extensions.Object, new[] { added }));
        Assert.AreEqual(0, results.Count);
        scheduler.ExecuteAllAvailable();

        Assert.AreSame(results, page.FilteredProviders);
        Assert.AreEqual("sample", page.SearchText);
        Assert.IsTrue(page.HasResults);
        Assert.AreEqual(1, results.Count);
        Assert.AreSame(added, results[0].Provider);
        Assert.AreEqual(0, manager.TopLevelCommands.Count);

        await WaitForProvidersChangedAsync(manager, () =>
            extensions.Raise(service => service.OnProviderRemoved += null, extensions.Object, new[] { added }));
        scheduler.ExecuteAllAvailable();

        Assert.IsTrue(page.ShowNoResultsPanel);
        Assert.AreEqual(0, results.Count);
        page.SearchText = string.Empty;
        Assert.AreEqual(1, results.Count);
        Assert.AreSame(original, results[0]);
    }

    [TestMethod]
    public async Task ExtensionsPage_ReenablingProviderRefreshesCommandCountAndFilter()
    {
        var settings = CreateSettingsService().Object;
        using var services = new ServiceCollection().AddSingleton(TaskScheduler.Default).AddSingleton(settings).BuildServiceProvider();
        var provider = new Mock<ICommandProvider>();
        provider.SetupGet(item => item.Id).Returns("sample");
        provider.SetupGet(item => item.DisplayName).Returns("Sample Pages");
        provider.SetupSequence(item => item.TopLevelCommands())
            .Returns([])
            .Returns([new CommandItem(new NoOpCommand { Id = "command", Name = "Command" })]);
        var wrapper = new CommandProviderWrapper(provider.Object, TaskScheduler.Default);
        var extensions = new Mock<IExtensionService>();
        extensions.Setup(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>())).ReturnsAsync([wrapper]);
        using var manager = new TopLevelCommandManager(services, [extensions.Object]);
        await manager.LoadExternalProvidersAsync();
        var scheduler = new QueuedTaskScheduler();
        using var page = new SettingsExtensionsViewModel(manager, settings, scheduler);
        var row = page.FilteredProviders[0];
        var originalSubtext = row.ExtensionSubtext;
        Assert.AreEqual(0, row.TopLevelCommands.Count);

        row.IsEnabled = false;
        scheduler.ExecuteAllAvailable();
        page.SearchText = row.ExtensionSubtext;
        Assert.AreSame(row, page.FilteredProviders[0]);
        await WaitForProvidersChangedAsync(manager, () => row.IsEnabled = true);
        Assert.AreEqual(1, wrapper.TopLevelItems.Length);

        string? updatedSubtext = null;
        row.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ProviderSettingsViewModel.ExtensionSubtext))
            {
                updatedSubtext = row.ExtensionSubtext;
            }
        };
        scheduler.ExecuteAllAvailable();

        Assert.IsTrue(page.ShowNoResultsPanel);
        Assert.AreEqual(1, row.TopLevelCommands.Count);
        Assert.AreNotEqual(originalSubtext, row.ExtensionSubtext);
        Assert.AreEqual(row.ExtensionSubtext, updatedSubtext);
        page.SearchText = originalSubtext;
        Assert.IsTrue(page.ShowNoResultsPanel);
        page.SearchText = row.ExtensionSubtext;
        Assert.AreSame(row, page.FilteredProviders[0]);
    }

    [TestMethod]
    public async Task ExtensionsPage_QueuedRefreshKeepsVisibleRowsUntilReloadFinishes()
    {
        var settings = CreateSettingsService().Object;
        using var services = new ServiceCollection().AddSingleton(TaskScheduler.Default).AddSingleton(settings).BuildServiceProvider();
        var extensions = new Mock<IExtensionService>();
        var existing = CreateProvider("existing", "Calculator");
        extensions.Setup(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>())).ReturnsAsync([existing]);
        using var manager = new TopLevelCommandManager(services, [extensions.Object]);
        await manager.LoadExternalProvidersAsync();
        var scheduler = new QueuedTaskScheduler();
        using var page = new SettingsExtensionsViewModel(manager, settings, scheduler);
        var rows = page.FilteredProviders;
        var original = rows[0];

        var added = CreateProvider("sample", "Sample Pages");
        await WaitForProvidersChangedAsync(manager, () =>
            extensions.Raise(service => service.OnProviderAdded += null, extensions.Object, new[] { added }));
        Assert.IsTrue(scheduler.PendingCount > 0);

        // Pause the reload after it clears the manager's providers, before it publishes the new list.
        var reloadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var providers = new TaskCompletionSource<IEnumerable<CommandProviderWrapper>>(TaskCreationOptions.RunContinuationsAsynchronously);
        extensions.Setup(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>()))
            .Callback(() => reloadStarted.SetResult())
            .Returns(providers.Task);
        var reload = manager.ReloadAllCommandsAsync();
        try
        {
            await reloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            scheduler.ExecuteAllAvailable();
            Assert.AreEqual(1, rows.Count);
            Assert.AreSame(original, rows[0]);
        }
        finally
        {
            providers.SetResult([existing, added]);
            await reload.WaitAsync(TimeSpan.FromSeconds(5));
        }

        scheduler.ExecuteAllAvailable();
        Assert.AreEqual(2, rows.Count);
        Assert.AreSame(original, rows[0]);
        Assert.AreSame(added, rows[1].Provider);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ExtensionsPage_DisplaysInitialLoadAndDiscardsOldRowAfterReload(bool hasReplacement)
    {
        var settings = CreateSettingsService().Object;
        using var services = new ServiceCollection().AddSingleton(TaskScheduler.Default).AddSingleton(settings).BuildServiceProvider();
        var extensions = new Mock<IExtensionService>();
        var first = CreateProvider("same-id", "Original");
        var second = CreateProvider("same-id", "Replacement");
        extensions.SetupSequence(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([first])
            .ReturnsAsync(hasReplacement ? [second] : []);
        using var manager = new TopLevelCommandManager(services, [extensions.Object]);
        var scheduler = new QueuedTaskScheduler();
        using var page = new SettingsExtensionsViewModel(manager, settings, scheduler);
        var results = page.FilteredProviders;
        Assert.AreEqual(0, results.Count);
        await manager.LoadExternalProvidersAsync();
        scheduler.ExecuteAllAvailable();
        var row = results[0];

        var providersChanged = false;
        manager.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TopLevelCommandManager.CommandProviders))
            {
                providersChanged = true;
            }
        };

        await manager.ReloadAllCommandsAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsTrue(providersChanged);
        scheduler.ExecuteAllAvailable();
        Assert.AreEqual(hasReplacement ? 1 : 0, results.Count);
        if (hasReplacement)
        {
            Assert.AreSame(second, results[0].Provider);
            Assert.AreEqual("Replacement", results[0].DisplayName);
        }

        row.IsEnabled = false;
        Assert.IsTrue(row.IsEnabled);
    }

    [TestMethod]
    public async Task ExtensionsPage_KeepsDistinctWrappersWithTheSameProviderId()
    {
        var settings = CreateSettingsService().Object;
        using var services = new ServiceCollection().AddSingleton(TaskScheduler.Default).AddSingleton(settings).BuildServiceProvider();
        var first = CreateProvider("shared", "Alpha");
        var second = CreateProvider("shared", "Beta");
        var extensions = new Mock<IExtensionService>();
        extensions.SetupSequence(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([first, second])
            .ReturnsAsync([second]);
        using var manager = new TopLevelCommandManager(services, [extensions.Object]);
        await manager.LoadExternalProvidersAsync();
        var scheduler = new QueuedTaskScheduler();
        using var page = new SettingsExtensionsViewModel(manager, settings, scheduler);
        var rows = page.FilteredProviders;

        Assert.AreEqual(2, rows.Count);
        Assert.AreSame(first, rows[0].Provider);
        Assert.AreSame(second, rows[1].Provider);
        var retained = rows[1];
        page.SearchText = "Beta";
        Assert.AreEqual(1, rows.Count);
        Assert.AreSame(retained, rows[0]);

        await manager.ReloadAllCommandsAsync().WaitAsync(TimeSpan.FromSeconds(5));
        scheduler.ExecuteAllAvailable();
        page.SearchText = string.Empty;
        Assert.AreEqual(1, rows.Count);
        Assert.AreSame(retained, rows[0]);
    }

    [TestMethod]
    [DataRow("first")]
    [DataRow(null)]
    [DataRow("")]
    [DataRow(" ")]
    public async Task ExtensionsPage_ReloadReplacesOrRemovesRowWhenProviderIdChanges(string? newId)
    {
        var settings = CreateSettingsService().Object;
        using var services = new ServiceCollection().AddSingleton(TaskScheduler.Default).AddSingleton(settings).BuildServiceProvider();
        var first = CreateProvider("first", "First");
        var provider = new Mock<ICommandProvider>();
        provider.SetupGet(item => item.Id).Returns("second");
        provider.SetupGet(item => item.DisplayName).Returns("Second");
        provider.Setup(item => item.TopLevelCommands()).Returns([]);
        var second = new CommandProviderWrapper(provider.Object, TaskScheduler.Default);
        var last = CreateProvider("last", "Last");
        var extensions = new Mock<IExtensionService>();
        extensions.Setup(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>())).ReturnsAsync([first, second, last]);
        using var manager = new TopLevelCommandManager(services, [extensions.Object]);
        await manager.LoadExternalProvidersAsync();
        var scheduler = new QueuedTaskScheduler();
        using var page = new SettingsExtensionsViewModel(manager, settings, scheduler);
        var rows = page.FilteredProviders;
        Assert.AreEqual(3, rows.Count);
        var retained = rows[0];
        var removed = rows[1];

        // Loading commands updates the ID on the same wrapper that the old row references.
        provider.SetupGet(item => item.Id).Returns(newId!);
        await manager.ReloadAllCommandsAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(newId, second.ProviderId);
        scheduler.ExecuteAllAvailable();

        var hasId = !string.IsNullOrWhiteSpace(newId);
        Assert.AreEqual(hasId ? 3 : 2, rows.Count);
        Assert.AreSame(retained, rows[0]);
        Assert.AreSame(first, rows[0].Provider);
        Assert.AreSame(last, rows[^1].Provider);
        if (hasId)
        {
            Assert.AreSame(second, rows[1].Provider);
            Assert.AreNotSame(removed, rows[1]);
        }

        removed.IsEnabled = false;
        Assert.IsTrue(removed.IsEnabled);
    }

    [TestMethod]
    public async Task ExtensionsPage_DisposeIgnoresQueuedAndFutureProviderChanges()
    {
        var settings = CreateSettingsService().Object;
        using var services = new ServiceCollection().AddSingleton(TaskScheduler.Default).AddSingleton(settings).BuildServiceProvider();
        var extensions = new Mock<IExtensionService>();
        extensions.Setup(service => service.LoadProvidersAsync(It.IsAny<CancellationToken>())).ReturnsAsync([CreateProvider("sample", "Sample Pages")]);
        using var manager = new TopLevelCommandManager(services, [extensions.Object]);
        var scheduler = new QueuedTaskScheduler();
        var page = new SettingsExtensionsViewModel(manager, settings, scheduler);
        await manager.LoadExternalProvidersAsync();
        Assert.IsTrue(scheduler.PendingCount > 0);

        page.Dispose();
        scheduler.ExecuteAllAvailable();
        Assert.AreEqual(0, page.FilteredProviders.Count);

        await manager.ReloadAllCommandsAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(0, scheduler.PendingCount);
    }

    private static CommandProviderWrapper CreateProvider(string id, string displayName)
    {
        var provider = new Mock<ICommandProvider>();
        provider.SetupGet(item => item.Id).Returns(id);
        provider.SetupGet(item => item.DisplayName).Returns(displayName);
        provider.Setup(item => item.TopLevelCommands()).Returns([]);
        return new CommandProviderWrapper(provider.Object, TaskScheduler.Default);
    }

    private static async Task WaitForProvidersChangedAsync(TopLevelCommandManager manager, Action action)
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (!manager.IsLoading && args.PropertyName is nameof(TopLevelCommandManager.CommandProviders) or nameof(TopLevelCommandManager.IsLoading))
            {
                changed.TrySetResult();
            }
        }

        manager.PropertyChanged += OnChanged;
        try
        {
            action();
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            manager.PropertyChanged -= OnChanged;
        }
    }

    private static Mock<ISettingsService> CreateSettingsService()
    {
        var settings = new SettingsModel { CompactMode = true, ShowQuickAccessShelf = false };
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

    private static SettingsViewModel CreateViewModel(ISettingsService settingsService, TaskScheduler scheduler)
    {
        // The console test host cannot activate the constructor's WinUI theme and timer dependencies.
        // Wire the settings event to the real handler without constructing those unrelated child view models.
        var viewModel = (SettingsViewModel)RuntimeHelpers.GetUninitializedObject(typeof(SettingsViewModel));
        typeof(SettingsViewModel).GetField("_settingsService", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(viewModel, settingsService);
        typeof(SettingsViewModel).GetField("_uiScheduler", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(viewModel, scheduler);
        typeof(SettingsViewModel).GetField("<CommandProviders>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(viewModel, new ObservableCollection<ProviderSettingsViewModel>());

        var handler = typeof(SettingsViewModel).GetMethod("SettingsService_SettingsChanged", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(handler);
        settingsService.SettingsChanged += handler.CreateDelegate<TypedEventHandler<ISettingsService, SettingsModel>>(viewModel);
        return viewModel;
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
}
