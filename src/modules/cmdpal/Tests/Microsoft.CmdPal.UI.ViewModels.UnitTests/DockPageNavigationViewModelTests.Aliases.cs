// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.Common.Text;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.MainPage;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.ViewModels.Messages;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

public sealed partial class DockPageNavigationViewModelTests
{
    [TestMethod]
    [DoNotParallelize]
    [DataRow(true, true, DisplayName = "Dock flyout - direct alias")]
    [DataRow(true, false, DisplayName = "Dock flyout - alias followed by space")]
    [DataRow(false, true, DisplayName = "Main palette - direct alias")]
    [DataRow(false, false, DisplayName = "Main palette - alias followed by space")]
    public async Task HomeAlias_NavigatesInTheOriginatingHost(bool fromDock, bool direct)
    {
        await using var test = new AliasTestContext(direct, initialSearchText: "previous");
        using var dock = CreateNavigation(NewRoute());
        var dockHome = await test.OpenDockAsync(dock);
        var source = fromDock ? dockHome : test.Palette;
        var other = fromDock ? test.Palette : dockHome;
        var searchCleared = false;
        source.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ListViewModel.SearchText) && source.SearchText.Length == 0)
            {
                searchCleared = true;
            }
        };

        if (!direct)
        {
            source.SearchTextBox = "file";
            await WaitUntilAsync(() => test.Home.SearchText == "file");
            Assert.IsFalse(test.Invocation.IsCompleted);
        }

        source.SearchTextBox = direct ? "=" : "file ";
        var message = await test.Invocation.WaitAsync(WaitTimeout);
        Assert.AreSame(source, message.Context?.Page);
        Assert.AreSame(test.Command, message.CommandContext);
        Assert.AreSame(test.Target, message.Command.Model.Unsafe);
        Assert.IsFalse(test.GlobalClear);
        Assert.IsTrue(searchCleared);
        Assert.AreEqual("previous", other.SearchText);
        Assert.AreEqual(string.Empty, source.SearchTextBox);
        Assert.AreEqual(string.Empty, source.SearchText);
        Assert.AreEqual(string.Empty, test.Home.SearchText);

        if (fromDock)
        {
            Assert.AreEqual(dock.Route, message.DockRoute);
            Assert.IsTrue(await dock.NavigateAsync(message));
            Assert.AreEqual(test.Target.Id, dock.CurrentPage!.Id);
            Assert.IsTrue(await dock.GoBackAsync());
            Assert.AreSame(dockHome, dock.CurrentPage);
            test.Root.Verify(service => service.OnPerformCommand(test.Command, true, test.Host), Times.Never);
            Assert.AreSame(test.Palette, test.Shell.CurrentPage);
        }
        else
        {
            Assert.IsNull(message.DockRoute);
            await WaitUntilAsync(() => test.Shell.CurrentPage.Id == test.Target.Id);
            test.Root.Verify(service => service.OnPerformCommand(test.Command, true, test.Host), Times.Once);
            Assert.AreSame(dockHome, dock.CurrentPage);
        }
    }

    [TestMethod]
    [DoNotParallelize]
    [DataRow(false, DisplayName = "Reopen the main palette on the retained home page")]
    [DataRow(true, DisplayName = "Reopen on a subpage and go Back to the retained home page")]
    public async Task HomeAlias_ReopeningPaletteRestoresRetainedQueryAndFilteredResults(bool returnFromSubpage)
    {
        await using var test = new AliasTestContext();
        var match = test.AddCommand(new ListPage { Id = "test.alpha", Name = "Alpha report" });
        var palette = test.Palette;
        await WaitForResultsAsync(palette, () => palette.SearchTextBox = "alpha", match);
        if (returnFromSubpage)
        {
            test.Shell.CurrentPage = test.Shell.NullPage;
        }

        WeakReferenceMessenger.Default.Send(new WindowHiddenMessage());

        using (var dock = CreateNavigation(NewRoute()))
        {
            var dockHome = await test.OpenDockAsync(dock);
            await WaitForResultsAsync(returnFromSubpage ? dockHome : palette, () => dockHome.SearchTextBox = "=", test.Command, match);
            Assert.AreEqual("alpha", palette.SearchTextBox);
            var message = await test.Invocation.WaitAsync(WaitTimeout);
            Assert.IsTrue(await dock.NavigateAsync(message));
            Assert.AreEqual(test.Target.Id, dock.CurrentPage!.Id);
        }

        // The visible shell restores the current page, then the retained home page on Back.
        if (returnFromSubpage)
        {
            test.Shell.RestoreHomeSearch();
            test.Shell.CurrentPage = palette;
            test.Shell.OnNavigatedHome();
        }

        await WaitForResultsAsync(palette, test.Shell.RestoreHomeSearch, match);
        Assert.AreSame(palette, test.Shell.CurrentPage);
        Assert.AreEqual("alpha", palette.SearchTextBox);
        Assert.AreEqual("alpha", test.Home.SearchText);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task HomeAlias_ShowingVisiblePaletteDoesNotCancelPendingAlias()
    {
        await using var test = new AliasTestContext();

        // Run both requests before the queued filter can start.
        await test.Home.FilterTaskFactory.StartNew(() =>
        {
            test.Palette.SearchTextBox = "=";
            WeakReferenceMessenger.Default.Send(new ShowWindowMessage(IntPtr.Zero));
        });

        var message = await test.Invocation.WaitAsync(WaitTimeout);
        Assert.AreSame(test.Command, message.CommandContext);
        await WaitUntilAsync(() => test.Shell.CurrentPage.Id == test.Target.Id);
        Assert.AreEqual(string.Empty, test.Home.SearchText);
    }

    private static async Task WaitForResultsAsync(ListViewModel view, Action action, params TopLevelViewModel[] expected)
    {
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnItemsUpdated(ListViewModel sender, ItemsUpdatedEventArgs args)
        {
            var rows = sender.FilteredItems.Select(item => item.Model.Unsafe).OfType<TopLevelViewModel>().ToArray();
            if (rows.Length == expected.Length && expected.All(rows.Contains))
            {
                published.TrySetResult();
            }
        }

        view.ItemsUpdated += OnItemsUpdated;
        try
        {
            action();
            await published.Task.WaitAsync(WaitTimeout);
        }
        finally
        {
            view.ItemsUpdated -= OnItemsUpdated;
        }
    }

    private sealed class AliasTestContext : IAsyncDisposable
    {
        private readonly TaskCompletionSource<PerformCommandMessage> _invocation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly IServiceProvider _services;
        private readonly TopLevelCommandManager _commands;

        public Mock<IRootPageService> Root { get; } = new();

        public TestAppExtensionHost Host { get; } = new();

        public ListPage Target { get; } = new() { Id = "test.target", Name = "Target" };

        public Task<PerformCommandMessage> Invocation => _invocation.Task;

        public ShellViewModel Shell { get; }

        public MainListPage Home { get; }

        public ListViewModel Palette { get; }

        public TopLevelViewModel Command { get; }

        public bool GlobalClear { get; private set; }

        public AliasTestContext(bool direct = true, string initialSearchText = "")
        {
            var alias = new CommandAlias(direct ? "=" : "file", Target.Id, direct);
            var settings = new SettingsModel { Aliases = ImmutableDictionary<string, CommandAlias>.Empty.Add(alias.SearchPrefix, alias) };
            var settingsService = Mock.Of<ISettingsService>(service => service.Settings == settings);
            _services = Mock.Of<IServiceProvider>(service =>
                service.GetService(typeof(TaskScheduler)) == TaskScheduler.Default &&
                service.GetService(typeof(ISettingsService)) == settingsService);
            _commands = new TopLevelCommandManager(_services, []);
            var matcher = Mock.Of<IFuzzyMatcherProvider>(provider => provider.Current == new PrecomputedFuzzyMatcher());
            var state = Mock.Of<IAppStateService>(service => service.State == new AppStateModel());
            Home = new MainListPage(_commands, new AliasManager(_commands, settingsService), matcher, settingsService, state, new(new ListPage()));

            var factory = new CommandPalettePageViewModelFactory(TaskScheduler.Default, DefaultContextMenuFactory.Instance);
            Shell = new ShellViewModel(TaskScheduler.Default, Root.Object, factory, new TestAppHostService());
            Command = AddCommand(Target);
            if (initialSearchText.Length > 0)
            {
                Home.SearchText = initialSearchText;
            }

            Palette = (ListViewModel)factory.TryCreatePageViewModel(Home, false, Host, CommandProviderContext.Empty)!;
            Palette.InitializeProperties();
            Shell.CurrentPage = Palette;
            WeakReferenceMessenger.Default.Register<ClearSearchMessage>(this, (_, _) => GlobalClear = true);
            WeakReferenceMessenger.Default.Register<PerformCommandMessage>(this, (_, message) => _invocation.TrySetResult(message));
        }

        public TopLevelViewModel AddCommand(ListPage page)
        {
            var model = new CommandItem(page) { Title = page.Name };
            var item = new CommandItemViewModel(new(model), new(Shell.CurrentPage), DefaultContextMenuFactory.Instance);
            item.FastInitializeProperties();
            var command = new TopLevelViewModel(item, TopLevelType.Normal, CommandPaletteHost.Instance, CommandProviderContext.Empty, new ProviderSettings(), _services, DefaultContextMenuFactory.Instance);
            _commands.TopLevelCommands.Add(command);
            return command;
        }

        public async Task<ListViewModel> OpenDockAsync(DockPageNavigationViewModel dock)
        {
            Assert.IsTrue(await dock.NavigateAsync(CreateOwnerMessage(Home, dock.Route, Host, CommandProviderContext.Empty)));
            return (ListViewModel)dock.CurrentPage!;
        }

        public async ValueTask DisposeAsync()
        {
            WeakReferenceMessenger.Default.UnregisterAll(this);
            WeakReferenceMessenger.Default.UnregisterAll(Shell);
            if (Shell.CurrentPage != Palette)
            {
                await Shell.CurrentPage.CleanupAsync();
            }

            await Palette.CleanupAsync();
            Shell.Dispose();
            Home.Dispose();
            foreach (var command in _commands.TopLevelCommands)
            {
                command.Cleanup();
            }

            _commands.Dispose();
        }
    }
}
