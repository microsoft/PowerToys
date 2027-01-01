// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.Common;
using Microsoft.CmdPal.Common.Messages;
using Microsoft.CmdPal.Ext.Apps;
using Microsoft.CmdPal.Ext.Apps.Programs;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
[DoNotParallelize]
public partial class ShellViewModelTests
{
    private SynchronizationContext? _originalSynchronizationContext;

    private sealed class ImmediateSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => callback(state);
    }

    private sealed partial class TestAppExtensionHost : AppExtensionHost
    {
        public override string? GetExtensionDisplayName() => "Test Host";
    }

    private sealed partial class TestCommand(CommandResult result, Action? onInvoke = null) : InvokableCommand
    {
        public override ICommandResult Invoke()
        {
            onInvoke?.Invoke();
            return result;
        }
    }

    private sealed partial class TestPage : ListPage
    {
        public override IListItem[] GetItems() => [];
    }

    private sealed partial class TestPageViewModel : PageViewModel
    {
        public TestPageViewModel(IPage? page, AppExtensionHost host, bool initialized = true)
            : base(page, TaskScheduler.Default, host, CommandProviderContext.Empty)
        {
            IsInitialized = initialized;
            ModelIsLoading = false;
        }

        public bool Active => IsPageActive;
    }

    private static Mock<IAppHostService> CreateAppHostService(AppExtensionHost host)
    {
        var appHostService = new Mock<IAppHostService>();
        appHostService.Setup(service => service.GetDefaultHost()).Returns(host);
        appHostService
            .Setup(service => service.GetHostForCommand(It.IsAny<object?>(), It.IsAny<AppExtensionHost?>()))
            .Returns(host);
        appHostService
            .Setup(service => service.GetProviderContextForCommand(It.IsAny<object?>(), It.IsAny<ICommandProviderContext?>()))
            .Returns(CommandProviderContext.Empty);
        return appHostService;
    }

    private static CommandViewModel CreateCommandViewModel(ICommand command, IPageContext pageContext)
    {
        var viewModel = new CommandViewModel(command, new(pageContext));
        viewModel.FastInitializeProperties();
        return viewModel;
    }

    [TestInitialize]
    public void TestInitialize()
    {
        _originalSynchronizationContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new ImmediateSynchronizationContext());
    }

    [TestCleanup]
    public void TestCleanup()
    {
        SynchronizationContext.SetSynchronizationContext(_originalSynchronizationContext);
    }

    [TestMethod]
    public async Task PerformCommand_ConfirmationOutlivesFallbackQuery()
    {
        using var search = new CancellationTokenSource();
        var host = new TestAppExtensionHost();
        using var shell = new ShellViewModel(TaskScheduler.Default, Mock.Of<IRootPageService>(), Mock.Of<IPageViewModelFactoryService>(), CreateAppHostService(host).Object);
        var context = new FallbackQueryContext(host, CommandProviderContext.Empty, new object(), search.Token);
        var command = CreateCommandViewModel(new TestCommand(CommandResult.Confirm(new ConfirmationArgs()), search.Cancel), shell.CurrentPage);
        command.InheritFallbackContext(context);
        var confirmed = new TaskCompletionSource<ShowConfirmationMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        WeakReferenceMessenger.Default.Register<ShowConfirmationMessage>(confirmed, (_, message) => confirmed.TrySetResult(message));
        try
        {
            shell.Receive(new PerformCommandMessage(command));
            var message = await confirmed.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.IsFalse(context.CanInvoke);
            Assert.AreEqual(context with { QueryToken = CancellationToken.None }, message.FallbackContext);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(confirmed);
        }
    }

    [TestMethod]
    public void PerformCommand_PageDetachesFromQueryOnlyAfterSelection()
    {
        using var search = new CancellationTokenSource();
        var host = new TestAppExtensionHost();
        var factory = new Mock<IPageViewModelFactoryService>();
        using var shell = new ShellViewModel(TaskScheduler.Default, Mock.Of<IRootPageService>(), factory.Object, CreateAppHostService(host).Object);
        var context = new FallbackQueryContext(host, CommandProviderContext.Empty, new object(), search.Token);
        var page = new TestPage();
        var command = CreateCommandViewModel(page, shell.CurrentPage);
        command.InheritFallbackContext(context);
        var selection = new PerformCommandMessage(command);

        shell.Receive(selection);
        search.Cancel();
        shell.Receive(selection);

        factory.Verify(f => f.TryCreatePageViewModel(page, true, host, CommandProviderContext.Empty, It.Is<FallbackQueryContext?>(c => c != null && !c.QueryToken.CanBeCanceled && c.InvocationContext == context.InvocationContext)), Times.Once);
        factory.VerifyNoOtherCalls();
    }

    [TestMethod]
    [DataRow("none")]
    [DataRow("page")]
    [DataRow("owner")]
    public void PerformCommand_ResolvesHostAndProviderFromSourceContext(string source)
    {
        var currentHost = new TestAppExtensionHost();
        var sourceHost = new TestAppExtensionHost();
        var sourceProvider = Mock.Of<ICommandProviderContext>();
        var sourcePage = new PageViewModel(new Page(), TaskScheduler.Default, sourceHost, sourceProvider);
        var appHostService = CreateAppHostService(currentHost);
        var pageFactory = new Mock<IPageViewModelFactoryService>();
        var page = new TestPage();
        pageFactory.Setup(factory => factory.TryCreatePageViewModel(page, true, currentHost, CommandProviderContext.Empty, null))
            .Returns(new TestPageViewModel(page, currentHost));
        using var shell = new ShellViewModel(
            TaskScheduler.Default,
            Mock.Of<IRootPageService>(),
            pageFactory.Object,
            appHostService.Object);
        var item = new ListItem(page);
        var message = new PerformCommandMessage(
            CreateCommandViewModel(page, shell.CurrentPage),
            new ExtensionObject<IListItem>(item),
            source == "page" ? sourcePage : null);
        if (source == "owner")
        {
            message = message with { Context = new SourceContext(sourceHost, sourceProvider) };
        }

        var expectedHost = source == "none" ? shell.CurrentPage.ExtensionHost : sourceHost;
        var expectedProvider = source == "none" ? shell.CurrentPage.ProviderContext : sourceProvider;

        shell.Receive(message);

        appHostService.Verify(service => service.GetHostForCommand(item, expectedHost), Times.Once);
        appHostService.Verify(service => service.GetProviderContextForCommand(item, expectedProvider), Times.Once);
        pageFactory.Verify(factory => factory.TryCreatePageViewModel(page, true, currentHost, CommandProviderContext.Empty, null), Times.Once);
    }

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, false)]
    public void PerformCommand_OnlyCommandsFromThePaletteRootAreTopLevel(bool fromOtherPage, bool expectedTopLevel)
    {
        var host = new TestAppExtensionHost();
        var rootPageService = new Mock<IRootPageService>();
        using var shell = new ShellViewModel(
            TaskScheduler.Default,
            rootPageService.Object,
            Mock.Of<IPageViewModelFactoryService>(),
            CreateAppHostService(host).Object);
        var rootPage = new TestPageViewModel(new TestPage(), host) { IsRootPage = true };
        var otherPage = new TestPageViewModel(new TestPage(), host) { IsRootPage = true };
        var item = new ListItem(new NoOpCommand());

        try
        {
            shell.CurrentPage = rootPage;

            // A plain command is neither a page nor invokable, so the shell only reports it.
            shell.Receive(new PerformCommandMessage(
                CreateCommandViewModel(Mock.Of<ICommand>(), fromOtherPage ? otherPage : rootPage),
                new ExtensionObject<IListItem>(item),
                fromOtherPage ? otherPage : rootPage));

            rootPageService.Verify(service => service.OnPerformCommand(item, expectedTopLevel, host), Times.Once);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            rootPage.SafeCleanup();
            otherPage.SafeCleanup();
        }
    }

    [TestMethod]
    public async Task PerformCommand_LoadsPageAndActivatesItOnUiScheduler()
    {
        var host = new TestAppExtensionHost();
        var page = new TestPage();
        var viewModel = new TestPageViewModel(page, host, initialized: false);
        var factory = new Mock<IPageViewModelFactoryService>();
        factory.Setup(f => f.TryCreatePageViewModel(page, true, host, CommandProviderContext.Empty, null)).Returns(viewModel);
        var scheduler = TaskScheduler.FromCurrentSynchronizationContext();
        using var shell = new ShellViewModel(scheduler, Mock.Of<IRootPageService>(), factory.Object, CreateAppHostService(host).Object);
        var activated = new TaskCompletionSource<TaskScheduler>(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ShellViewModel.CurrentPage))
            {
                activated.TrySetResult(TaskScheduler.Current);
            }
        };

        try
        {
            shell.Receive(new PerformCommandMessage(CreateCommandViewModel(page, shell.CurrentPage)));

            Assert.AreSame(scheduler, await activated.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.AreSame(viewModel, shell.CurrentPage);
            Assert.IsTrue(viewModel.InitializeCommand.ExecutionTask!.IsCompletedSuccessfully);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            viewModel.SafeCleanup();
        }
    }

    [TestMethod]
    public async Task PerformCommand_DeferredPageInitializesWithoutReplacingTheCurrentPage()
    {
        var host = new TestAppExtensionHost();
        var page = new TestPage();
        var next = new TestPageViewModel(page, host, initialized: false);
        var factory = new Mock<IPageViewModelFactoryService>();
        factory.Setup(f => f.TryCreatePageViewModel(page, true, host, CommandProviderContext.Empty, null)).Returns(next);
        using var shell = new ShellViewModel(TaskScheduler.FromCurrentSynchronizationContext(), Mock.Of<IRootPageService>(), factory.Object, CreateAppHostService(host).Object);
        var previous = shell.CurrentPage;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        next.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PageViewModel.IsInitialized) && next.IsInitialized)
            {
                ready.TrySetResult();
            }
        };
        shell.PageNavigationRequested += (_, request) => request.DeferActivation();

        try
        {
            shell.Receive(new PerformCommandMessage(CreateCommandViewModel(page, previous)));
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreSame(previous, shell.CurrentPage);
            Assert.IsFalse(next.Active);

            shell.CurrentPage = next;
            Assert.IsTrue(next.Active);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            await next.CleanupAsync();
        }
    }

    [TestMethod]
    public async Task PerformCommand_RootPage_DoesNotInheritProviderContext()
    {
        var host = new TestAppExtensionHost();
        var provider = Mock.Of<ICommandProviderContext>();
        var rootPage = new TestPage();
        var rootViewModel = new TestPageViewModel(rootPage, host);
        var rootPageService = new Mock<IRootPageService>();
        rootPageService.Setup(service => service.PreLoadAsync()).Returns(Task.CompletedTask);
        rootPageService.Setup(service => service.PostLoadRootPageAsync()).Returns(Task.CompletedTask);
        rootPageService.Setup(service => service.GetRootPage()).Returns(rootPage);
        var appHostService = CreateAppHostService(host);
        var factory = new Mock<IPageViewModelFactoryService>();
        factory.Setup(f => f.TryCreatePageViewModel(rootPage, false, host, CommandProviderContext.Empty, null)).Returns(rootViewModel);
        using var shell = new ShellViewModel(TaskScheduler.Default, rootPageService.Object, factory.Object, appHostService.Object);
        var nestedPage = new PageViewModel(new Page(), TaskScheduler.Default, host, provider);
        var invocations = 0;
        var starts = 0;
        WeakReferenceMessenger.Default.Register<TelemetryExtensionInvokedMessage>(shell, (_, _) => invocations++);
        WeakReferenceMessenger.Default.Register<TelemetryCommandStartedMessage>(shell, (_, _) => starts++);

        try
        {
            await shell.LoadAsync();
            shell.CurrentPage = nestedPage;
            factory.Invocations.Clear();
            appHostService.Invocations.Clear();

            shell.Receive(new PerformCommandMessage(CreateCommandViewModel(rootPage, nestedPage), nestedPage));

            Assert.AreSame(rootViewModel, shell.CurrentPage);
            Assert.IsTrue(rootViewModel.IsRootPage);
            Assert.IsFalse(rootViewModel.HasBackButton);
            Assert.IsFalse(shell.IsNested);
            Assert.AreEqual(0, invocations);
            Assert.AreEqual(0, starts);
            factory.Verify(f => f.TryCreatePageViewModel(rootPage, false, host, CommandProviderContext.Empty, null), Times.Once);
            appHostService.Verify(
                service => service.GetProviderContextForCommand(It.IsAny<object?>(), It.IsAny<ICommandProviderContext?>()),
                Times.Never);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            rootViewModel.SafeCleanup();
            nestedPage.SafeCleanup();
        }
    }

    [TestMethod]
    public void PerformCommand_InvalidListPageOptions_DoesNotMutateNavigationState()
    {
        var host = new TestAppExtensionHost();
        var rootPageService = new Mock<IRootPageService>();
        var pageViewModelFactory = new Mock<IPageViewModelFactoryService>();
        var appHostService = CreateAppHostService(host);

        var shell = new ShellViewModel(
            TaskScheduler.Default,
            rootPageService.Object,
            pageViewModelFactory.Object,
            appHostService.Object);
        var windowMessageRecipient = new object();
        var showWindowCount = 0;
        WeakReferenceMessenger.Default.Register<ShowWindowMessage>(
            windowMessageRecipient,
            (_, _) => showWindowCount++);

        try
        {
            var contentPage = new Page
            {
                Id = "content-page",
                Name = "Content page",
            };
            var message = new PerformCommandMessage(CreateCommandViewModel(contentPage, shell.CurrentPage))
            {
                ListPageOptions = new(Query: "ssh"),
                ShowWindowIfPage = true,
                TransientPage = true,
            };

            shell.Receive(message);

            Assert.IsFalse(shell.IsNested);
            Assert.IsFalse(shell.IsTransient);
            Assert.AreEqual(0, showWindowCount);
            pageViewModelFactory.Verify(
                factory => factory.TryCreatePageViewModel(
                    It.IsAny<IPage>(),
                    It.IsAny<bool>(),
                    It.IsAny<AppExtensionHost>(),
                    It.IsAny<ICommandProviderContext>(),
                    It.IsAny<FallbackQueryContext?>()),
                Times.Never);
            rootPageService.Verify(
                service => service.OnPerformCommand(
                    It.IsAny<object?>(),
                    It.IsAny<bool>(),
                    It.IsAny<AppExtensionHost?>()),
                Times.Never);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(windowMessageRecipient);
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            shell.Dispose();
        }
    }

    [TestMethod]
    public void PerformCommand_TransientNestedPage_HidesBackButton()
    {
        var host = new TestAppExtensionHost();
        var rootPageService = new Mock<IRootPageService>();
        var pageViewModelFactory = new Mock<IPageViewModelFactoryService>();
        var appHostService = CreateAppHostService(host);
        var page = new Page
        {
            Id = "transient-page",
            Name = "Transient page",
        };
        var pageViewModel = new TestPageViewModel(page, host);
        pageViewModelFactory
            .Setup(factory => factory.TryCreatePageViewModel(
                page,
                true,
                host,
                CommandProviderContext.Empty,
                null))
            .Returns(pageViewModel);
        var shell = new ShellViewModel(
            TaskScheduler.Default,
            rootPageService.Object,
            pageViewModelFactory.Object,
            appHostService.Object);

        try
        {
            var message = new PerformCommandMessage(CreateCommandViewModel(page, shell.CurrentPage))
            {
                TransientPage = true,
            };

            shell.Receive(message);

            Assert.IsTrue(shell.IsTransient);
            Assert.IsFalse(shell.IsNested);
            Assert.IsFalse(pageViewModel.HasBackButton);
            rootPageService.Verify(
                service => service.OnPerformCommand(null, true, host),
                Times.Once);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            shell.Dispose();
        }
    }

    [TestMethod]
    public void PerformCommand_UnsupportedCommand_StillNotifiesRootPageService()
    {
        var host = new TestAppExtensionHost();
        var rootPageService = new Mock<IRootPageService>();
        var pageViewModelFactory = new Mock<IPageViewModelFactoryService>();
        var appHostService = CreateAppHostService(host);
        var command = new Mock<ICommand>();
        var shell = new ShellViewModel(
            TaskScheduler.Default,
            rootPageService.Object,
            pageViewModelFactory.Object,
            appHostService.Object);

        try
        {
            shell.Receive(new PerformCommandMessage(CreateCommandViewModel(command.Object, shell.CurrentPage)));

            rootPageService.Verify(
                service => service.OnPerformCommand(null, true, host),
                Times.Once);
            pageViewModelFactory.VerifyNoOtherCalls();
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(shell);
            shell.Dispose();
        }
    }

    [TestMethod]
    [DataRow(CommandResultKind.Dismiss, false, false)]
    [DataRow(CommandResultKind.Hide, false, false)]
    [DataRow(CommandResultKind.KeepOpen, false, false)]
    [DataRow(CommandResultKind.KeepOpen, true, false)]
    [DataRow(CommandResultKind.KeepOpen, false, true)]
    [DataRow(CommandResultKind.KeepOpen, true, true)]
    public async Task PerformCommand_CountsInvocationBeforeSessionEnds(CommandResultKind resultKind, bool hideDuringInvoke, bool throwDuringInvoke)
    {
        var viewModel = CreateViewModel();
        var recipient = new object();
        var events = new List<string>();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TelemetryExtensionInvokedMessage? invocation = null;
        WeakReferenceMessenger.Default.Register<TelemetryCommandStartedMessage>(recipient, (_, _) => events.Add("started"));
        WeakReferenceMessenger.Default.Register<HideWindowMessage>(recipient, (_, _) => events.Add("hide"));
        WeakReferenceMessenger.Default.Register<TelemetryExtensionInvokedMessage>(recipient, (_, message) =>
        {
            events.Add("completed");
            invocation = message;
        });
        WeakReferenceMessenger.Default.Register<DismissMessage>(recipient, (_, _) =>
        {
            events.Add("dismiss");
            finished.TrySetResult();
        });
        WeakReferenceMessenger.Default.Register<ErrorOccurredMessage>(recipient, (_, _) => finished.TrySetResult());
        WeakReferenceMessenger.Default.Register<TelemetryInvokeResultMessage>(recipient, (_, message) =>
        {
            if (message.Kind == CommandResultKind.KeepOpen)
            {
                finished.TrySetResult();
            }
        });

        try
        {
            var result = resultKind switch
            {
                CommandResultKind.Dismiss => CommandResult.Dismiss(),
                CommandResultKind.Hide => CommandResult.Hide(),
                _ => CommandResult.KeepOpen(),
            };
            var command = new TestCommand(result, () =>
            {
                if (hideDuringInvoke)
                {
                    WeakReferenceMessenger.Default.Send<HideWindowMessage>();
                }

                if (throwDuringInvoke)
                {
                    throw new InvalidOperationException("Test invocation failure");
                }
            })
            {
                Id = "test.command",
            };
            viewModel.Receive(new PerformCommandMessage(CreateCommandViewModel(command, viewModel.CurrentPage)));

            await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var expected = new List<string> { "started" };
            if (hideDuringInvoke)
            {
                expected.Add("hide");
            }

            expected.Add("completed");
            if (resultKind is CommandResultKind.Dismiss or CommandResultKind.Hide)
            {
                expected.Add("dismiss");
            }

            CollectionAssert.AreEqual(expected, events);
            Assert.IsNotNull(invocation);
            Assert.AreEqual(!throwDuringInvoke, invocation.Success);
            Assert.AreEqual(command.Id, invocation.CommandId);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(recipient);
            WeakReferenceMessenger.Default.UnregisterAll(viewModel);
        }
    }

    [TestMethod]
    [DataRow("Id")]
    [DataRow("Name")]
    [DataRow("Invoke")]
    public async Task PerformCommand_DeadCachedDockCommandDoesNotBlockNextInvocation(string failingMember)
    {
        using var shell = CreateViewModel();
        var disconnected = false;
        var exception = Marshal.GetExceptionForHR(unchecked((int)0x800706BA))!;
        var command = new Mock<IInvokableCommand>();
        command.SetupGet(model => model.Id).Returns(() => disconnected && failingMember == "Id"
            ? throw exception
            : "desktop.switch");
        command.SetupGet(model => model.Name).Returns(() => disconnected && failingMember == "Name"
            ? throw exception
            : "Switch desktop");
        command.Setup(model => model.Invoke(It.IsAny<object?>())).Returns(() => disconnected && failingMember == "Invoke"
            ? throw exception
            : CommandResult.KeepOpen());
        var cachedCommand = CreateCommandViewModel(command.Object, shell.CurrentPage);
        TelemetryExtensionInvokedMessage? telemetry = null;
        WeakReferenceMessenger.Default.Register<TelemetryExtensionInvokedMessage>(shell, (_, result) => telemetry = result);

        // Primary dock clicks reuse the cached command without a sender or source page.
        var message = new PerformCommandMessage(cachedCommand)
        {
            WithAnimation = false,
            TransientPage = true,
        };
        shell.Receive(message);
        await WaitForInvocationAsync(shell);
        disconnected = true;
        shell.Receive(message);
        await WaitForInvocationAsync(shell);

        Assert.IsNotNull(telemetry);
        Assert.AreEqual("desktop.switch", telemetry.CommandId);
        Assert.AreEqual("Switch desktop", telemetry.CommandName);
        Assert.AreEqual(failingMember != "Invoke", telemetry.Success);
        command.VerifyGet(model => model.Id, Times.Once);
        command.VerifyGet(model => model.Name, Times.Once);

        var invoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var healthy = new TestCommand(CommandResult.KeepOpen(), () => invoked.TrySetResult());
        shell.Receive(new PerformCommandMessage(CreateCommandViewModel(healthy, shell.CurrentPage)));

        await invoked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForInvocationAsync(shell);
        command.Verify(model => model.Invoke(It.IsAny<object?>()), Times.Exactly(2));
    }

    [TestMethod]
    public async Task PerformCommand_DoesNotCountAnInvocationRejectedWhileBusy()
    {
        var viewModel = CreateViewModel();
        var recipient = new object();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var started = 0;
        WeakReferenceMessenger.Default.Register<TelemetryCommandStartedMessage>(recipient, (_, _) => Interlocked.Increment(ref started));
        WeakReferenceMessenger.Default.Register<TelemetryExtensionInvokedMessage>(recipient, (_, _) => completed.TrySetResult());

        try
        {
            var command = new TestCommand(CommandResult.KeepOpen(), () =>
            {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                {
                    throw new TimeoutException("Test did not release the invocation");
                }
            });
            var message = new PerformCommandMessage(CreateCommandViewModel(command, viewModel.CurrentPage));
            viewModel.Receive(message);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            viewModel.Receive(message);

            Assert.AreEqual(1, Volatile.Read(ref started));
        }
        finally
        {
            release.Set();
            try
            {
                await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                WeakReferenceMessenger.Default.UnregisterAll(recipient);
                WeakReferenceMessenger.Default.UnregisterAll(viewModel);
            }
        }
    }

    [TestMethod]
    public async Task UnownedCommand_RequiresCurrentCatalogCommandForAllAppsAttribution()
    {
        var teams = new Mock<IUWPApplication>();
        teams.SetupGet(app => app.Enabled).Returns(true);
        teams.Setup(app => app.ToAppItem()).Returns(new AppItem { Name = "Teams" });
        var cache = new Mock<IAppCache>();
        cache.SetupGet(c => c.UWPs).Returns([teams.Object]);
        cache.SetupGet(c => c.Win32s).Returns([]);
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cache.Setup(c => c.ResetReloadFlag()).Callback(() => published.TrySetResult());
        var catalog = new AllAppsPage(cache.Object);
        await published.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var command = catalog.GetItems()[0].Command;
        var id = command.Id;
        var otherCommand = new NoOpCommand { Id = id };

        Assert.AreEqual("AllApps", ShellViewModel.GetUnownedCommandProviderId(catalog, id, command));
        Assert.AreEqual("unknown", ShellViewModel.GetUnownedCommandProviderId(catalog, id, otherCommand));
        Assert.AreEqual("unknown", ShellViewModel.GetUnownedCommandProviderId(catalog, "not-in-catalog", command));

        cache.Setup(c => c.ShouldReload()).Returns(true);
        var replacement = catalog.GetItems()[0].Command;
        Assert.AreEqual(id, replacement.Id);
        Assert.AreEqual("unknown", ShellViewModel.GetUnownedCommandProviderId(catalog, id, command));
        Assert.AreEqual("AllApps", ShellViewModel.GetUnownedCommandProviderId(catalog, id, replacement));
    }

    [TestMethod]
    public async Task PerformCommand_FallbackReportsQueryProvider()
    {
        using var shell = CreateViewModel();
        var command = CreateCommandViewModel(new TestCommand(CommandResult.KeepOpen()) { Id = "fallback.result" }, shell.CurrentPage);
        var owner = Mock.Of<ICommandProviderContext>(p => p.ProviderId == "Files");
        var sender = new object();
        command.InheritFallbackContext(new FallbackQueryContext(new TestAppExtensionHost(), owner, sender, CancellationToken.None));
        TelemetryExtensionInvokedMessage? invocation = null;
        WeakReferenceMessenger.Default.Register<TelemetryExtensionInvokedMessage>(shell, (_, result) => invocation = result);

        shell.Receive(new PerformCommandMessage(command, shell.CurrentPage));

        await WaitForInvocationAsync(shell);
        Assert.IsNotNull(invocation);
        Assert.IsTrue(invocation.Success);
        Assert.AreEqual("Files", invocation.ExtensionId);
        Assert.AreEqual("fallback.result", invocation.CommandId);
    }

    [TestMethod]
    public async Task PerformCommand_UsesCachedMetadata()
    {
        using var shell = CreateViewModel();
        var command = new Mock<IInvokableCommand>();
        command.SetupGet(value => value.Id).Returns("cached.id");
        command.SetupGet(value => value.Name).Returns("Cached name");
        command.Setup(value => value.Invoke(It.IsAny<object?>())).Returns(CommandResult.KeepOpen());
        var viewModel = CreateCommandViewModel(command.Object, shell.CurrentPage);
        command.SetupGet(value => value.Id).Throws(new InvalidOperationException("Unexpected ID RPC"));
        command.SetupGet(value => value.Name).Throws(new InvalidOperationException("Unexpected name RPC"));
        var recipient = new object();
        var completed = new TaskCompletionSource<TelemetryExtensionInvokedMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        WeakReferenceMessenger.Default.Register<TelemetryExtensionInvokedMessage>(recipient, (_, message) => completed.TrySetResult(message));
        try
        {
            shell.Receive(new PerformCommandMessage(viewModel));
            var invocation = await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsTrue(invocation.Success);
            Assert.AreEqual("cached.id", invocation.CommandId);
            Assert.AreEqual("Cached name", invocation.CommandName);
            command.VerifyGet(value => value.Id, Times.Once);
            command.VerifyGet(value => value.Name, Times.Once);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(recipient);
        }
    }

    [TestMethod]
    public void PerformCommand_PageNavigationUsesCachedMetadata()
    {
        using var shell = CreateViewModel(Mock.Of<ICommandProviderContext>(p => p.ProviderId == "example.provider"));
        var page = new Mock<IPage>();
        page.SetupGet(model => model.Id).Returns("cached.page");
        page.SetupGet(model => model.Name).Returns("Cached page");
        var cachedCommand = CreateCommandViewModel(page.Object, shell.CurrentPage);
        var exception = Marshal.GetExceptionForHR(unchecked((int)0x800706BA))!;
        page.SetupGet(model => model.Id).Throws(exception);
        page.SetupGet(model => model.Name).Throws(exception);
        TelemetryExtensionInvokedMessage? telemetry = null;
        WeakReferenceMessenger.Default.Register<TelemetryExtensionInvokedMessage>(shell, (_, result) => telemetry = result);
        var navigated = false;
        shell.PageNavigationRequested += (_, _) => navigated = true;

        shell.Receive(new PerformCommandMessage(cachedCommand));

        Assert.IsTrue(navigated);
        Assert.IsNotNull(telemetry);
        Assert.AreEqual("example.provider", telemetry.ExtensionId);
        Assert.AreEqual("cached.page", telemetry.CommandId);
        Assert.AreEqual("Cached page", telemetry.CommandName);
        page.VerifyGet(model => model.Id, Times.Once);
        page.VerifyGet(model => model.Name, Times.Once);
    }

    [TestMethod]
    public void PerformCommand_CountsPageNavigationOnceAfterShowingWindow()
    {
        var viewModel = CreateViewModel();
        var recipient = new object();
        var events = new List<string>();
        WeakReferenceMessenger.Default.Register<ShowWindowMessage>(recipient, (_, _) => events.Add("show"));
        WeakReferenceMessenger.Default.Register<TelemetryCommandStartedMessage>(recipient, (_, _) => events.Add("started"));
        WeakReferenceMessenger.Default.Register<TelemetryExtensionInvokedMessage>(recipient, (_, _) => events.Add("completed"));
        viewModel.PageNavigationRequested += OnPageNavigationRequested;

        try
        {
            viewModel.Receive(new PerformCommandMessage(CreateCommandViewModel(new TestPage(), viewModel.CurrentPage)) { ShowWindowIfPage = true });

            string[] expected = ["show", "started", "completed", "navigate"];
            CollectionAssert.AreEqual(expected, events);
        }
        finally
        {
            viewModel.PageNavigationRequested -= OnPageNavigationRequested;
            WeakReferenceMessenger.Default.UnregisterAll(recipient);
            WeakReferenceMessenger.Default.UnregisterAll(viewModel);
        }

        void OnPageNavigationRequested(object? sender, PageNavigationRequestedEventArgs e) => events.Add("navigate");
    }

    [TestMethod]
    public void GoHome_PerformsRootCleanupAndRequestsHomeNavigation()
    {
        var rootPage = new Mock<IRootPageService>();
        using var viewModel = new ShellViewModel(
            TaskScheduler.Default,
            rootPage.Object,
            Mock.Of<IPageViewModelFactoryService>(),
            CreateAppHostService(new TestAppExtensionHost()).Object);
        ShellNavigationRequestedEventArgs? navigationRequest = null;
        viewModel.GoHomeRequested += (_, args) => navigationRequest = args;

        viewModel.GoHome(withAnimation: false, focusSearch: false);

        rootPage.Verify(service => service.GoHome(), Times.Once);
        Assert.IsNotNull(navigationRequest);
        Assert.IsFalse(navigationRequest.WithAnimation);
        Assert.IsFalse(navigationRequest.FocusSearch);
    }

    [TestMethod]
    public void OnNavigatedHome_PerformsRootCleanupWithoutRequestingHomeNavigation()
    {
        var rootPage = new Mock<IRootPageService>();
        using var viewModel = new ShellViewModel(
            TaskScheduler.Default,
            rootPage.Object,
            Mock.Of<IPageViewModelFactoryService>(),
            CreateAppHostService(new TestAppExtensionHost()).Object);
        var navigationRequested = false;
        viewModel.GoHomeRequested += (_, _) => navigationRequested = true;

        viewModel.OnNavigatedHome();

        rootPage.Verify(service => service.GoHome(), Times.Once);
        Assert.IsFalse(navigationRequested);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task PerformCommand_FailuresAreLoggedWithExceptionAndCallSite(bool throwDuringInvoke)
    {
        var originalLogger = CoreLogger.Instance;
        var logger = new Mock<ILogger>();
        var exception = new InvalidOperationException("Command failed", new ArgumentException("Inner failure"));
        var logged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        logger.Setup(log => log.LogError(It.IsAny<string>(), exception, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
            .Callback(() => logged.TrySetResult());
        CoreLogger.InitializeLogger(logger.Object);

        try
        {
            var rootPage = new Mock<IRootPageService>();
            if (!throwDuringInvoke)
            {
                rootPage.Setup(page => page.OnPerformCommand(It.IsAny<object?>(), It.IsAny<bool>(), It.IsAny<AppExtensionHost?>()))
                    .Throws(exception);
            }

            using var shell = new ShellViewModel(
                TaskScheduler.Default,
                rootPage.Object,
                Mock.Of<IPageViewModelFactoryService>(),
                CreateAppHostService(new TestAppExtensionHost()).Object);
            var command = new TestCommand(CommandResult.KeepOpen(), () => throw exception);
            shell.Receive(new PerformCommandMessage(CreateCommandViewModel(command, shell.CurrentPage)));

            await logged.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var invocation = (Task?)typeof(ShellViewModel)
                .GetField("_handleInvokeTask", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(shell);
            if (invocation is not null)
            {
                await invocation.WaitAsync(TimeSpan.FromSeconds(5));
            }

            var expectedMessage = throwDuringInvoke ? "Failed to invoke command" : "Failed to perform command";
            var expectedMember = throwDuringInvoke ? "SafeHandleInvokeCommandSynchronous" : "PerformCommand";
            logger.Verify(
                log => log.LogError(
                    expectedMessage,
                    exception,
                    expectedMember,
                    It.Is<string>(path => path.EndsWith("ShellViewModel.cs", StringComparison.Ordinal)),
                    It.Is<int>(line => line > 0)),
                Times.Once);
            Assert.IsNotNull(exception.StackTrace);
        }
        finally
        {
            CoreLogger.InitializeLogger(originalLogger!);
        }
    }

    private static Task WaitForInvocationAsync(ShellViewModel shell)
    {
        var invocation = (Task?)typeof(ShellViewModel)
            .GetField("_handleInvokeTask", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(shell);
        return invocation?.WaitAsync(TimeSpan.FromSeconds(5)) ?? Task.CompletedTask;
    }

    private static ShellViewModel CreateViewModel(ICommandProviderContext? provider = null)
    {
        var host = new TestAppExtensionHost();
        var appHostService = new Mock<IAppHostService>();
        appHostService.Setup(service => service.GetDefaultHost()).Returns(host);
        appHostService.Setup(service => service.GetHostForCommand(It.IsAny<object?>(), It.IsAny<AppExtensionHost?>())).Returns(host);
        appHostService.Setup(service => service.GetProviderContextForCommand(It.IsAny<object?>(), It.IsAny<ICommandProviderContext?>())).Returns(provider ?? CommandProviderContext.Empty);

        var pageFactory = new Mock<IPageViewModelFactoryService>();
        pageFactory.Setup(factory => factory.TryCreatePageViewModel(It.IsAny<IPage>(), It.IsAny<bool>(), It.IsAny<AppExtensionHost>(), It.IsAny<ICommandProviderContext>(), It.IsAny<FallbackQueryContext?>()))
            .Returns(new TestPageViewModel(null, host));

        return new ShellViewModel(
            TaskScheduler.Default,
            Mock.Of<IRootPageService>(),
            pageFactory.Object,
            appHostService.Object);
    }
}
