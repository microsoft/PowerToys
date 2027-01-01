// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public sealed partial class DockLabelPersistenceTests
{
    private const string CommandId = "test.dock.labels";
    private const string ProviderId = "test";
    private const string MonitorId = "test-monitor";

    public enum PinTiming
    {
        PinAndReplaceBeforeEdit,
        PinBeforeEdit,
        PinDuringEdit,
    }

    private sealed class TestSettingsService(SettingsModel settings) : ISettingsService
    {
        public SettingsModel Settings { get; private set; } = settings;

        public event TypedEventHandler<ISettingsService, SettingsModel>? SettingsChanged;

        public void Reset(SettingsModel settings)
        {
            Settings = settings;
        }

        public void Save(bool hotReload = true)
        {
            UpdateSettings(settings => settings, hotReload);
        }

        public void UpdateSettings(Func<SettingsModel, SettingsModel> transform, bool hotReload = true)
        {
            Settings = transform(Settings);
            if (hotReload)
            {
                SettingsChanged?.Invoke(this, Settings);
            }
        }
    }

    private sealed class TestPageContext : IPageContext
    {
        public TaskScheduler Scheduler => TaskScheduler.Default;

        public ICommandProviderContext ProviderContext => CommandProviderContext.Empty;

        public void ShowException(Exception ex, string? extensionHint = null)
        {
            throw new AssertFailedException($"Unexpected exception from view model: {ex}");
        }
    }

    private sealed partial class TestListPage : ListPage
    {
        internal TaskCompletionSource Loaded { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override IListItem[] GetItems()
        {
            Loaded.TrySetResult();
            return [];
        }
    }

    [TestMethod]
    [DataRow(true, false, false)]
    [DataRow(true, false, true)]
    [DataRow(true, true, false)]
    [DataRow(false, true, true)]
    [DataRow(false, true, false)]
    [DataRow(false, false, true)]
    public void SaveBandOrder_NewBandPersistsLabelVisibility(
        bool defaultVisibility,
        bool showTitles,
        bool showSubtitles)
    {
        var pendingBand = CreateBandSettings();
        var localDockSettings = CreateDockSettings(defaultVisibility, ImmutableList.Create(pendingBand));
        var settingsService = new TestSettingsService(new SettingsModel { DockSettings = localDockSettings });

        using var serviceProvider = CreateServiceProvider(settingsService);
        using var commandManager = new TopLevelCommandManager(serviceProvider, []);
        using var dock = new DockViewModel(
            commandManager,
            DefaultContextMenuFactory.Instance,
            TaskScheduler.Default,
            settingsService);

        settingsService.Reset(new SettingsModel
        {
            DockSettings = CreateDockSettings(defaultVisibility, ImmutableList<DockBandSettings>.Empty),
        });
        dock.SnapshotBandOrder();

        var (band, root, context) = CreateBandViewModel(pendingBand, settingsService);
        try
        {
            dock.StartItems.Add(band);
            band.SnapshotShowLabels();
            band.ShowTitles = showTitles;
            band.ShowSubtitles = showSubtitles;

            dock.SaveBandOrder();
            settingsService.UpdateSettings(settings => settings with { ShowAppDetails = !settings.ShowAppDetails });

            var savedBand = settingsService.Settings.DockSettings.StartBands.Single();
            Assert.AreEqual(showTitles, savedBand.ShowTitles);
            Assert.AreEqual(showSubtitles, savedBand.ShowSubtitles);
            Assert.AreEqual(showTitles, savedBand.ResolveShowTitles(defaultVisibility));
            Assert.AreEqual(showSubtitles, savedBand.ResolveShowSubtitles(defaultVisibility));
        }
        finally
        {
            band.SafeCleanup();
            root.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    public void SaveBandOrder_ExistingBandUsesLatestPersistedLabelVisibility()
    {
        var staleBand = CreateBandSettings(showTitles: false, showSubtitles: false);
        var localDockSettings = CreateDockSettings(true, ImmutableList.Create(staleBand));
        var settingsService = new TestSettingsService(new SettingsModel { DockSettings = localDockSettings });

        using var serviceProvider = CreateServiceProvider(settingsService);
        using var commandManager = new TopLevelCommandManager(serviceProvider, []);
        using var dock = new DockViewModel(
            commandManager,
            DefaultContextMenuFactory.Instance,
            TaskScheduler.Default,
            settingsService);

        var (band, root, context) = CreateBandViewModel(staleBand, settingsService);
        try
        {
            dock.StartItems.Add(band);
            settingsService.Reset(new SettingsModel
            {
                DockSettings = CreateDockSettings(
                    true,
                    ImmutableList.Create(CreateBandSettings(showTitles: true, showSubtitles: false))),
            });

            dock.SnapshotBandOrder();
            dock.SaveBandOrder();

            var savedBand = settingsService.Settings.DockSettings.StartBands.Single();
            Assert.AreEqual(true, savedBand.ShowTitles);
            Assert.AreEqual(false, savedBand.ShowSubtitles);
        }
        finally
        {
            band.SafeCleanup();
            root.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    public void SaveBandOrder_NewBandPersistsLabelVisibilityForCustomizedMonitor()
    {
        var pendingBand = CreateBandSettings();
        var localDockSettings = CreateDockSettings(
            true,
            ImmutableList<DockBandSettings>.Empty,
            CreateMonitorConfig(ImmutableList.Create(pendingBand)));
        var settingsService = new TestSettingsService(new SettingsModel { DockSettings = localDockSettings });

        using var serviceProvider = CreateServiceProvider(settingsService);
        using var commandManager = new TopLevelCommandManager(serviceProvider, []);
        using var dock = new DockViewModel(
            commandManager,
            DefaultContextMenuFactory.Instance,
            TaskScheduler.Default,
            settingsService,
            MonitorId);

        settingsService.Reset(new SettingsModel
        {
            DockSettings = CreateDockSettings(
                true,
                ImmutableList<DockBandSettings>.Empty,
                CreateMonitorConfig(ImmutableList<DockBandSettings>.Empty)),
        });
        dock.SnapshotBandOrder();

        var (band, root, context) = CreateBandViewModel(pendingBand, settingsService);
        try
        {
            dock.StartItems.Add(band);
            band.SnapshotShowLabels();
            band.ShowTitles = false;
            band.ShowSubtitles = false;

            dock.SaveBandOrder();

            var monitor = settingsService.Settings.DockSettings.MonitorConfigs.Single();
            var savedBand = monitor.StartBands!.Single();
            Assert.AreEqual(false, savedBand.ShowTitles);
            Assert.AreEqual(false, savedBand.ShowSubtitles);
        }
        finally
        {
            band.SafeCleanup();
            root.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public async Task BandLoadingDuringEditCannotBePinnedTwice(bool crossMonitor, bool pinBeforeEdit)
    {
        var pin = CreateBandSettings(showTitles: false);
        var service = new TestSettingsService(new SettingsModel { DockSettings = CreateDockSettings(true, pinBeforeEdit ? [] : [pin]) });
        using var services = CreateServiceProvider(service);
        using var manager = new TopLevelCommandManager(services, []);
        var ui = new TaskFactory(new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);
        using var dock = new DockViewModel(manager, DefaultContextMenuFactory.Instance, ui.Scheduler!, service);
        var context = new TestPageContext();
        var page = new TestListPage { Id = CommandId, Name = "Late band" };
        var item = new CommandItemViewModel(new(new CommandItem(page)), new(context), DefaultContextMenuFactory.Instance);
        item.SlowInitializeProperties();
        var band = new TopLevelViewModel(item, TopLevelType.DockBand, CommandPaletteHost.Instance, CommandProviderContext.Empty, new(), services, DefaultContextMenuFactory.Instance);
        try
        {
            dock.InitializeBands();
            await ui.StartNew(() =>
            {
                if (pinBeforeEdit)
                {
                    // The pin is saved before the provider reloads its bands.
                    service.UpdateSettings(s => s with { DockSettings = CreateDockSettings(true, [pin]) }, hotReload: false);
                }

                dock.SnapshotBandOrder();
                manager.DockBands.Add(band);
            });

            await ui.StartNew(() =>
            {
                Assert.IsEmpty(dock.StartItems);
                var available = dock.GetAvailableBandsToAdd().ToArray();
                if (crossMonitor)
                {
                    dock.AcceptBandFromMonitor(CommandId, DockPinSide.End, 0);
                }
                else
                {
                    dock.AddBandToSection(band, DockPinSide.End);
                }

                dock.SaveBandOrder();
                Assert.IsEmpty(service.Settings.DockSettings.CenterBands);
                Assert.IsEmpty(service.Settings.DockSettings.EndBands);
                Assert.AreEqual(pin, service.Settings.DockSettings.StartBands.Single());
                Assert.IsEmpty(available);

                dock.SnapshotBandOrder();
                dock.UnpinBand(dock.StartItems.Single());
                Assert.AreSame(band, dock.GetAvailableBandsToAdd().Single());
                dock.AddBandToSection(band, DockPinSide.End);
                Assert.AreEqual(CommandId, dock.EndItems.Single().Id);
                Assert.IsEmpty(dock.GetAvailableBandsToAdd());
                dock.RestoreBandOrder();
                Assert.AreEqual(CommandId, dock.StartItems.Single().Id);
                Assert.IsEmpty(dock.EndItems);
            });
        }
        finally
        {
            band.Cleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    [DataRow(true, PinTiming.PinAndReplaceBeforeEdit)]
    [DataRow(false, PinTiming.PinAndReplaceBeforeEdit)]
    [DataRow(true, PinTiming.PinBeforeEdit)]
    [DataRow(false, PinTiming.PinBeforeEdit)]
    [DataRow(true, PinTiming.PinDuringEdit)]
    [DataRow(false, PinTiming.PinDuringEdit)]
    public async Task ExternalPinSurvivesBandReplacementAndEditing(bool save, PinTiming timing)
    {
        var context = new TestPageContext();
        var oldPage = new TestListPage { Id = CommandId, Name = "Old" };
        var newPage = new TestListPage { Id = CommandId, Name = "New" };
        var pinnedPage = new TestListPage { Id = "test.dock.pinned", Name = "Pinned" };
        var service = new TestSettingsService(new SettingsModel { DockSettings = CreateDockSettings(true, [CreateBandSettings()]) });
        using var services = CreateServiceProvider(service);
        using var manager = new TopLevelCommandManager(services, []);
        var ui = new TaskFactory(new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);

        TopLevelViewModel CreateBand(TestListPage page)
        {
            var item = new CommandItemViewModel(new(new CommandItem(page)), new(context), DefaultContextMenuFactory.Instance);
            item.SlowInitializeProperties();
            return new TopLevelViewModel(item, TopLevelType.DockBand, CommandPaletteHost.Instance, CommandProviderContext.Empty, new(), services, DefaultContextMenuFactory.Instance);
        }

        var oldBand = CreateBand(oldPage);
        var newBand = CreateBand(newPage);
        var pinnedBand = CreateBand(pinnedPage);
        manager.DockBands.Add(oldBand);
        using var dock = new DockViewModel(manager, DefaultContextMenuFactory.Instance, ui.Scheduler!, service);
        try
        {
            dock.InitializeBands();
            await oldPage.Loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var editing = await ui.StartNew(() =>
            {
                if (timing == PinTiming.PinDuringEdit)
                {
                    dock.SnapshotBandOrder();
                    dock.StartItems.Single().ShowTitles = false;
                }

                // Pinning saves settings before the provider reloads its bands.
                var pin = CreateBandSettings() with { CommandId = pinnedPage.Id };
                service.UpdateSettings(
                    s => s with
                    {
                        DockSettings = s.DockSettings with { StartBands = s.DockSettings.StartBands.Add(pin) },
                    },
                    hotReload: false);

                if (timing == PinTiming.PinAndReplaceBeforeEdit)
                {
                    manager.DockBands.ReplaceWith([newBand, pinnedBand]);
                }

                if (timing != PinTiming.PinDuringEdit)
                {
                    dock.SnapshotBandOrder();
                }

                var current = dock.StartItems[0];
                if (timing != PinTiming.PinAndReplaceBeforeEdit)
                {
                    manager.DockBands.ReplaceWith([newBand, pinnedBand]);
                }

                return current;
            });

            // Let the queued provider refresh run before completing the edit.
            await ui.StartNew(() =>
            {
                Assert.AreSame(editing, dock.StartItems[0]);
                if (timing == PinTiming.PinDuringEdit)
                {
                    Assert.IsFalse(editing.ShowTitles);
                }

                Assert.IsEmpty(dock.GetAvailableBandsToAdd());
                if (timing == PinTiming.PinAndReplaceBeforeEdit)
                {
                    Assert.AreEqual(pinnedPage.Id, dock.StartItems[1].Id);
                }

                if (save)
                {
                    dock.SaveBandOrder();
                }
                else
                {
                    dock.RestoreBandOrder();
                }
            });

            await newPage.Loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await pinnedPage.Loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var saved = service.Settings.DockSettings.StartBands;
            Assert.HasCount(2, saved);
            Assert.AreEqual(newPage.Id, saved[0].CommandId);
            Assert.AreEqual(pinnedPage.Id, saved[1].CommandId);
            Assert.HasCount(2, dock.StartItems);
            Assert.AreEqual(newPage.Id, dock.StartItems[0].Id);
            Assert.AreEqual(!save || timing != PinTiming.PinDuringEdit, dock.StartItems[0].ShowTitles);
            Assert.AreEqual(pinnedPage.Id, dock.StartItems[1].Id);
        }
        finally
        {
            dock.Dispose();
            oldBand.Cleanup();
            newBand.Cleanup();
            pinnedBand.Cleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void SaveBandOrderMergesExternalPinAndUnpinWithLocalMove(bool customized, bool forkDuringEdit)
    {
        var moved = CreateBandSettings();
        var removed = moved with { CommandId = "test.removed" };
        var added = moved with { CommandId = "test.added", ShowTitles = false };
        var original = ImmutableList.Create(moved, removed);
        var layout = customized
            ? CreateDockSettings(true, [], CreateMonitorConfig(original))
            : CreateDockSettings(true, original, new DockMonitorConfig { MonitorDeviceId = MonitorId });
        var service = new TestSettingsService(new SettingsModel { DockSettings = layout });
        using var services = CreateServiceProvider(service);
        using var manager = new TopLevelCommandManager(services, []);
        using var dock = new DockViewModel(manager, DefaultContextMenuFactory.Instance, TaskScheduler.Default, service, MonitorId);
        var (band, root, context) = CreateBandViewModel(moved, service);
        try
        {
            dock.StartItems.Add(band);
            dock.SnapshotBandOrder();
            dock.MoveBandWithoutSaving(band, DockPinSide.End, 0);

            var updated = moved with { ShowSubtitles = true };
            var current = customized
                ? layout with { MonitorConfigs = [CreateMonitorConfig([updated]) with { CenterBands = [added] }] }
                : layout with { StartBands = [updated], CenterBands = [added] };
            service.Reset(new SettingsModel { DockSettings = current });
            if (forkDuringEdit)
            {
                Assert.IsTrue(dock.EnsureMonitorForked());
                var forked = service.Settings.DockSettings.MonitorConfigs.Single();
                Assert.AreEqual(updated, forked.StartBands!.Single());
                Assert.IsEmpty(forked.EndBands!);
            }

            dock.SaveBandOrder();

            var saved = service.Settings.DockSettings;
            var monitor = saved.MonitorConfigs.Single();
            Assert.AreEqual(customized || forkDuringEdit, monitor.IsCustomized);
            Assert.IsEmpty(monitor.ResolveStartBands(saved.StartBands));
            Assert.AreEqual(added, monitor.ResolveCenterBands(saved.CenterBands).Single());
            Assert.AreEqual(updated, monitor.ResolveEndBands(saved.EndBands).Single());
            if (monitor.IsCustomized)
            {
                CollectionAssert.AreEqual(current.StartBands.ToArray(), saved.StartBands.ToArray());
                CollectionAssert.AreEqual(current.CenterBands.ToArray(), saved.CenterBands.ToArray());
                Assert.IsEmpty(saved.EndBands);
            }
        }
        finally
        {
            band.SafeCleanup();
            root.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    private static ServiceProvider CreateServiceProvider(ISettingsService settingsService)
    {
        return new ServiceCollection()
            .AddSingleton(settingsService)
            .AddSingleton<TaskScheduler>(TaskScheduler.Default)
            .BuildServiceProvider();
    }

    private static DockSettings CreateDockSettings(
        bool showLabels,
        ImmutableList<DockBandSettings> startBands,
        DockMonitorConfig? monitorConfig = null)
    {
        return new DockSettings
        {
            ShowLabels = showLabels,
            StartBands = startBands,
            CenterBands = ImmutableList<DockBandSettings>.Empty,
            EndBands = ImmutableList<DockBandSettings>.Empty,
            MonitorConfigs = monitorConfig is null
                ? ImmutableList<DockMonitorConfig>.Empty
                : ImmutableList.Create(monitorConfig),
        };
    }

    private static DockMonitorConfig CreateMonitorConfig(ImmutableList<DockBandSettings> startBands)
    {
        return new DockMonitorConfig
        {
            MonitorDeviceId = MonitorId,
            IsCustomized = true,
            StartBands = startBands,
            CenterBands = ImmutableList<DockBandSettings>.Empty,
            EndBands = ImmutableList<DockBandSettings>.Empty,
        };
    }

    private static DockBandSettings CreateBandSettings(bool? showTitles = null, bool? showSubtitles = null)
    {
        return new DockBandSettings
        {
            ProviderId = ProviderId,
            CommandId = CommandId,
            ShowTitles = showTitles,
            ShowSubtitles = showSubtitles,
        };
    }

    private static (DockBandViewModel Band, CommandItemViewModel Root, TestPageContext Context) CreateBandViewModel(
        DockBandSettings settings,
        ISettingsService settingsService)
    {
        var context = new TestPageContext();
        var page = new TestListPage
        {
            Id = CommandId,
            Name = "Label persistence test",
            Title = "Label persistence test",
        };
        var root = new CommandItemViewModel(
            new(new CommandItem(page) { Title = page.Title }),
            new WeakReference<IPageContext>(context),
            DefaultContextMenuFactory.Instance);
        root.SlowInitializeProperties();

        return (
            new DockBandViewModel(
                root,
                new WeakReference<IPageContext>(context),
                settings,
                settingsService,
                DefaultContextMenuFactory.Instance),
            root,
            context);
    }
}
