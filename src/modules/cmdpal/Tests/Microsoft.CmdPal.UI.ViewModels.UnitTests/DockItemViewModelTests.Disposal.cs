// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

public partial class DockItemViewModelTests
{
    public enum DisposalPoint
    {
        BeforeSetup,
        DuringPublication,
        DuringInitialization,
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DisposeDockReleasesAllSectionsAndSnapshotBands(bool unpinDuringEdit)
    {
        var scheduler = new QueuedTaskScheduler();
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(new SettingsModel());
        using var services = new ServiceCollection().AddSingleton(service.Object).AddSingleton<TaskScheduler>(scheduler).BuildServiceProvider();
        using var manager = new TopLevelCommandManager(services, []);
        using var dock = new DockViewModel(manager, DefaultContextMenuFactory.Instance, scheduler, service.Object);
        var fixtures = new[] { CreateBandFixture(id: "start"), CreateBandFixture(id: "center"), CreateBandFixture(id: "end") };
        try
        {
            dock.StartItems.Add(fixtures[0].Band);
            dock.CenterItems.Add(fixtures[1].Band);
            dock.EndItems.Add(fixtures[2].Band);
            var children = fixtures.Select(f => f.Band.Items.Single()).ToArray();
            if (unpinDuringEdit)
            {
                dock.SnapshotBandOrder();
                dock.UnpinBand(fixtures[0].Band);
            }

            dock.Dispose();
            dock.Dispose();

            Assert.IsEmpty(dock.StartItems);
            Assert.IsEmpty(dock.CenterItems);
            Assert.IsEmpty(dock.EndItems);
            foreach (var fixture in fixtures)
            {
                fixture.Scheduler.ExecuteUntil(() => fixture.Band.Items.Count == 0 && fixture.Page.ItemsChangedSubscriberCount == 0);
            }

            Assert.IsTrue(SpinWait.SpinUntil(() => children.All(c => c.Initialized.HasFlag(InitializedState.CleanedUp)), TimeSpan.FromSeconds(5)));
        }
        finally
        {
            foreach (var fixture in fixtures)
            {
                CleanupFixture(fixture);
            }
        }
    }

    [TestMethod]
    [DataRow(DisposalPoint.BeforeSetup)]
    [DataRow(DisposalPoint.DuringPublication)]
    [DataRow(DisposalPoint.DuringInitialization)]
    public void DisposeDockRejectsPendingSetupAndAllowsAReplacementDock(DisposalPoint point)
    {
        var scheduler = new QueuedTaskScheduler();
        var context = new TestPageContext(scheduler);
        var first = new TestDockPage(CreateItem("First")) { Id = "test.first", Name = "First" };
        var next = new TestDockPage(CreateItem("Next")) { Id = "test.next", Name = "Next" };
        var settings = new DockBandSettings { ProviderId = "test", CommandId = first.Id };
        var service = new Mock<ISettingsService>();
        service.SetupGet(s => s.Settings).Returns(new SettingsModel
        {
            DockSettings = new DockSettings { StartBands = [settings, settings with { CommandId = next.Id }], CenterBands = [], EndBands = [] },
        });
        using var services = new ServiceCollection().AddSingleton(service.Object).AddSingleton<TaskScheduler>(scheduler).BuildServiceProvider();
        using var manager = new TopLevelCommandManager(services, []);

        TopLevelViewModel AddBand(TestDockPage page)
        {
            var root = new CommandItemViewModel(new(new CommandItem(page)), new(context), DefaultContextMenuFactory.Instance);
            root.SlowInitializeProperties();
            var command = new TopLevelViewModel(root, TopLevelType.DockBand, CommandPaletteHost.Instance, CommandProviderContext.Empty, new(), services, DefaultContextMenuFactory.Instance);
            manager.DockBands.Add(command);
            return command;
        }

        var firstCommand = AddBand(first);
        var nextCommand = AddBand(next);
        using var dock = new DockViewModel(manager, DefaultContextMenuFactory.Instance, scheduler, service.Object);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        try
        {
            var publications = 0;
            dock.StartItems.CollectionChanged += (_, args) =>
            {
                if (args.Action == NotifyCollectionChangedAction.Add)
                {
                    publications++;
                    if (point == DisposalPoint.DuringPublication)
                    {
                        dock.Dispose();
                    }
                }
            };

            // Multiple listeners prevent clearing the collection inside its own notification.
            dock.StartItems.CollectionChanged += (_, _) => { };

            dock.InitializeBands();
            switch (point)
            {
                case DisposalPoint.BeforeSetup:
                    dock.Dispose();
                    scheduler.ExecuteAllAvailable();
                    Assert.AreEqual(0, publications);
                    break;
                case DisposalPoint.DuringPublication:
                    scheduler.ExecuteAllAvailable();
                    Assert.AreEqual(1, publications);
                    break;
                case DisposalPoint.DuringInitialization:
                    first.OnNextGetItems(() =>
                    {
                        entered.Set();
                        if (!release.Wait(TimeSpan.FromSeconds(5)))
                        {
                            throw new TimeoutException("Timed out waiting for dock disposal.");
                        }
                    });
                    scheduler.ExecuteAllAvailable();
                    Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(5)));
                    dock.Dispose();
                    release.Set();
                    scheduler.ExecuteUntil(() => first.ItemsChangedSubscriberCount == 0);
                    break;
            }

            Assert.IsEmpty(dock.StartItems);
            Assert.AreEqual(0, next.GetItemsCallCount);

            using var replacement = new DockViewModel(manager, DefaultContextMenuFactory.Instance, scheduler, service.Object);
            replacement.InitializeBands();
            scheduler.ExecuteUntil(() => replacement.StartItems.Count == 2 && replacement.StartItems.All(b => b.Items.Count == 1));
            Assert.AreEqual(1, next.GetItemsCallCount);
            Assert.AreEqual(1, first.ItemsChangedSubscriberCount);
            Assert.AreEqual(1, next.ItemsChangedSubscriberCount);
            replacement.Dispose();
            scheduler.ExecuteUntil(() => first.ItemsChangedSubscriberCount == 0 && next.ItemsChangedSubscriberCount == 0);
        }
        finally
        {
            release.Set();
            dock.Dispose();
            firstCommand.Cleanup();
            nextCommand.Cleanup();
            GC.KeepAlive(context);
        }
    }
}
