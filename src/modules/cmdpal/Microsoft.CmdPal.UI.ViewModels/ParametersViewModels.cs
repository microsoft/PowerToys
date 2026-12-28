// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.Common;
using Microsoft.CmdPal.Common.Messages;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.UI.ViewModels;

/// <summary>
/// View models for parameters. This file has both the viewmodels for all the
/// different run types, and the page view model.
/// </summary>
#pragma warning disable SA1402 // File may only contain a single type
#pragma warning disable SA1649 // File name should match first type name

/// <summary>
/// Base class for all parameter run view models. This includes both labels and
/// parameters that accept values.
/// </summary>
public abstract partial class ParameterRunViewModel : ExtensionObjectViewModel
{
    private ExtensionObject<IParameterRun> _model;

    internal InitializedState Initialized { get; set; } = InitializedState.Uninitialized;

    protected bool IsInitialized => IsInErrorState || Initialized.HasFlag(InitializedState.Initialized);

    public bool IsInErrorState => Initialized.HasFlag(InitializedState.Error);

    internal ParameterRunViewModel(IParameterRun model, WeakReference<IPageContext> context)
        : base(context)
    {
        _model = new(model);
    }

    public override void InitializeProperties()
    {
        if (IsInitialized)
        {
            return;
        }

        var model = _model.Unsafe;
        if (model == null)
        {
            return;
        }

        model.PropChanged += Model_PropChanged;
    }

    private void Model_PropChanged(object sender, IPropChangedEventArgs args)
    {
        try
        {
            CoreLogger.LogDebug($"[{GetType().Name}] PropChanged: {args.PropertyName}");
            FetchProperty(args.PropertyName);
        }
        catch (Exception ex)
        {
            ShowException(ex);
        }
    }

    protected virtual void FetchProperty(string propertyName)
    {
        // Override in derived classes
    }

    protected override void UnsafeCleanup()
    {
        base.UnsafeCleanup();

        // Unsubscribe from the extension model's PropChanged event so we
        // don't keep this view model alive for as long as the extension
        // object lives.
        var model = _model.Unsafe;
        if (model is not null)
        {
            model.PropChanged -= Model_PropChanged;
        }
    }
}

/// <summary>
/// View model for label runs. This is a non-interactive run that just displays
/// text.
/// </summary>
public partial class LabelRunViewModel : ParameterRunViewModel
{
    private ExtensionObject<ILabelRun> _model;

    public string Text { get; set; } = string.Empty;

    public LabelRunViewModel(ILabelRun labelRun, WeakReference<IPageContext> context)
        : base(labelRun, context)
    {
        _model = new(labelRun);
    }

    public override void InitializeProperties()
    {
        base.InitializeProperties();

        var labelRun = _model.Unsafe;
        if (labelRun == null)
        {
            return;
        }

        Text = labelRun.Text;
        UpdateProperty(nameof(Text));

        Initialized = InitializedState.Initialized;
    }

    protected override void FetchProperty(string propertyName)
    {
        var model = this._model.Unsafe;
        if (model is null)
        {
            return; // throw?
        }

        switch (propertyName)
        {
            case nameof(ILabelRun.Text):
                Text = model.Text;
                break;
        }

        UpdateProperty(propertyName);
    }
}

public partial class ParameterValueRunViewModel : ParameterRunViewModel
{
    private ExtensionObject<IParameterValueRun> _model;

    public string PlaceholderText { get; protected set; } = string.Empty;

    public bool NeedsValue { get; protected set; }

    public ParameterValueRunViewModel(IParameterValueRun valueRun, WeakReference<IPageContext> context)
        : base(valueRun, context)
    {
        _model = new(valueRun);
    }

    public override void InitializeProperties()
    {
        base.InitializeProperties();

        var valueRun = _model.Unsafe;
        if (valueRun == null)
        {
            return;
        }

        PlaceholderText = valueRun.PlaceholderText;
        NeedsValue = valueRun.NeedsValue;
        UpdateProperty(nameof(PlaceholderText));
        UpdateProperty(nameof(NeedsValue));

        Initialized = InitializedState.Initialized;
    }

    protected override void FetchProperty(string propertyName)
    {
        // Don't bother with calling base class, because it is a no-op
        var model = this._model.Unsafe;
        if (model is null)
        {
            return; // throw?
        }

        switch (propertyName)
        {
            case nameof(IParameterValueRun.PlaceholderText):
                PlaceholderText = model.PlaceholderText;
                break;
            case nameof(IParameterValueRun.NeedsValue):
                NeedsValue = model.NeedsValue;
                break;
        }

        UpdateProperty(propertyName);
    }
}

public partial class StringParameterRunViewModel : ParameterValueRunViewModel, IDisposable
{
    // Exclusive scheduler ensures writes to the extension's Text property are
    // serialized in the order they were submitted from the UI, so rapid
    // typing can't deliver updates out of order.
    private readonly TaskFactory _writeTaskFactory = new(new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);

    private ExtensionObject<IStringParameterRun> _model;

    private string _modelText = string.Empty;

    // For cancelling in-flight writes when a newer value arrives.
    private CancellationTokenSource? _writeCancellationTokenSource;

    public string TextForUI { get => _modelText; set => SetTextFromUi(value); }

    public StringParameterRunViewModel(IStringParameterRun stringRun, WeakReference<IPageContext> context)
        : base(stringRun, context)
    {
        _model = new(stringRun);
    }

    public override void InitializeProperties()
    {
        base.InitializeProperties();

        var stringRun = _model.Unsafe;
        if (stringRun == null)
        {
            return;
        }

        _modelText = stringRun.Text;
        UpdateProperty(nameof(TextForUI));
    }

    public void SetTextFromUi(string value)
    {
        if (value == _modelText)
        {
            return;
        }

        _modelText = value;

        // Cancel any pending write that hasn't started yet, so we don't push
        // stale values to the extension.
        CancelAndDisposeTokenSource(ref _writeCancellationTokenSource);
        var writeCts = _writeCancellationTokenSource = new CancellationTokenSource();
        var writeToken = writeCts.Token;

        // Hop off to an exclusive scheduler background thread to update the
        // extension. The exclusive scheduler ensures writes are serialized
        // and in-order (mirroring ListViewModel.OnSearchTextBoxUpdated).
        _ = _writeTaskFactory.StartNew(
            () =>
            {
                if (writeToken.IsCancellationRequested)
                {
                    return;
                }

                try
                {
                    var stringRun = _model.Unsafe;
                    if (stringRun != null)
                    {
                        stringRun.Text = value;
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    ShowException(ex);
                }
            },
            writeToken,
            TaskCreationOptions.None,
            _writeTaskFactory.Scheduler!);
    }

    private static void CancelAndDisposeTokenSource(ref CancellationTokenSource? tokenSource)
    {
        var tokenSourceToDispose = Interlocked.Exchange(ref tokenSource, null);
        if (tokenSourceToDispose is null)
        {
            return;
        }

        tokenSourceToDispose.Cancel();
        tokenSourceToDispose.Dispose();
    }

    protected override void UnsafeCleanup()
    {
        base.UnsafeCleanup();

        CancelAndDisposeTokenSource(ref _writeCancellationTokenSource);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        SafeCleanup();
    }

    protected override void FetchProperty(string propertyName)
    {
        var model = this._model.Unsafe;
        if (model is null)
        {
            return; // throw?
        }

        switch (propertyName)
        {
            case nameof(IStringParameterRun.Text):
                var newText = model.Text;
                if (newText != _modelText)
                {
                    _modelText = newText;
                    UpdateProperty(nameof(TextForUI));
                }
                else
                {
                    return;
                }

                break;
        }

        // call the base class at the end, because ParameterValueRunViewModel
        // will handle calling UpdateProperty for the property name
        base.FetchProperty(propertyName);
    }
}

public partial class CommandParameterRunViewModel : ParameterValueRunViewModel, IDisposable
{
    private ExtensionObject<ICommandParameterRun> _model;

    private ListViewModel? _listViewModel;
    private CommandViewModel? _commandViewModel;
    private AppExtensionHost _extensionHost;
    private ICommandProviderContext _providerContext;
    private IContextMenuFactory _contextMenuFactory;

    public bool IsListParameter => _listViewModel != null;

    public ListViewModel? ListViewModel => _listViewModel;

    public string DisplayText { get; set; } = string.Empty;

    public IconInfoViewModel Icon { get; set; } = new(null);

    public string ButtonLabel => !string.IsNullOrEmpty(DisplayText) ? DisplayText : string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the user is actively editing this
    /// list parameter (browsing the list to pick a new value). This is separate
    /// from NeedsValue — a param can have a value but still be in editing mode.
    /// </summary>
    public bool IsEditing { get; set; }

    /// <summary>
    /// Gets a value indicating whether the textbox (rather than the button)
    /// should be shown. True when the param still needs a value, or the user
    /// is actively re-picking.
    /// </summary>
    public bool ShowTextBox => NeedsValue || IsEditing;

    /// <summary>
    /// Enters editing mode — switches the UI from button to textbox so the
    /// user can browse the list to re-pick a value.
    /// </summary>
    public void BeginEditing()
    {
        CoreLogger.LogDebug($"[CommandParameterRunVM] BeginEditing");
        IsEditing = true;
        UpdateProperty(nameof(IsEditing), nameof(ShowTextBox));
    }

    /// <summary>
    /// Exits editing mode — switches the UI back to button if the param
    /// already has a value.
    /// </summary>
    public void CancelEditing()
    {
        CoreLogger.LogDebug($"[CommandParameterRunVM] CancelEditing (was editing: {IsEditing})");
        IsEditing = false;
        UpdateProperty(nameof(IsEditing), nameof(ShowTextBox));
    }

    /// <summary>
    /// Raised when the extension updates value-related properties (DisplayText,
    /// Icon, or NeedsValue). Used by ParametersPageViewModel to exit editing
    /// mode and advance focus.
    /// </summary>
    public event EventHandler? ValueChanged;

    public string SearchBoxText
    {
        get => GetSearchText();
        set => SetSearchText(value);
    }

    public CommandParameterRunViewModel(
        ICommandParameterRun commandRun,
        WeakReference<IPageContext> context,
        AppExtensionHost extensionHost,
        ICommandProviderContext providerContext,
        IContextMenuFactory contextMenuFactory,
        FallbackQueryContext? fallbackContext = null)
        : base(commandRun, context)
    {
        _model = new(commandRun);
        _extensionHost = extensionHost;
        _providerContext = providerContext;
        _contextMenuFactory = contextMenuFactory;
        InheritFallbackContext(fallbackContext);
    }

    public override void InitializeProperties()
    {
        base.InitializeProperties();

        var commandRun = _model.Unsafe;
        if (commandRun == null)
        {
            return;
        }

        DisplayText = commandRun.DisplayText;
        Icon = new(commandRun.Icon);
        if (Icon is not null)
        {
            Icon.InitializeProperties();
        }

        GetHwndMessage msg = new();
        WeakReferenceMessenger.Default.Send(msg);
        var command = commandRun.GetSelectValueCommand((ulong)msg.Hwnd);
        if (command is IListPage list)
        {
            if (PageContext.TryGetTarget(out var pageContext))
            {
                // The list stays valid only while the snapshot that produced this
                // parameter is open. Take the reference before building the list.
                IDisposable? snapshotLease = null;
                if (FallbackContext is not null && !FallbackContext.TryAcquireSnapshotLease(out snapshotLease))
                {
                    return;
                }

                _listViewModel = new ListViewModel(list, pageContext.Scheduler, _extensionHost, _providerContext, _contextMenuFactory);
                _listViewModel.AttachFallbackContext(FallbackContext, snapshotLease);
                if (pageContext is PageViewModel page)
                {
                    _listViewModel.DockRoute = page.DockRoute;
                }

                _listViewModel.InitializeProperties();
                _listViewModel.AttachPresentation(_listViewModel.CreatePresentation());
            }
        }
        else if (command is IInvokableCommand invokable)
        {
            _commandViewModel = ShareFallbackContext(new CommandViewModel(invokable, this.PageContext));
            _commandViewModel.InitializeProperties();
        }

        UpdateProperty(nameof(DisplayText));
        UpdateProperty(nameof(Icon));
    }

    protected override void FetchProperty(string propertyName)
    {
        var model = this._model.Unsafe;
        if (model is null)
        {
            return; // throw?
        }

        switch (propertyName)
        {
            case nameof(ICommandParameterRun.DisplayText):
                DisplayText = model.DisplayText;
                UpdateProperty(nameof(ButtonLabel));
                break;
            case nameof(ICommandParameterRun.Icon):
                Icon = new(model.Icon);
                if (Icon is not null)
                {
                    Icon.InitializeProperties();
                }

                break;
        }

        // call the base class at the end, because ParameterValueRunViewModel
        // will handle calling UpdateProperty for the property name
        base.FetchProperty(propertyName);

        // When the extension updates any value-related property, exit editing
        // mode and notify the page.
        if (propertyName is nameof(NeedsValue)
                         or nameof(ICommandParameterRun.DisplayText)
                         or nameof(ICommandParameterRun.Icon))
        {
            CoreLogger.LogDebug($"[CommandParameterRunVM] Value-related prop changed: {propertyName}, NeedsValue={NeedsValue}, IsEditing={IsEditing}, raising ValueChanged (has subscribers: {ValueChanged != null})");
            CancelEditing();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            CoreLogger.LogDebug($"[CommandParameterRunVM] FetchProperty: {propertyName} (not value-related, no ValueChanged)");
        }
    }

    private string GetSearchText()
    {
        return _listViewModel?.SearchText ?? string.Empty;
    }

    private void SetSearchText(string value)
    {
        _listViewModel?.SearchTextBox = value;
    }

    [RelayCommand]
    public void Invoke()
    {
        if (_commandViewModel == null)
        {
            return;
        }

        var sourcePage = PageContext.TryGetTarget(out var pageContext) ? pageContext as PageViewModel : null;
        var message = new PerformCommandMessage(this._commandViewModel, sourcePage);
        WeakReferenceMessenger.Default.Send(message);
    }

    protected override void UnsafeCleanup()
    {
        base.UnsafeCleanup();

        _ = _listViewModel?.CleanupAsync();
        _listViewModel = null;
        _commandViewModel?.SafeCleanup();
        _commandViewModel = null;
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        SafeCleanup();
    }
}

public partial class ParametersPageViewModel : PageViewModel, IDisposable
{
    private ExtensionObject<IParametersPage> _model;

    public override bool IsInitialized
    {
        get => base.IsInitialized; protected set
        {
            base.IsInitialized = value;
            UpdateCommand();
        }
    }

    public List<ParameterRunViewModel> Items { get; set; } = [];

    /// <summary>
    /// Gets the command shown once every parameter has a value.
    /// </summary>
    /// <remarks>
    /// Mutate through <see cref="ReplaceCommand"/>. Assigning directly drops the
    /// outgoing item without revoking its subscriptions, which strands it and its
    /// extension command across the process boundary for good.
    /// </remarks>
    public CommandItemViewModel Command => _command;

    private CommandItemViewModel _command;

    public bool ShowCommand =>
        IsInitialized &&
        IsLoading == false &&
        !NeedsAnyValues()
        ;

    private ListViewModel? _activeListViewModel;

    public ListViewModel? ActiveListViewModel
    {
        get => _activeListViewModel;
        private set
        {
            if (ReferenceEquals(_activeListViewModel, value))
            {
                return;
            }

            _activeListViewModel?.SetPresented(false);
            _activeListViewModel?.SuspendForNavigation();
            if (_activeListViewModel is not null)
            {
                _activeListViewModel.CommandBarContextChanged -= ActiveList_CommandBarContextChanged;
                _activeListViewModel.DetailsChanged -= ActiveList_DetailsChanged;
                _activeListViewModel.SearchSuggestionChanged -= ActiveList_SearchSuggestionChanged;
            }

            _activeListViewModel = value;

            if (_activeListViewModel is not null)
            {
                _activeListViewModel.CommandBarContextChanged += ActiveList_CommandBarContextChanged;
                _activeListViewModel.DetailsChanged += ActiveList_DetailsChanged;
                _activeListViewModel.SearchSuggestionChanged += ActiveList_SearchSuggestionChanged;
                if (IsPageActive)
                {
                    _ = _activeListViewModel.ResumeAfterNavigation();
                    _activeListViewModel.SetPresented(IsPresented);
                }
            }

            if (IsPageActive)
            {
                SetCommandBarContext(_activeListViewModel is null && ShowCommand ? Command : null);
                SetDetails(null);
                SetSearchSuggestion(_activeListViewModel?.TextToSuggest ?? string.Empty);
            }

            UpdateProperty(nameof(ActiveListViewModel));
            UpdateProperty(nameof(HasActiveList));
        }
    }

    public bool HasActiveList => _activeListViewModel != null;

    internal override bool OwnsCommandSource(PageViewModel source) =>
        base.OwnsCommandSource(source) || ReferenceEquals(ActiveListViewModel, source);

    private CommandParameterRunViewModel? _activeListParam;

    public void SetActiveListParameter(CommandParameterRunViewModel? param)
    {
        CoreLogger.LogDebug($"[ParametersPageVM] SetActiveListParameter: {(param != null ? "setting" : "clearing")} (was {(_activeListParam != null ? "set" : "null")})");
        _activeListParam = param;
        ActiveListViewModel = param?.ListViewModel;
    }

    private void ActiveList_CommandBarContextChanged(object? sender, PageCommandBarContextChangedEventArgs e)
    {
        if (ReferenceEquals(sender, ActiveListViewModel))
        {
            SetCommandBarContext(e.Context);
        }
    }

    private void ActiveList_DetailsChanged(object? sender, PageDetailsChangedEventArgs e)
    {
        if (ReferenceEquals(sender, ActiveListViewModel))
        {
            SetDetails(e.Details);
        }
    }

    private void ActiveList_SearchSuggestionChanged(object? sender, PageSearchSuggestionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, ActiveListViewModel))
        {
            SetSearchSuggestion(e.Suggestion);
        }
    }

    private readonly Lock _listLock = new();

    private readonly IContextMenuFactory _contextMenuFactory;

    public ParametersPageViewModel(IParametersPage model, TaskScheduler scheduler, AppExtensionHost host, ICommandProviderContext providerContext, IContextMenuFactory contextMenuFactory, FallbackQueryContext? fallbackContext = null)
        : base(model, scheduler, host, providerContext)
    {
        _model = new(model);
        _contextMenuFactory = contextMenuFactory;

        // Take the context as a parameter. PageViewModel.FallbackContext is not set
        // until the factory attaches it, which happens after this constructor returns.
        _command = new(new(null), PageContext, _contextMenuFactory, fallbackContext);
    }

    /// <summary>
    /// Replaces <see cref="Command"/> with a newly built view-model, cleaning up the one being dropped.
    /// </summary>
    private void ReplaceCommand(ICommandItem? model)
    {
        var command = new CommandItemViewModel(new(model), PageContext, _contextMenuFactory, FallbackContext);
        var replaced = Interlocked.Exchange(ref _command, command);

        if (!ReferenceEquals(replaced, command))
        {
            replaced.SafeCleanup();
        }
    }

    //// Run on background thread, from InitializeAsync
    public override void InitializeProperties()
    {
        using var operation = TryBeginPageOperation();
        if (operation is null)
        {
            return;
        }

        base.InitializeProperties();

        var model = _model.Unsafe;
        if (model is null)
        {
            return; // throw?
        }

        ReplaceCommand(model.Command);
        Command.SlowInitializeProperties();

        FetchItems();
    }

    //// Run on background thread, from InitializeAsync or Model_ItemsChanged
    private void FetchItems()
    {
        // Collect all the items into new viewmodels
        Collection<ParameterRunViewModel> newViewModels = [];
        var transferred = false;

        try
        {
            var newItems = _model.Unsafe!.Parameters;
            CoreLogger.LogDebug($"Fetched {newItems.Length} objects");
            foreach (var item in newItems)
            {
                ParameterRunViewModel? itemVm = item switch
                {
                    ILabelRun labelRun => new LabelRunViewModel(labelRun, PageContext),
                    IStringParameterRun stringRun => new StringParameterRunViewModel(stringRun, PageContext),
                    ICommandParameterRun commandRun => new CommandParameterRunViewModel(
                        commandRun,
                        PageContext,
                        this.ExtensionHost,
                        this.ProviderContext,
                        _contextMenuFactory,
                        FallbackContext),
                    _ => null,
                };
                var t = itemVm?.ToString() ?? "unknown";
                CoreLogger.LogDebug($"Parameter item was a {t}");
                if (itemVm != null)
                {
                    // Track before initializing, so we can cleanup in finally
                    newViewModels.Add(itemVm);

                    itemVm.InitializeProperties();
                    itemVm.PropertyChanged += ItemPropertyChanged;

                    if (itemVm is CommandParameterRunViewModel cmdParamVm)
                    {
                        // Lists load eagerly on entry; switching parameters suspends the previous list.
                        if (!IsPageActive)
                        {
                            cmdParamVm.ListViewModel?.SuspendForNavigation();
                        }

                        cmdParamVm.ValueChanged += ListParamValueChanged;
                    }
                }
                else
                {
                    CoreLogger.LogError("Unexpected parameter type");
                }
            }

            // Update the Items collection on the UI thread
            List<ParameterRunViewModel> removedItems = [];
            lock (_listLock)
            {
                // Now that we have new ViewModels for everything from the
                // extension, smartly update our list of VMs
                ListHelpers.InPlaceUpdateList(Items, newViewModels, out removedItems);

                // DO NOT ThrowIfCancellationRequested AFTER THIS! If you do,
                // you'll clean up list items that we've now transferred into
                // .Items
            }

            transferred = true;

            // If we removed items, we need to clean them up, to remove our event handlers
            foreach (var removedItem in removedItems)
            {
                ReleaseItem(removedItem);
            }
        }
        catch (Exception ex)
        {
            CoreLogger.LogError($"Error fetching parameter items: {ex.Message}");
        }
        finally
        {
            // Reading the extension's parameters can throw part-way through.
            // Anything built so far already subscribed, so it has to be torn
            // down rather than dropped.
            if (!transferred)
            {
                foreach (var itemVm in newViewModels)
                {
                    ReleaseItem(itemVm);
                }
            }
        }

        DoOnActivePage(
            () =>
            {
                CoreLogger.LogDebug($"raising parameter items changed, {Items.Count} parameters");
                OnPropertyChanged(nameof(Items)); // This _could_ be promoted to a dedicated ItemsUpdated event if needed
                UpdateCommand();

                RequestSearchFocus();
            });
    }

    /// <summary>
    /// Detaches this page's handlers from an item it is giving up, and cleans it up.
    /// </summary>
    private void ReleaseItem(ParameterRunViewModel item)
    {
        item.PropertyChanged -= ItemPropertyChanged;

        if (item is CommandParameterRunViewModel cmdParam)
        {
            cmdParam.ValueChanged -= ListParamValueChanged;

            // If the active list param is going away, clear the active
            // references so we don't hold on to a disposed ListViewModel.
            if (cmdParam == _activeListParam)
            {
                SetActiveListParameter(null);
            }
        }

        item.SafeCleanup();
    }

    private void UpdateCommand()
    {
        var showCommand = ShowCommand;

        CoreLogger.LogDebug($"showCommand:{showCommand}");

        UpdateProperty(nameof(ShowCommand));

        if (!showCommand || Command.Model.Unsafe is null)
        {
            return;
        }

        UpdateProperty(nameof(Command));

        DoOnActivePage(
           () =>
           {
               SetCommandBarContext(Command);
           });
    }

    private void ItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        CoreLogger.LogDebug($"[ParametersPageVM] ItemPropertyChanged: {e.PropertyName} from {sender?.GetType().Name}, _activeListParam set: {_activeListParam != null}");

        if (e.PropertyName == nameof(ParameterValueRunViewModel.NeedsValue))
        {
            // Marshal to UI thread — PropChanged events from the extension
            // arrive on a background thread, but UpdateCommand touches UI
            // controls.
            //
            // Note: For CommandParameterRunViewModel, advancing focus and
            // clearing the active list is handled exclusively by
            // ListParamValueChanged (subscribed to ValueChanged). That event
            // fires for NeedsValue, DisplayText, and Icon changes, so it
            // covers both first-pick and re-pick. Handling it here as well
            // would risk a double-advance race.
            DoOnActivePage(() =>
            {
                UpdateCommand();
            });
        }
    }

    private void ListParamValueChanged(object? sender, EventArgs e)
    {
        CoreLogger.LogDebug($"[ParametersPageVM] ListParamValueChanged from {sender?.GetType().Name}, _activeListParam set: {_activeListParam != null}, same: {sender == _activeListParam}");

        // Marshal to UI thread - ValueChanged is raised from the extension's
        // PropChanged callback on a background thread, but FocusNextParameter
        // sends a message that ultimately calls ContainerFromItem on a UI control.
        DoOnUiThread(() =>
        {
            using var operation = TryBeginPageOperation();
            if (operation is null)
            {
                return;
            }

            // Reconcile a completed picker while suspended, but only advance focus on the active page.
            if (sender is CommandParameterRunViewModel cmdParam &&
                cmdParam == _activeListParam &&
                !cmdParam.NeedsValue)
            {
                CoreLogger.LogDebug($"[ParametersPageVM] Clearing active list param after value change");
                SetActiveListParameter(null);
                if (IsPageActive)
                {
                    FocusNextParameter(cmdParam);
                }

                UpdateCommand();
            }
            else
            {
                CoreLogger.LogDebug($"[ParametersPageVM] ListParamValueChanged: no action (NeedsValue={(sender as CommandParameterRunViewModel)?.NeedsValue}, isActive={sender == _activeListParam})");
            }
        });
    }

    private bool NeedsAnyValues()
    {
        lock (_listLock)
        {
            foreach (var item in Items)
            {
                if (item is ParameterValueRunViewModel val &&
                    val.NeedsValue)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public void TrySubmit()
    {
        if (ShowCommand)
        {
            var message = new PerformCommandMessage(this.Command, this.Command.Model.Unsafe, this);
            WeakReferenceMessenger.Default.Send(message);
        }
    }

    public void FocusNextParameter(ParameterValueRunViewModel lastParam)
    {
        lock (_listLock)
        {
            var found = false;
            ParameterValueRunViewModel? firstWithoutValue = null;
            foreach (var param in Items)
            {
                if (param == lastParam)
                {
                    found = true;
                    continue;
                }
                else if (param is ParameterValueRunViewModel pv)
                {
                    if (found)
                    {
                        RequestParameterFocus(pv);
                        return;
                    }
                    else if (firstWithoutValue is null && pv.NeedsValue)
                    {
                        firstWithoutValue = pv;
                    }
                }
            }

            if (firstWithoutValue is not null)
            {
                RequestParameterFocus(firstWithoutValue);
            }
        }
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        SafeCleanup();
    }

    internal override void SetPresented(bool presented)
    {
        base.SetPresented(presented);
        ActiveListViewModel?.SetPresented(IsPresented && IsPageActive);
    }

    internal override void SuspendForNavigation()
    {
        base.SuspendForNavigation();
        ActiveListViewModel?.SetPresented(false);
        lock (_listLock)
        {
            foreach (var item in Items.OfType<CommandParameterRunViewModel>())
            {
                item.ListViewModel?.SuspendForNavigation();
            }
        }
    }

    internal override Task ResumeAfterNavigation()
    {
        base.ResumeAfterNavigation();
        UpdateCommand();
        var resume = ActiveListViewModel?.ResumeAfterNavigation() ?? Task.CompletedTask;
        ActiveListViewModel?.SetPresented(IsPresented);
        return resume;
    }

    protected override void OnCleanupRequested()
    {
        lock (_listLock)
        {
            foreach (var item in Items.OfType<CommandParameterRunViewModel>())
            {
                _ = item.ListViewModel?.CleanupAsync();
            }
        }
    }

    protected override void UnsafeCleanup()
    {
        base.UnsafeCleanup();

        // Drop the active list param reference before disposing items so we
        // don't end up pointing at a disposed ListViewModel.
        SetActiveListParameter(null);

        ParameterRunViewModel[] items;
        lock (_listLock)
        {
            items = [.. Items];
            Items.Clear();
        }

        foreach (var item in items)
        {
            ReleaseItem(item);
        }

        _command.SafeCleanup();
    }
}

#pragma warning restore SA1649 // File name should match first type name
#pragma warning restore SA1402 // File may only contain a single type
