// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CmdPal.UI.ViewModels.Dock;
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
public partial class DockBandSmallContentTests
{
    [TestMethod]
    [DataRow(DockSize.Default, DockSide.Bottom, DockSide.Bottom, false)]
    [DataRow(DockSize.Compact, DockSide.Top, DockSide.Top, false)]
    [DataRow(DockSize.Large, DockSide.Top, DockSide.Top, true)]
    [DataRow(DockSize.Large, DockSide.Bottom, DockSide.Bottom, true)]
    [DataRow(DockSize.Large, DockSide.Left, DockSide.Left, false)]
    [DataRow(DockSize.Large, DockSide.Right, DockSide.Right, false)]
    [DataRow(DockSize.Large, DockSide.Top, DockSide.Left, false)]
    [DataRow(DockSize.Large, DockSide.Left, DockSide.Top, true)]
    public async Task SmallContent_DockUsesEffectiveSizeAndMonitorSide(DockSize size, DockSide globalSide, DockSide effectiveSide, bool expectedCard)
    {
        var context = new TestPageContext();
        var dockSettings = new DockSettings
        {
            DockSize = size,
            Side = globalSide,
            StartBands = ImmutableList.Create(new DockBandSettings { ProviderId = "test", CommandId = "test.page" }),
            CenterBands = [],
            EndBands = [],
            MonitorConfigs = ImmutableList.Create(new DockMonitorConfig { MonitorDeviceId = "test-monitor", Side = effectiveSide }),
        };
        var settings = new Mock<ISettingsService>();
        settings.SetupGet(service => service.Settings).Returns(new SettingsModel { DockSettings = dockSettings });
        using var services = new ServiceCollection()
            .AddSingleton(settings.Object)
            .AddSingleton(context.Scheduler)
            .BuildServiceProvider();
        using var manager = new TopLevelCommandManager(services, []);
        var form = new TrackingFormContent();
        var provider = new TestSmallContentProvider((_, _) => form);
        var page = new TestListPage();
        var root = CreateRoot(new ListItem(page) { SmallContentProvider = provider }, context);
        var topLevel = new TopLevelViewModel(
            root,
            TopLevelType.DockBand,
            CommandPaletteHost.Instance,
            context.ProviderContext,
            new(),
            services,
            DefaultContextMenuFactory.Instance);
        manager.DockBands.Add(topLevel);
        using var dock = new DockViewModel(
            manager,
            DefaultContextMenuFactory.Instance,
            context.Scheduler,
            settings.Object,
            globalSide == effectiveSide ? null : "test-monitor");
        try
        {
            dock.InitializeBands();
            var band = await WaitForBand(dock);
            Assert.AreEqual(expectedCard, band.Items[0].HasSmallContent);
            Assert.AreEqual(expectedCard ? 1 : 0, provider.Requests);
            Assert.AreEqual(expectedCard ? 0 : 1, page.GetItemsCalls);

            if (expectedCard)
            {
                dock.UpdateSettings(dockSettings with { DockSize = DockSize.Default });
                band = await WaitForBand(dock);
                Assert.IsFalse(band.Items[0].HasSmallContent);
                Assert.AreEqual(1, provider.Requests);
                Assert.AreEqual(1, page.GetItemsCalls);
                await WaitForCleanup(form);
            }
        }
        finally
        {
            dock.Dispose();
            topLevel.Cleanup();
            await WaitForCleanup(form);
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task SmallContent_NonListCommandRetainsButtonFallback(bool useSmallContent)
    {
        var form = new TrackingFormContent();
        var provider = new TestSmallContentProvider((_, _) => form);
        var item = new ListItem(new NoOpCommand()) { SmallContentProvider = provider, Title = "Pinned command" };
        var context = new TestPageContext();
        var root = CreateRoot(item, context);
        var band = CreateBand(root, context, useSmallContent);
        try
        {
            band.InitializeProperties();

            Assert.HasCount(1, band.Items);
            Assert.AreEqual(useSmallContent, band.Items[0].HasSmallContent);
            Assert.AreEqual("Pinned command", band.Items[0].Title);
            Assert.AreEqual(useSmallContent ? 1 : 0, provider.Requests);
        }
        finally
        {
            band.SafeCleanup();
            root.SafeCleanup();
            await WaitForCleanup(form);
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    [DataRow("save")]
    [DataRow("discard")]
    [DataRow("dispose")]
    [DataRow("unpin")]
    public async Task SmallContent_EditSessionReleasesOnlyUnretainedCards(string action)
    {
        var context = new TestPageContext();
        var settings = new Mock<ISettingsService>();
        settings.SetupGet(service => service.Settings).Returns(new SettingsModel
        {
            DockSettings = new DockSettings
            {
                StartBands = ImmutableList.Create(new DockBandSettings { ProviderId = "test", CommandId = "test.page" }),
                CenterBands = [],
                EndBands = [],
            },
        });
        using var services = new ServiceCollection()
            .AddSingleton(settings.Object)
            .AddSingleton(context.Scheduler)
            .BuildServiceProvider();
        using var manager = new TopLevelCommandManager(services, []);
        using var dock = new DockViewModel(manager, DefaultContextMenuFactory.Instance, context.Scheduler, settings.Object);
        var form = new TrackingFormContent();
        var provider = new TestSmallContentProvider((_, _) => form);
        var root = CreateRoot(new ListItem(new TestListPage()) { SmallContentProvider = provider }, context);
        var band = CreateBand(root, context, true);
        try
        {
            band.InitializeProperties();
            dock.StartItems.Add(band);
            Assert.AreEqual(1, form.SubscriberCount);

            if (action != "unpin")
            {
                dock.SnapshotBandOrder();
            }

            dock.UnpinBand(band);
            if (action != "unpin")
            {
                Assert.AreEqual(1, form.SubscriberCount, "Discard must be able to restore a removed card.");
            }

            switch (action)
            {
                case "save":
                    dock.SaveBandOrder();
                    break;
                case "discard":
                    dock.RestoreBandOrder();
                    Assert.AreSame(band, dock.StartItems[0]);
                    Assert.AreEqual(1, form.SubscriberCount);
                    dock.Dispose();
                    break;
                case "dispose":
                    dock.Dispose();
                    break;
            }

            await WaitForCleanup(form);
        }
        finally
        {
            dock.Dispose();
            band.SafeCleanup();
            root.SafeCleanup();
            await WaitForCleanup(form);
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task SmallContent_ReplacesPinnedListBandOnlyWhenEnabled(bool useSmallContent)
    {
        var page = new TestListPage();
        var form = new TrackingFormContent();
        var provider = new TestSmallContentProvider((_, _) => form);
        var item = new ListItem(page) { SmallContentProvider = provider };
        var context = new TestPageContext();
        var root = CreateRoot(item, context);
        var band = CreateBand(root, context, useSmallContent);
        try
        {
            band.InitializeProperties();

            Assert.HasCount(1, band.Items);
            Assert.AreEqual(useSmallContent, band.Items[0].HasSmallContent);
            Assert.AreEqual(useSmallContent ? 1 : 0, provider.Requests);
            Assert.AreEqual(useSmallContent ? 0 : 1, page.GetItemsCalls);
            Assert.AreEqual(useSmallContent ? 1 : 0, form.SubscriberCount);
            if (useSmallContent)
            {
                Assert.AreSame(item, provider.LastItem);
                Assert.AreSame(item, band.Items[0].Model.Unsafe);
                Assert.AreEqual(new Size(336, 64), provider.LastSize);
                Assert.AreSame(context.ExtensionHost, band.Items[0].SmallContent?.ExtensionHost);
                Assert.AreSame(context.ProviderContext, band.Items[0].SmallContent?.ProviderContext);
                Assert.IsTrue(band.Items[0].CanOpenContextMenu);
                Assert.IsNotNull(band.Items[0].SmallContent);
                Assert.HasCount(1, band.Items[0].SmallContent!.Content);
            }
        }
        finally
        {
            band.SafeCleanup();
            root.SafeCleanup();
            await WaitForCleanup(form);
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    [DataRow("missing")]
    [DataRow("null")]
    [DataRow("unsupported")]
    [DataRow("failure")]
    public void SmallContent_UnavailableContentPreservesExpandedBand(string kind)
    {
        var page = new TestListPage();
        var provider = new TestSmallContentProvider((_, _) => kind switch
        {
            "null" => null,
            "unsupported" => new UnsupportedContent(),
            _ => throw new InvalidOperationException("Small content failed."),
        });
        var item = new ListItem(page) { SmallContentProvider = kind == "missing" ? null : provider };
        var context = new TestPageContext();
        var root = CreateRoot(item, context);
        var band = CreateBand(root, context, true);
        try
        {
            band.InitializeProperties();

            Assert.HasCount(1, band.Items);
            Assert.IsFalse(band.Items[0].HasSmallContent);
            Assert.AreEqual("Ordinary button", band.Items[0].Title);
            Assert.AreEqual(1, page.GetItemsCalls);
            Assert.AreEqual(kind == "missing" ? 0 : 1, provider.Requests);
        }
        finally
        {
            band.SafeCleanup();
            root.SafeCleanup();
            GC.KeepAlive(context);
        }
    }

    [TestMethod]
    public async Task SmallContent_CleanupDuringRequestDoesNotPublishOrSubscribe()
    {
        using var requestStarted = new ManualResetEventSlim();
        using var releaseRequest = new ManualResetEventSlim();
        var page = new TestListPage();
        var form = new TrackingFormContent();
        var provider = new TestSmallContentProvider((_, _) =>
        {
            requestStarted.Set();
            Assert.IsTrue(releaseRequest.Wait(TimeSpan.FromSeconds(5)));
            return form;
        });
        var context = new TestPageContext();
        var root = CreateRoot(new ListItem(page) { SmallContentProvider = provider }, context);
        var band = CreateBand(root, context, true);
        var initialization = Task.Run(band.InitializeProperties);
        try
        {
            Assert.IsTrue(requestStarted.Wait(TimeSpan.FromSeconds(5)));
            band.SafeCleanup();
            band.SafeCleanup();
        }
        finally
        {
            releaseRequest.Set();
            await initialization.WaitAsync(TimeSpan.FromSeconds(5));
            band.SafeCleanup();
            root.SafeCleanup();
            await WaitForCleanup(form);
            GC.KeepAlive(context);
        }

        Assert.HasCount(0, band.Items);
        Assert.AreEqual(0, form.SubscriberCount);
        Assert.AreEqual(0, page.GetItemsCalls);
    }

    private static CommandItemViewModel CreateRoot(ICommandItem item, TestPageContext context)
    {
        var root = new CommandItemViewModel(new(item), new(context), DefaultContextMenuFactory.Instance);
        root.SlowInitializeProperties();
        return root;
    }

    private static DockBandViewModel CreateBand(CommandItemViewModel root, TestPageContext context, bool useSmallContent)
    {
        var settings = new Mock<ISettingsService>();
        settings.SetupGet(service => service.Settings).Returns(new SettingsModel());
        return new(
            root,
            new(context),
            new() { ProviderId = "test", CommandId = "test.page" },
            settings.Object,
            DefaultContextMenuFactory.Instance,
            useSmallContent);
    }

    private static async Task WaitForCleanup(TrackingFormContent content)
    {
        for (var attempt = 0; attempt < 100 && content.SubscriberCount != 0; attempt++)
        {
            await Task.Delay(20);
        }

        Assert.AreEqual(0, content.SubscriberCount, "Live content subscriptions must be released when the band is removed.");
    }

    private static async Task<DockBandViewModel> WaitForBand(DockViewModel dock)
    {
        for (var attempt = 0; attempt < 250; attempt++)
        {
            if (dock.StartItems.Count == 1 && dock.StartItems[0].Items.Count == 1)
            {
                return dock.StartItems[0];
            }

            await Task.Delay(20);
        }

        throw new AssertFailedException("Dock band initialization did not complete.");
    }

    private sealed class ImmediateTaskScheduler : TaskScheduler
    {
        protected override IEnumerable<Task> GetScheduledTasks() => [];

        protected override void QueueTask(Task task) => TryExecuteTask(task);

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => TryExecuteTask(task);
    }

    private sealed partial class TestHost : AppExtensionHost
    {
        public override string? GetExtensionDisplayName() => "Dock card test";
    }

    private sealed class TestPageContext : IPageContext, ICommandContextSource
    {
        public TaskScheduler Scheduler { get; } = new ImmediateTaskScheduler();

        public ICommandProviderContext ProviderContext => CommandProviderContext.Empty;

        public AppExtensionHost ExtensionHost { get; } = new TestHost();

        public void ShowException(Exception ex, string? extensionHint = null) =>
            throw new AssertFailedException($"Unexpected error: {ex}");
    }

    private sealed partial class TestListPage : ListPage
    {
        public int GetItemsCalls { get; private set; }

        public TestListPage()
        {
            Id = "test.page";
            Name = "Open page";
        }

        public override IListItem[] GetItems()
        {
            GetItemsCalls++;
            return [new ListItem(new NoOpCommand()) { Title = "Ordinary button" }];
        }
    }

    private sealed partial class TestSmallContentProvider(Func<ICommandItem, Size, IContent?> create) : ISmallContentProvider
    {
        public int Requests { get; private set; }

        public ICommandItem? LastItem { get; private set; }

        public Size LastSize { get; private set; }

        public IContent? GetSmallContent(ICommandItem item, Size availableSize)
        {
            Requests++;
            LastItem = item;
            LastSize = availableSize;
            return create(item, availableSize);
        }
    }

    private sealed partial class UnsupportedContent : BaseObservable, IContent
    {
    }

    private sealed partial class TrackingFormContent : IFormContent
    {
        private int _subscriberCount;
        private TypedEventHandler<object, IPropChangedEventArgs>? _propChanged;

        public int SubscriberCount => Volatile.Read(ref _subscriberCount);

        public string TemplateJson => """{"type":"AdaptiveCard","version":"1.5","body":[]}""";

        public string DataJson => "{}";

        public string StateJson => "{}";

        public event TypedEventHandler<object, IPropChangedEventArgs> PropChanged
        {
            add
            {
                _propChanged += value;
                Interlocked.Increment(ref _subscriberCount);
            }

            remove
            {
                _propChanged -= value;
                Interlocked.Decrement(ref _subscriberCount);
            }
        }

        public ICommandResult SubmitForm(string inputs, string data) => CommandResult.KeepOpen();
    }
}
