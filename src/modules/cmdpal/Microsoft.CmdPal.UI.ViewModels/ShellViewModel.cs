// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.Common;
using Microsoft.CmdPal.Ext.Apps;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CmdPal.ViewModels.Messages;
using Microsoft.CommandPalette.Extensions;

namespace Microsoft.CmdPal.UI.ViewModels;

public partial class ShellViewModel : ObservableObject,
    IDisposable,
    IRecipient<PerformCommandMessage>,
    IRecipient<HandleCommandResultMessage>,
    IRecipient<WindowHiddenMessage>
{
    public event EventHandler<PageNavigationRequestedEventArgs>? PageNavigationRequested;

    public event EventHandler<ShellNavigationRequestedEventArgs>? GoHomeRequested;

    public event EventHandler<ShellNavigationRequestedEventArgs>? GoBackRequested;

    private readonly IRootPageService _rootPageService;
    private readonly TaskScheduler _scheduler;
    private readonly PageNavigationService _pageNavigation;
    private readonly Lock _invokeLock = new();
    private Task? _handleInvokeTask;

    // Cancellation token source for page loading/navigation operations
    private CancellationTokenSource? _navigationCts;

    [ObservableProperty]
    public partial bool IsLoaded { get; set; } = false;

    [ObservableProperty]
    public partial DetailsViewModel? Details { get; set; }

    [ObservableProperty]
    public partial bool IsDetailsVisible { get; set; }

    [ObservableProperty]
    public partial bool IsSearchBoxVisible { get; set; } = true;

    private PageViewModel _currentPage;

    public PageViewModel CurrentPage
    {
        get => _currentPage;
        set
        {
            var oldValue = _currentPage;
            if (SetProperty(ref _currentPage, value))
            {
                oldValue.PropertyChanged -= CurrentPage_PropertyChanged;
                value.PropertyChanged += CurrentPage_PropertyChanged;

                // Re-evaluate search-box visibility for the page we're switching to.
                // CurrentPage_PropertyChanged only reacts to a *change* of HasSearchBox, so
                // switching to a page whose HasSearchBox already holds its final value (e.g.
                // navigating back to a list from a ContentPage) would otherwise never restore
                // the search box. Only force it visible here; hiding it on content pages is
                // deliberately deferred (see ShellPage.FocusAfterLoaded) so focus doesn't jump
                // around for screen readers.
                if (value.HasSearchBox)
                {
                    IsSearchBoxVisible = true;
                }

                try
                {
                    // Frame retains the page for Back until its history entry is discarded.
                    oldValue.SuspendForNavigation();
                }
                catch (Exception ex)
                {
                    CoreLogger.LogError(ex.ToString());
                }

                _ = value.ResumeAfterNavigation();
            }
        }
    }

    private void CurrentPage_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PageViewModel.HasSearchBox))
        {
            IsSearchBoxVisible = CurrentPage.HasSearchBox;
        }
    }

    private CommandViewModel _rootCommand;

    private bool _isNested;
    private bool _currentlyTransient;

    public bool IsNested => _isNested && !_currentlyTransient;

    public bool IsTransient => _currentlyTransient;

    public PageViewModel NullPage { get; private set; }

    public ShellViewModel(
        TaskScheduler scheduler,
        IRootPageService rootPageService,
        IPageViewModelFactoryService pageViewModelFactory,
        IAppHostService appHostService)
    {
        _pageNavigation = new(pageViewModelFactory, appHostService);
        _scheduler = scheduler;
        _rootPageService = rootPageService;

        NullPage = new NullPageViewModel(_scheduler, appHostService.GetDefaultHost());
        _currentPage = new LoadingPageViewModel(null, _scheduler, appHostService.GetDefaultHost());
        _rootCommand = new(null, new(_currentPage));

        // Register to receive messages
        WeakReferenceMessenger.Default.Register<PerformCommandMessage>(this);
        WeakReferenceMessenger.Default.Register<HandleCommandResultMessage>(this);
        WeakReferenceMessenger.Default.Register<WindowHiddenMessage>(this);
    }

    [RelayCommand]
    public async Task<bool> LoadAsync()
    {
        // First, do any loading that the root page service needs to do before we can
        // display the root page. For example, this might include loading
        // the built-in commands, or loading the settings.
        await _rootPageService.PreLoadAsync();

        IsLoaded = true;

        // Now that the basics are set up, we can load the root page.
        _rootCommand = new(_rootPageService.GetRootPage(), new(CurrentPage));
        _rootCommand.FastInitializeProperties();

        // This sends a message to us to load the root page view model.
        WeakReferenceMessenger.Default.Send<PerformCommandMessage>(new(_rootCommand));

        // Now that the root page is loaded, do any post-load work that the root page service needs to do.
        // This runs asynchronously, on a background thread.
        // This might include starting extensions, for example.
        // Note: We don't await this, so that we can return immediately.
        // This is important because we don't want to block the UI thread.
        _ = Task.Run(async () =>
        {
            await _rootPageService.PostLoadRootPageAsync();
        });

        return true;
    }

    private async Task LoadPageViewModelAsync(PageViewModel viewModel, CancellationToken cancellationToken = default)
    {
        if (!viewModel.IsInitialized
            && viewModel.InitializeCommand is not null)
        {
            await PageNavigationService.InitializePageAsync(viewModel, cancellationToken).ConfigureAwait(false);
            await Task.Factory.StartNew(
                () => SetCurrentPageAfterLoad(viewModel, cancellationToken),
                cancellationToken,
                TaskCreationOptions.None,
                _scheduler);
        }
        else
        {
            SetCurrentPageAfterLoad(viewModel, cancellationToken);
        }
    }

    private void SetCurrentPageAfterLoad(PageViewModel viewModel, CancellationToken cancellationToken)
    {
        if (viewModel.IsDiscarded)
        {
            return;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            if (viewModel is IDisposable disposable)
            {
                try
                {
                    disposable.Dispose();
                }
                catch (Exception ex)
                {
                    CoreLogger.LogError(ex.ToString());
                }
            }

            return;
        }

        CurrentPage = viewModel;
    }

    public void Receive(PerformCommandMessage message)
    {
        if (message.DockRoute is not null)
        {
            return;
        }

        if (message.Command is FallbackInvocationViewModel fallback)
        {
            _ = PerformFallbackAsync(message, fallback, CurrentPage);
        }
        else
        {
            PerformCommand(message);
        }
    }

    private async Task PerformFallbackAsync(PerformCommandMessage message, FallbackInvocationViewModel fallback, PageViewModel sourcePage)
    {
        try
        {
            // Creating the command, reading its properties and probing its interfaces can all call the extension.
            var resolved = await Task.Run(() =>
            {
                var vm = ResolveRequestedCommand(fallback);
                var command = vm?.Model.Unsafe;
                return (ViewModel: vm, Page: command as IPage, Invokable: command as IInvokableCommand);
            }).ConfigureAwait(false);
            if (resolved.ViewModel is not null)
            {
                await Task.Factory.StartNew(
                    () =>
                    {
                        if (fallback.CanInvoke && ReferenceEquals(CurrentPage, sourcePage))
                        {
                            PerformCommand(message, resolved.ViewModel, resolved.Page, resolved.Invokable);
                        }
                    },
                    CancellationToken.None,
                    TaskCreationOptions.None,
                    _scheduler).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            CoreLogger.LogError("Failed to resolve fallback command", ex);
        }
    }

    private void PerformCommand(PerformCommandMessage message, CommandViewModel? resolved = null, IPage? resolvedPage = null, IInvokableCommand? resolvedInvokable = null)
    {
        // QueryToken is cancelled every time the home page search changes. If it's
        // already cancelled, the user picked a result that is no longer current.
        var fallbackContext = message.FallbackContext;
        if (fallbackContext?.CanInvoke == false)
        {
            return;
        }

        // The snapshot lease keeps the extension's result objects alive while we
        // use them. If the snapshot already closed, those objects are gone.
        IDisposable? invocationLease = null;
        if (fallbackContext is not null &&
            !fallbackContext.TryAcquireSnapshotLease(out invocationLease))
        {
            return;
        }

        // The selection was valid, so stop tracking the search now. Otherwise a page
        // opened from this result (and every command on it) would stop working as
        // soon as the main list refreshes. The lease above keeps it alive instead.
        if (fallbackContext?.QueryToken.CanBeCanceled == true)
        {
            fallbackContext = fallbackContext with { QueryToken = CancellationToken.None };
        }

        var invocationContext = fallbackContext?.InvocationContext
            ?? (message.Command as FallbackInvocationViewModel)?.QueryContext.InvocationContext
            ?? message.CommandContext;

        // Determine whether this is the root/home page navigation BEFORE
        // computing providerContext. When navigating back to the root page we
        // must use an empty provider context so that home-page list items don't
        // inherit a pinning-capable context left over from the previous sub-page
        // (which can happen e.g. when the window is hidden while on a sub-page).
        // isMainPage must be evaluated here; if it were moved inside the
        // "if (command is IPage)" block below, it would be too late to affect
        // the providerContext that is passed to the new page view-model.
        // Only commands sent from the palette's own root page are top-level. Commands from
        // other surfaces (for example, a dock flyout page) must not update home-page history.
        var sourcePage = message.Context?.Page;
        var isTopLevel = CurrentPage.IsRootPage && (sourcePage is null || ReferenceEquals(sourcePage, CurrentPage));

        var host = _pageNavigation.ResolveHost(message, CurrentPage);

        try
        {
            var commandViewModel = resolved ?? message.Command;
            if (commandViewModel.Model.Unsafe is not { } command)
            {
                return;
            }

            var isMainPage = command == _rootCommand.Model.Unsafe;
            var providerContext = isMainPage
                ? CommandProviderContext.Empty
                : _pageNavigation.ResolveProviderContext(message, CurrentPage);

            // Report page commands only after navigation preparation succeeds.
            if ((resolved is null ? command as IPage : resolvedPage) is { } page)
            {
                CoreLogger.LogDebug($"Navigating to page");

                var isNested = !isMainPage;
                var pageViewModel = _pageNavigation.TryPreparePage(
                    page,
                    isNested,
                    host,
                    providerContext,
                    message.ListPageOptions,
                    fallbackContext);
                if (pageViewModel is null)
                {
                    if (fallbackContext is not null)
                    {
                        return;
                    }

                    CoreLogger.LogError($"Failed to create ViewModel for page {page.GetType().Name}");
                    throw new NotSupportedException();
                }

                pageViewModel.HasBackButton = isNested && !message.TransientPage;

                _rootPageService.OnPerformCommand(invocationContext, isTopLevel, host);

                // Create/replace the navigation cancellation token.
                // If one already exists, cancel and dispose it first.
                var newCts = new CancellationTokenSource();
                var oldCts = Interlocked.Exchange(ref _navigationCts, newCts);
                if (oldCts is not null)
                {
                    try
                    {
                        oldCts.Cancel();
                    }
                    catch (Exception ex)
                    {
                        CoreLogger.LogError(ex.ToString());
                    }
                    finally
                    {
                        oldCts.Dispose();
                    }
                }

                var navigationToken = newCts.Token;
                _isNested = isNested;
                _currentlyTransient = message.TransientPage;

                if (message.ShowWindowIfPage)
                {
                    WeakReferenceMessenger.Default.Send<ShowWindowMessage>(new(IntPtr.Zero));
                }

                // Home navigation is shell activity, not an extension invocation.
                if (!isMainPage)
                {
                    var extensionId = GetInvocationProviderId(providerContext) ?? "unknown";
                    var commandId = commandViewModel.Id;
                    var commandName = commandViewModel.Name;
                    WeakReferenceMessenger.Default.Send<TelemetryCommandStartedMessage>();
                    WeakReferenceMessenger.Default.Send<TelemetryExtensionInvokedMessage>(
                        new(extensionId, commandId, commandName, true, 0));
                }

                // Kick off async loading of our ViewModel
                LoadPageViewModelAsync(pageViewModel, navigationToken)
                    .ContinueWith(
                        (Task t) =>
                        {
                            // clean up the navigation token if it's still ours
                            if (Interlocked.CompareExchange(ref _navigationCts, null, newCts) == newCts)
                            {
                                newCts.Dispose();
                            }
                        },
                        navigationToken,
                        TaskContinuationOptions.None,
                        _scheduler);

                // While we're loading in the background, immediately move to the next page.
                PageNavigationRequested?.Invoke(
                    this,
                    new(pageViewModel, message.WithAnimation, message.TransientPage, navigationToken));

                // Note: Originally we set our page back in the ViewModel here, but that now happens in response to the Frame navigating triggered from the above
                // See RootFrame_Navigated event handler.
            }
            else if ((resolved is null ? command as IInvokableCommand : resolvedInvokable) is { } invokable)
            {
                CoreLogger.LogDebug($"Invoking command");

                _rootPageService.OnPerformCommand(invocationContext, isTopLevel, host);
                WeakReferenceMessenger.Default.Send<TelemetryBeginInvokeMessage>();
                var extensionId = GetInvocationProviderId(providerContext)
                    ?? GetUnownedCommandProviderId(AllAppsCommandProvider.Page, commandViewModel.Id, command);
                StartInvoke(message, invokable, extensionId, invocationContext, commandViewModel, fallbackContext, invocationLease);

                // StartInvoke now owns the reference and releases it when the command
                // ends, which can be long after this method returns. Clear the local so
                // the finally block below does not release it a second time.
                invocationLease = null;
            }
            else
            {
                _rootPageService.OnPerformCommand(invocationContext, isTopLevel, host);
            }
        }
        catch (Exception ex)
        {
            // TODO: It would be better to do this as a page exception, rather
            // than a silent log message.
            CoreLogger.LogError("Failed to perform command", ex);
        }
        finally
        {
            invocationLease?.Dispose();
        }
    }

    internal static CommandViewModel? ResolveRequestedCommand(CommandViewModel requestedCommand) =>
        requestedCommand is FallbackInvocationViewModel fallback ? fallback.CreateCommand() : requestedCommand;

    private static string? GetInvocationProviderId(ICommandProviderContext provider)
    {
        var id = provider.ProviderId;
        return provider != CommandProviderContext.Empty && !string.IsNullOrWhiteSpace(id) ? id : null;
    }

    // Home includes app commands without a provider context. Command IDs alone are not unique across providers.
    internal static string GetUnownedCommandProviderId(AllAppsPage catalog, string cachedId, ICommand command) =>
        catalog.TryGetCurrentItem(cachedId, out var item) && ReferenceEquals(item?.Command, command)
            ? AllAppsCommandProvider.WellKnownId
            : "unknown";

    private void StartInvoke(
        PerformCommandMessage message,
        IInvokableCommand invokable,
        string extensionId,
        object? invocationSender,
        CommandViewModel command,
        FallbackQueryContext? fallbackContext,
        IDisposable? invocationLease)
    {
        // Takes ownership of invocationLease. Every path through this method either
        // releases it or hands it to the task that does.
        // TODO GH #525 This needs more better locking.
        lock (_invokeLock)
        {
            if (_handleInvokeTask is not null)
            {
                // Another command is already running, so this one never starts.
                invocationLease?.Dispose();
            }
            else
            {
                // Count only accepted invocations, before Invoke can hide the palette and end the session.
                WeakReferenceMessenger.Default.Send<TelemetryCommandStartedMessage>();
                _handleInvokeTask = Task.Run(() =>
                {
                    SafeHandleInvokeCommandSynchronous(message, invokable, extensionId, invocationSender, command, fallbackContext, invocationLease);
                });
            }
        }
    }

    private void SafeHandleInvokeCommandSynchronous(
        PerformCommandMessage message,
        IInvokableCommand invokable,
        string extensionId,
        object? invocationSender,
        CommandViewModel command,
        FallbackQueryContext? fallbackContext,
        IDisposable? invocationLease)
    {
        // Telemetry: Track command execution time and success
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var commandId = command.Id;
        var commandName = command.Name;
        var success = false;

        try
        {
            ICommandResult? result;
            try
            {
                // Call out to extension process.
                // * May fail!
                // * May never return!
                result = invokable.Invoke(invocationSender);
                success = true;
            }
            finally
            {
                // Report the invocation outcome before processing its result.
                stopwatch.Stop();
                WeakReferenceMessenger.Default.Send<TelemetryExtensionInvokedMessage>(
                    new(extensionId, commandId, commandName, success, (ulong)stopwatch.ElapsedMilliseconds));
            }

            // But if it did succeed, we need to handle the result.
            UnsafeHandleCommandResult(
                result,
                message.OnBeforeShowConfirmation,
                message.ResultHandler,
                message.Context?.Page,
                fallbackContext);
        }
        catch (Exception ex)
        {
            // Telemetry: Track errors for session metrics
            WeakReferenceMessenger.Default.Send<ErrorOccurredMessage>(new());

            // TODO: It would be better to do this as a page exception, rather
            // than a silent log message.
            CoreLogger.LogError("Failed to invoke command", ex);
        }
        finally
        {
            invocationLease?.Dispose();
            lock (_invokeLock)
            {
                _handleInvokeTask = null;
            }
        }
    }

    private void UnsafeHandleCommandResult(
        ICommandResult? result,
        Action? onBeforeShowConfirmation = null,
        Func<ICommandResult, bool>? resultHandler = null,
        PageViewModel? sourcePage = null,
        FallbackQueryContext? fallbackContext = null)
    {
        if (result is null)
        {
            // No result, nothing to do.
            return;
        }

        var kind = result.Kind;
        CoreLogger.LogDebug($"handling {kind.ToString()}");

        WeakReferenceMessenger.Default.Send<TelemetryInvokeResultMessage>(new(kind));
        if (resultHandler?.Invoke(result) == true)
        {
            return;
        }

        switch (kind)
        {
            case CommandResultKind.Dismiss:
                {
                    // Reset the palette to the main page and dismiss
                    GoHome(withAnimation: false, focusSearch: false);
                    WeakReferenceMessenger.Default.Send(new DismissMessage());
                    break;
                }

            case CommandResultKind.GoHome:
                {
                    // Go back to the main page, but keep it open
                    GoHome();
                    break;
                }

            case CommandResultKind.GoBack:
                {
                    GoBack();
                    break;
                }

            case CommandResultKind.Hide:
                {
                    // Keep this page open, but hide the palette.
                    WeakReferenceMessenger.Default.Send(new DismissMessage());
                    break;
                }

            case CommandResultKind.KeepOpen:
                {
                    // Do nothing.
                    break;
                }

            case CommandResultKind.Confirm:
                {
                    if (result.Args is IConfirmationArgs a)
                    {
                        // Give the original sender (e.g. the dock) a chance to
                        // prepare UI before the confirmation dialog surfaces.
                        try
                        {
                            onBeforeShowConfirmation?.Invoke();
                        }
                        catch (Exception ex)
                        {
                            CoreLogger.LogError(ex.ToString());
                        }

                        // The dialog outlives this method, so it needs its own reference
                        // on the snapshot.
                        IDisposable? confirmationLease = null;
                        if (fallbackContext is not null
                            && !fallbackContext.TryAcquireSnapshotLease(out confirmationLease))
                        {
                            break;
                        }

                        WeakReferenceMessenger.Default.Send<ShowConfirmationMessage>(
                            new(a, fallbackContext, confirmationLease));
                    }

                    break;
                }

            case CommandResultKind.ShowToast:
                {
                    if (result.Args is IToastArgs a)
                    {
                        // Extensions built against newer SDKs can attach an icon
                        // and an action command via IToastArgs2.
                        IconInfoViewModel? icon = null;
                        CommandViewModel? command = null;
                        if (a is IToastArgs2 a2)
                        {
                            if (a2.Icon is not null)
                            {
                                icon = new IconInfoViewModel(a2.Icon);
                                icon.InitializeProperties();
                            }

                            var toastCommand = a2.Command;
                            if (toastCommand is not null)
                            {
                                command = new CommandViewModel(toastCommand, new(sourcePage ?? CurrentPage));
                                command.InheritFallbackContext(fallbackContext);
                                command.InitializeProperties();
                            }
                        }

                        // The toast holds the command until it closes, so it needs its own
                        // reference on the snapshot. A toast without a command reads nothing
                        // from the snapshot and needs none.
                        IDisposable? toastLease = null;
                        if (command is not null && fallbackContext is not null
                            && !fallbackContext.TryAcquireSnapshotLease(out toastLease))
                        {
                            break;
                        }

                        WeakReferenceMessenger.Default.Send<ShowToastMessage>(new(a.Message, icon, command, toastLease));
                        UnsafeHandleCommandResult(a.Result, onBeforeShowConfirmation, resultHandler, sourcePage, fallbackContext);
                    }

                    break;
                }
        }
    }

    // Used when a command result should take us back to the home page.
    // This will clear the search on the main page.
    public void GoHome(bool withAnimation = true, bool focusSearch = true)
    {
        _rootPageService.GoHome();
        GoHomeRequested?.Invoke(this, new(withAnimation, focusSearch));
    }

    // The Dock can change the shared results while the palette keeps its search box.
    public void RestoreHomeSearch() => (CurrentPage as ListViewModel)?.RestoreHomeSearch();

    // Used when the user navigates back, to the home page. This should _not_
    // clear the search on the main page. See GH #41737
    public void OnNavigatedHome()
    {
        _rootPageService.GoHome();
    }

    /// <summary>
    /// Resets navigation to the root page, clearing any transient state.
    /// Use when entering from a hotkey while the palette may already be
    /// showing a transient dock page.
    /// </summary>
    public void ResetToHome()
    {
        _currentlyTransient = false;
        _rootPageService.GoHome();
        WeakReferenceMessenger.Default.Send<PerformCommandMessage>(new(_rootCommand));
    }

    public void GoBack(bool withAnimation = true, bool focusSearch = true)
    {
        GoBackRequested?.Invoke(this, new(withAnimation, focusSearch));
    }

    public void Receive(HandleCommandResultMessage message)
    {
        if (message.DockRoute is not null)
        {
            return;
        }

        UnsafeHandleCommandResult(
            message.Result.Unsafe,
            message.OnBeforeShowConfirmation,
            message.ResultHandler,
            message.Context?.Page,
            message.FallbackContext);
    }

    public void Receive(WindowHiddenMessage message)
    {
        // If the window was hidden while we had a transient page, we need to reset that state.
        if (_currentlyTransient)
        {
            _currentlyTransient = false;

            // navigate back to the main page without animation
            GoHome(withAnimation: false, focusSearch: false);
            WeakReferenceMessenger.Default.Send<PerformCommandMessage>(new(_rootCommand));
        }
    }

    public void CancelNavigation()
    {
        _navigationCts?.Cancel();
    }

    public void Dispose()
    {
        _handleInvokeTask?.Dispose();
        _navigationCts?.Dispose();

        GC.SuppressFinalize(this);
    }
}
