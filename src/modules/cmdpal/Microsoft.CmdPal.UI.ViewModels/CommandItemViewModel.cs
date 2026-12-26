// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics.CodeAnalysis;
using Microsoft.CmdPal.Common;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.Common.Text;
using Microsoft.CmdPal.UI.ViewModels.Commands;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.ApplicationModel.DataTransfer;

namespace Microsoft.CmdPal.UI.ViewModels;

[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
public partial class CommandItemViewModel : ExtensionObjectViewModel, ICommandBarContext, IPrecomputedListItem
{
    public ExtensionObject<ICommandItem> Model => _commandItemModel;

    private readonly IContextMenuFactory? _contextMenuFactory;

    private readonly Lock _contextItemsLock = new();
    private readonly List<IContextItemViewModel> _contextItems = [];
    private volatile int _contextMenuFactoryVersion;
    private volatile int _contextItemsVersion;
    private volatile CommandContextSnapshot _snapshot = CommandContextSnapshot.Empty;

    private ExtensionObject<IExtendedAttributesProvider>? ExtendedAttributesProvider { get; set; }

    public string? DockCommandId { get; private set; }

    private readonly ExtensionObject<ICommandItem> _commandItemModel = new(null);
    private CommandContextItemViewModel? _defaultCommandContextItemViewModel;

    private FuzzyTargetCache _titleCache;
    private FuzzyTargetCache _subtitleCache;

    private ExtensionPropertySubscription _modelSubscription;

    internal InitializedState Initialized { get; private set; } = InitializedState.Uninitialized;

    // Use this atomic gate for lifetime checks; InitializedState.CleanedUp is recorded after teardown.
    protected bool IsCleanedUp => _modelSubscription.IsClosed;

    protected bool IsFastInitialized => IsInErrorState || Initialized.HasFlag(InitializedState.FastInitialized);

    protected bool IsInitialized => IsInErrorState || Initialized.HasFlag(InitializedState.Initialized);

    protected bool IsSelectedInitialized => IsInErrorState || Initialized.HasFlag(InitializedState.SelectionInitialized);

    public bool IsContextMenuStale => IsSelectedInitialized && !IsInErrorState && !IsCleanedUp &&
        _contextMenuFactory is not null && _contextMenuFactoryVersion != _contextMenuFactory.Version;

    public bool IsContextMenuItem { get; protected init; }

    public bool IsInErrorState => Initialized.HasFlag(InitializedState.Error);

    // These are properties that are "observable" from the extension object
    // itself, in the sense that they get raised by PropChanged events from the
    // extension. However, we don't want to actually make them
    // [ObservableProperty]s, because PropChanged comes in off the UI thread,
    // and ObservableProperty is not smart enough to raise the PropertyChanged
    // on the UI thread.
    public string Name => Command.Name;

    private string _itemTitle = string.Empty;

    protected string ItemTitle => _itemTitle;

    public virtual string Title => string.IsNullOrEmpty(_itemTitle) ? Name : _itemTitle;

    public virtual string Subtitle { get; private set; } = string.Empty;

    private IconInfoViewModel _icon = new(null);

    public IconInfoViewModel Icon => _icon.IsSet ? _icon : Command.Icon;

    /// <summary>
    /// The command and whether we own it, held as a single immutable pair.
    /// </summary>
    private CommandOwnership _commandState;

    /// <summary>
    /// Gets the command backing this item.
    /// </summary>
    /// <remarks>
    /// Read-only on purpose. Assigning it directly would silently drop the  previous view-model without unsubscribing it,
    /// which strands it and its extension command across the process boundary for good.
    /// Mutate it through <see cref="ReplaceOwnedCommand"/> when this item owns the command,
    /// or <see cref="BorrowCommand"/> when it is holding one owned elsewhere.
    /// </remarks>
    public CommandViewModel Command => _commandState.Command;

    protected Lock ContextItemsLock => _contextItemsLock;

    protected List<IContextItemViewModel> UnsafeContextItems => _contextItems;

    /// <summary>
    /// Identifies child-entry rebuilds for SDK adapters. Synthetic-primary and visibility
    /// changes leave this value unchanged.
    /// </summary>
    internal int ContextItemsVersion => _contextItemsVersion;

    /// <summary>
    /// Gets whether this command has child actions and opens a submenu, even while their names are empty.
    /// A synthetic entry for the command itself does not make it a submenu.
    /// </summary>
    public bool HasSubmenu => _snapshot.HasSubmenu;

    public bool HasOverflowCommands => _snapshot.HasOverflowCommands;

    public string SecondaryCommandName => _snapshot.SecondaryCommand?.Name ?? string.Empty;

    public CommandItemViewModel? PrimaryCommand => this;

    // Nested menus do not inherit the root primary action's Enter hint.
    internal CommandContextItemViewModel? PrimaryMenuItem => IsContextMenuItem ? null : _defaultCommandContextItemViewModel;

    public CommandItemViewModel? SecondaryCommand => _snapshot.SecondaryCommand;

    // Fast initialization publishes the synthetic primary entry before SDK child actions are loaded.
    public bool CanOpenContextMenu =>
        _snapshot.AllCommands.Any(item => item is CommandItemViewModel command && command.ShouldBeVisible);

    public bool ShouldBeVisible => !string.IsNullOrEmpty(Name);

    public bool HasTitle => !string.IsNullOrEmpty(Title);

    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);

    public virtual bool HasText => HasTitle || HasSubtitle;

    public DataPackageView? DataPackage { get; private set; }

    public IReadOnlyList<IContextItemViewModel> AllCommands => _snapshot.AllCommands;

    private static readonly IconInfoViewModel _errorIcon;

    static CommandItemViewModel()
    {
        _errorIcon = new(new IconInfo("\uEA39")); // ErrorBadge
        _errorIcon.InitializeProperties();
    }

    public CommandItemViewModel(
        ExtensionObject<ICommandItem> item,
        WeakReference<IPageContext> errorContext,
        IContextMenuFactory? contextMenuFactory)
        : this(item, errorContext, contextMenuFactory, null)
    {
    }

    internal CommandItemViewModel(
        ExtensionObject<ICommandItem> item,
        WeakReference<IPageContext> errorContext,
        IContextMenuFactory? contextMenuFactory,
        FallbackQueryContext? fallbackContext)
        : base(errorContext)
    {
        _commandItemModel = item;
        _contextMenuFactory = contextMenuFactory;
        InheritFallbackContext(fallbackContext);
        _commandState = new(ShareFallbackContext(new CommandViewModel(null, errorContext)), Owned: true);
    }

    public void FastInitializeProperties()
    {
        if (IsFastInitialized || IsCleanedUp)
        {
            return;
        }

        var model = _commandItemModel.Unsafe;
        if (model is null)
        {
            return;
        }

        if (!UnsafeFetchCommand(model))
        {
            return;
        }

        _itemTitle = model.Title;
        Subtitle = model.Subtitle;
        _titleCache.Invalidate();
        _subtitleCache.Invalidate();
        TryCreateDefaultCommandContextItem();

        Initialized |= InitializedState.FastInitialized;
    }

    //// Called from ListViewModel on background thread started in ListPage.xaml.cs
    public override void InitializeProperties()
    {
        if (IsInitialized || IsCleanedUp)
        {
            return;
        }

        if (!IsFastInitialized)
        {
            FastInitializeProperties();
        }

        var model = _commandItemModel.Unsafe;
        if (model is null || IsCleanedUp)
        {
            return;
        }

        InitializeOwnedCommandProperties();

        var icon = model.Icon;
        if (icon is not null)
        {
            _icon = new(icon);
            _icon.InitializeProperties();
        }

        // The primary context item can exist before the icons load
        UpdateDefaultContextItemIcon();

        // TODO: Do these need to go into FastInit?
        SubscribeToChanges(model);
        if (IsCleanedUp)
        {
            return;
        }

        UpdateProperty(nameof(Name));
        UpdateProperty(nameof(Title));
        UpdateProperty(nameof(Subtitle));
        UpdateProperty(nameof(Icon));

        // Load-bearing: if you don't raise a IsInitialized here, then
        // host adapters will never know what the command's ID is, so they
        // will never be able to load Hotkeys & aliases
        UpdateProperty(nameof(IsInitialized));

        if (model is IExtendedAttributesProvider extendedAttributesProvider)
        {
            ExtendedAttributesProvider = new ExtensionObject<IExtendedAttributesProvider>(extendedAttributesProvider);
            UpdateExtendedAttributes(GetExtendedAttributes());
        }

        Initialized |= InitializedState.Initialized;
    }

    public virtual void SlowInitializeProperties()
    {
        if (IsSelectedInitialized || IsCleanedUp)
        {
            if (IsContextMenuStale)
            {
                RefreshContextMenuSynchronous();
            }

            return;
        }

        if (!IsInitialized)
        {
            InitializeProperties();
        }

        var model = _commandItemModel.Unsafe;
        if (model is null || IsCleanedUp)
        {
            return;
        }

        BuildAndInitContextMenu();

        TryCreateDefaultCommandContextItem();

        lock (_contextItemsLock)
        {
            RefreshContextMenuSnapshotUnsafe();
        }

        Initialized |= InitializedState.SelectionInitialized;
        NotifyContextMenuChanged();
        UpdateProperty(nameof(IsSelectedInitialized));
    }

    public bool SafeFastInit()
    {
        try
        {
            FastInitializeProperties();
            return true;
        }
        catch (Exception ex)
        {
            CoreLogger.LogError("error fast initializing CommandItemViewModel", ex);
            ReplaceOwnedCommand(null);
            _itemTitle = "Error";
            Subtitle = "Item failed to load";
            ClearContextMenu();
            _icon = _errorIcon;
            _titleCache.Invalidate();
            _subtitleCache.Invalidate();
            Initialized |= InitializedState.Error;
        }

        return false;
    }

    public bool SafeSlowInit()
    {
        try
        {
            SlowInitializeProperties();
            return true;
        }
        catch (Exception ex)
        {
            Initialized |= InitializedState.Error;
            CoreLogger.LogError("error slow initializing CommandItemViewModel", ex);
        }

        return false;
    }

    public bool SafeInitializeProperties()
    {
        try
        {
            InitializeProperties();
            return true;
        }
        catch (Exception ex)
        {
            CoreLogger.LogError("error initializing CommandItemViewModel", ex);
            ReplaceOwnedCommand(null);
            _itemTitle = "Error";
            Subtitle = "Item failed to load";
            ClearContextMenu();
            _icon = _errorIcon;
            _titleCache.Invalidate();
            _subtitleCache.Invalidate();
            Initialized |= InitializedState.Error;
        }

        return false;
    }

    private void SubscribeToChanges(ICommandItem model)
    {
        if (_modelSubscription.TrySubscribe(model, Model_PropChanged))
        {
            SubscribeToCommand(Command);
        }
    }

    private void SubscribeToCommand(CommandViewModel command)
    {
        if (IsCleanedUp)
        {
            return;
        }

        // A host adapter can report the same borrowed command more than once.
        command.PropertyChanged -= Command_PropertyChanged;
        command.PropertyChanged += Command_PropertyChanged;
        if (IsCleanedUp || !ReferenceEquals(command, Command))
        {
            command.PropertyChanged -= Command_PropertyChanged;
        }
    }

    private void Model_PropChanged(object sender, IPropChangedEventArgs args)
    {
        if (IsCleanedUp)
        {
            return;
        }

        try
        {
            FetchProperty(args.PropertyName);
        }
        catch (Exception ex)
        {
            ShowException(ex, _commandItemModel?.Unsafe?.Title);
        }
    }

    protected virtual void FetchProperty(string propertyName)
    {
        var model = this._commandItemModel.Unsafe;
        if (model is null)
        {
            return; // throw?
        }

        switch (propertyName)
        {
            case nameof(Command):
                var currentIcon = Icon;
                if (!UnsafeFetchCommand(model))
                {
                    return;
                }

                InitializeOwnedCommandProperties();
                SubscribeToCommand(Command);

                // Extensions based on Command Palette SDK < 0.3 CommandItem class won't notify when Title changes because Command
                // or Command.Name change. This is a workaround to ensure that the Title is always up-to-date for extensions with old SDK.
                _itemTitle = model.Title;

                if (_defaultCommandContextItemViewModel is not null)
                {
                    _defaultCommandContextItemViewModel.BorrowCommand(Command);
                    _defaultCommandContextItemViewModel.UpdateTitle(_itemTitle);
                    UpdateDefaultContextItemIcon();
                }
                else
                {
                    TryCreateDefaultCommandContextItem();
                }

                UpdateProperty(nameof(Name));
                UpdateProperty(nameof(Title));

                // A needless notification restarts icon loading
                if (!ReferenceEquals(currentIcon, Icon))
                {
                    UpdateProperty(nameof(Icon));
                }

                UpdateProperty(nameof(HasText));
                UpdateProperty(nameof(CanOpenContextMenu));
                break;

            case nameof(Title):
                _itemTitle = model.Title;
                _titleCache.Invalidate();
                UpdateProperty(nameof(HasText));
                break;

            case nameof(Subtitle):
                var modelSubtitle = model.Subtitle;
                this.Subtitle = modelSubtitle;
                _defaultCommandContextItemViewModel?.Subtitle = modelSubtitle;
                _subtitleCache.Invalidate();
                UpdateProperty(nameof(HasText));
                break;

            case nameof(Icon):
                var oldIcon = _icon;
                _icon = new(model.Icon);
                _icon.InitializeProperties();
                if (oldIcon.IsSet || _icon.IsSet)
                {
                    UpdateProperty(nameof(Icon));
                }

                UpdateDefaultContextItemIcon();

                break;

            case nameof(model.MoreCommands):
                BuildAndInitContextMenu();
                NotifyContextMenuChanged();
                return;
            case nameof(DataPackage):
                UpdateDataPackage(GetExtendedAttributes());
                break;
            case "Properties":
                UpdateExtendedAttributes(GetExtendedAttributes());
                break;
        }

        UpdateProperty(propertyName);
    }

    private void Command_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (IsCleanedUp)
        {
            return;
        }

        var propertyName = e.PropertyName;
        var model = _commandItemModel.Unsafe;
        if (model is null)
        {
            return;
        }

        switch (propertyName)
        {
            case nameof(Command.Name):
                // Extensions based on Command Palette SDK < 0.3 CommandItem class won't notify when Title changes because Command
                // or Command.Name change. This is a workaround to ensure that the Title is always up-to-date for extensions with old SDK.
                _itemTitle = model.Title;
                _titleCache.Invalidate();
                UpdateProperty(nameof(Title), nameof(Name));
                UpdateProperty(nameof(CanOpenContextMenu));

                if (_defaultCommandContextItemViewModel is not null)
                {
                    _defaultCommandContextItemViewModel.UpdateTitle(Command.Name);
                }
                else
                {
                    TryCreateDefaultCommandContextItem();
                }

                break;

            case nameof(Command.Icon):
                UpdateDefaultContextItemIcon();

                // Our own icon have precedence over the command icon
                if (!_icon.IsSet)
                {
                    UpdateProperty(nameof(Icon));
                }

                break;
        }
    }

    /// <summary>
    /// Creates <see cref="_defaultCommandContextItemViewModel"/> when it does not exist
    /// yet and the current command has a non-empty name. This covers the case
    /// where an extension initially exposes a <c>NoOpCommand</c> (empty name)
    /// and later switches to a concrete command after <see cref="SlowInitializeProperties"/> has already run.
    /// When a new instance is created, the snapshot is refreshed and
    /// <see cref="AllCommands"/> is notified.
    /// </summary>
    private void TryCreateDefaultCommandContextItem()
    {
        if (IsCleanedUp || _defaultCommandContextItemViewModel is not null)
        {
            return;
        }

        // We only synthesize the primary entry when the command is already
        // usable; a null/empty primary must still fall back to late
        // menu opening through child actions.
        var command = Command;
        if (string.IsNullOrEmpty(command.Name) || !command.IsSet)
        {
            return;
        }

        var commandModel = command.Model.Unsafe;

        // Set the cached title first so the SDK item does not resolve it through ICommand.Name.
        var contextItem = new CommandContextItem(command.Name) { Command = commandModel };
        var defaultContextItem = new CommandContextItemViewModel(contextItem, PageContext, FallbackContext)
        {
            _itemTitle = Name,
            Subtitle = Subtitle,

            // TODO this probably should just be a CommandContextItemViewModel(CommandItemViewModel) ctor, or a copy ctor or whatever
            // Anything we set manually here must stay in sync with the corresponding properties on CommandItemViewModel.
        };

        // The synthesized entry stands in for this item's own command, so it
        // shares the view-model rather than building a second one for the same
        // extension object.
        defaultContextItem.BorrowCommand(command);

        var published = false;
        lock (_contextItemsLock)
        {
            if (!IsCleanedUp && _defaultCommandContextItemViewModel is null && ReferenceEquals(command, Command))
            {
                _defaultCommandContextItemViewModel = defaultContextItem;
                RefreshContextMenuSnapshotUnsafe();
                published = true;
            }
        }

        if (!published)
        {
            defaultContextItem.SafeCleanup();
            return;
        }

        UpdateDefaultContextItemIcon();
        UpdateProperty(nameof(AllCommands));
    }

    private void UpdateDefaultContextItemIcon() =>

        // Command icon takes precedence over our icon on the primary command
        _defaultCommandContextItemViewModel?.UpdateIcon(Command.Icon.HasAnyIcon ? Command.Icon : _icon);

    private void UpdateTitle(string? title)
    {
        _itemTitle = title ?? string.Empty;
        _titleCache.Invalidate();
        UpdateProperty(nameof(Title));
    }

    private void UpdateIcon(IIconInfo? iconInfo)
    {
        _icon = new(iconInfo);
        _icon.InitializeProperties();
        UpdateProperty(nameof(Icon));
    }

    protected virtual void UpdateExtendedAttributes(IDictionary<string, object?>? properties)
    {
        UpdateDataPackage(properties);
        DockCommandId = properties?.TryGetValue(WellKnownExtensionAttributes.DockCommandId, out var dockCommandId) == true
            ? dockCommandId as string
            : null;
    }

    private void UpdateDataPackage(IDictionary<string, object?>? properties)
    {
        DataPackage =
            properties?.TryGetValue(WellKnownExtensionAttributes.DataPackage, out var dataPackageView) == true &&
            dataPackageView is DataPackageView view
                ? view
                : null;
        UpdateProperty(nameof(DataPackage));
    }

    public FuzzyTarget GetTitleTarget(IPrecomputedFuzzyMatcher matcher)
        => _titleCache.GetOrUpdate(matcher, Title);

    public FuzzyTarget GetSubtitleTarget(IPrecomputedFuzzyMatcher matcher)
        => _subtitleCache.GetOrUpdate(matcher, Subtitle);

    /// <summary>
    /// Fetches the current command on the background thread under the caller's exception handler.
    /// </summary>
    private bool UnsafeFetchCommand(ICommandItem model)
    {
        if (IsCleanedUp)
        {
            return false;
        }

        // This managed class check cannot query an extension's COM interfaces.
        if (model is CommandItemViewModelAdapter adapter && adapter.CommandViewModel is { } command)
        {
            return BorrowCommand(command);
        }

        return ReplaceOwnedCommand(model.Command);
    }

    /// <summary>
    /// Creates and owns a new command view-model, releasing the previous command according to its ownership.
    /// </summary>
    private bool ReplaceOwnedCommand(ICommand? model)
    {
        if (IsCleanedUp)
        {
            return false;
        }

        var command = ShareFallbackContext(new CommandViewModel(model, PageContext));

        // Publish only after the command's cached identity and type flags are ready.
        command.FastInitializeProperties();
        CommandOwnership? replaced = null;
        lock (_contextItemsLock)
        {
            if (!IsCleanedUp)
            {
                replaced = Interlocked.Exchange(ref _commandState, new CommandOwnership(command, Owned: true));
            }
        }

        if (replaced is null)
        {
            command.SafeCleanup();
            return false;
        }

        ReleaseReplaced(replaced, command);
        return !IsCleanedUp;
    }

    /// <summary>
    /// Points <see cref="Command"/> at a view-model owned by someone else.
    /// </summary>
    /// <remarks>
    /// The borrowed instance is never cleaned up here - that is its owner's job.
    /// </remarks>
    private bool BorrowCommand(CommandViewModel command)
    {
        CommandOwnership replaced;
        lock (_contextItemsLock)
        {
            if (IsCleanedUp)
            {
                return false;
            }

            replaced = Interlocked.Exchange(ref _commandState, new CommandOwnership(command, Owned: false));
        }

        ReleaseReplaced(replaced, command);
        return !IsCleanedUp;
    }

    private void InitializeOwnedCommandProperties()
    {
        if (_commandState.Owned)
        {
            _commandState.Command.InitializeProperties();
        }
    }

    /// <summary>
    /// Cleans up a displaced command, if we owned it and it is not the one that just took its place.
    /// </summary>
    private void ReleaseReplaced(CommandOwnership replaced, CommandViewModel current)
    {
        if (ReferenceEquals(replaced.Command, current))
        {
            return;
        }

        // Detach regardless of ownership: this item attaches its own handler to
        // whichever command it is showing, borrowed or not, so the handler has to
        // come off whenever that command is swapped out.
        replaced.Command.PropertyChanged -= Command_PropertyChanged;

        if (replaced.Owned)
        {
            replaced.Command.SafeCleanup();
        }
    }

    /// <remarks>
    /// * Does call SlowInitializeProperties on the created items.
    /// * does NOT call UpdateProperty ; caller must do that.
    /// </remarks>
    private void BuildAndInitContextMenu()
    {
        var model = _commandItemModel.Unsafe;
        if (model is null)
        {
            return;
        }

        var factory = _contextMenuFactory ?? DefaultContextMenuFactory.Instance;
        var version = factory.Version;
        var more = model.MoreCommands;
        var results = factory.UnsafeBuildAndInitMoreCommands(more, this);

        List<IContextItemViewModel>? freedItems;
        lock (_contextItemsLock)
        {
            ListHelpers.InPlaceUpdateList(_contextItems, results, out freedItems);
            _contextMenuFactoryVersion = version;
            RefreshContextMenuSnapshotUnsafe(contextItemsChanged: true);
        }

        freedItems.OfType<CommandContextItemViewModel>()
                  .ToList()
                  .ForEach(c => c.SafeCleanup());
    }

    public void RefreshContextMenu()
    {
        Task.Run(RefreshContextMenuSynchronous);
    }

    private void RefreshContextMenuSynchronous()
    {
        try
        {
            BuildAndInitContextMenu();
            NotifyContextMenuChanged();
        }
        catch (Exception ex)
        {
            // Handle any exceptions that might occur during the refresh process
            CoreLogger.LogError("Error refreshing context menu in CommandItemViewModel", ex);
            ShowException(ex, _commandItemModel?.Unsafe?.Title);
        }
    }

    protected override void UnsafeCleanup()
    {
        var wasSubscribed = _modelSubscription.Close();
        base.UnsafeCleanup();

        List<IContextItemViewModel> freedItems;
        CommandContextItemViewModel? freedDefault;
        lock (_contextItemsLock)
        {
            freedItems = [.. _contextItems];
            _contextItems.Clear();

            // Null out here so the single RefreshContextMenuSnapshotUnsafe call
            // publishes a menu that excludes the default command.
            freedDefault = _defaultCommandContextItemViewModel;
            _defaultCommandContextItemViewModel = null;

            RefreshContextMenuSnapshotUnsafe(contextItemsChanged: true);
        }

        // Cleanup outside lock to avoid holding it during RPC calls
        freedItems.OfType<CommandContextItemViewModel>()
                  .ToList()
                  .ForEach(c => c.SafeCleanup());
        freedDefault?.SafeCleanup();

        // _listItemIcon.SafeCleanup();
        _icon = new(null); // necessary?

        // One read of the pair, so a replacement racing this teardown cannot
        // leave us cleaning up a command against the wrong ownership flag.
        var commandState = _commandState;
        commandState.Command.PropertyChanged -= Command_PropertyChanged;

        // Only tear down a command this item built. The synthesized default
        // context item borrows its parent's, and cleaning that up from here
        // would pull it out from under an item that is still using it.
        if (commandState.Owned)
        {
            commandState.Command.SafeCleanup();
        }

        if (wasSubscribed)
        {
            var model = _commandItemModel.Unsafe;
            if (model is not null)
            {
                model.PropChanged -= Model_PropChanged;
            }
        }
    }

    public override void SafeCleanup()
    {
        base.SafeCleanup();
        Initialized |= InitializedState.CleanedUp;
    }

    private void ContextItem_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Name) || sender is not CommandContextItemViewModel command)
        {
            return;
        }

        bool rolesChanged;
        lock (_contextItemsLock)
        {
            // A queued notification may arrive after the entry was replaced.
            if (!_contextItems.Contains(command))
            {
                return;
            }

            var previousSnapshot = _snapshot;
            RefreshContextMenuSnapshotUnsafe();
            rolesChanged = !ReferenceEquals(previousSnapshot, _snapshot);
        }

        if (rolesChanged)
        {
            NotifyContextMenuChanged();
        }
        else if (ReferenceEquals(command, SecondaryCommand))
        {
            UpdateProperty(nameof(SecondaryCommandName));
        }
    }

    /// <summary>
    /// Updates the cached menu while <see cref="ContextItemsLock"/> is held.
    /// </summary>
    /// <param name="contextItemsChanged">
    /// Must be <see langword="true"/> after any change to <see cref="UnsafeContextItems"/>,
    /// including replacements or reordering that leave its count unchanged. This rebuilds
    /// the entry snapshot and updates subscriptions and the SDK adapter version.
    /// </param>
    protected void RefreshContextMenuSnapshotUnsafe(bool contextItemsChanged = false)
    {
        if (contextItemsChanged)
        {
            foreach (var command in _snapshot.AllCommands.OfType<CommandContextItemViewModel>())
            {
                command.PropertyChangedBackground -= ContextItem_PropertyChanged;
            }

            foreach (var command in _contextItems.OfType<CommandContextItemViewModel>())
            {
                command.PropertyChangedBackground += ContextItem_PropertyChanged;
            }

            _contextItemsVersion++;
        }

        CommandContextItemViewModel? secondary = null;
        var hasSubmenu = false;
        var hasOverflowCommands = false;
        foreach (var item in _contextItems)
        {
            if (item is not CommandContextItemViewModel command)
            {
                continue;
            }

            hasSubmenu = true;
            if (!command.ShouldBeVisible)
            {
                continue;
            }

            if (secondary is null)
            {
                secondary = command;
            }
            else
            {
                hasOverflowCommands = true;
                break;
            }
        }

        // Child name updates can change action roles without changing the menu entries.
        var allCommands = _snapshot.AllCommands;
        var entryCount = _contextItems.Count + (_defaultCommandContextItemViewModel is null ? 0 : 1);
        if (contextItemsChanged || allCommands.Length != entryCount)
        {
            allCommands = _defaultCommandContextItemViewModel is null
                ? [.. _contextItems]
                : [_defaultCommandContextItemViewModel, .. _contextItems];
        }

        if (ReferenceEquals(allCommands, _snapshot.AllCommands) &&
            ReferenceEquals(this, _snapshot.PrimaryCommand) &&
            ReferenceEquals(secondary, _snapshot.SecondaryCommand) &&
            hasOverflowCommands == _snapshot.HasOverflowCommands &&
            hasSubmenu == _snapshot.HasSubmenu)
        {
            return;
        }

        _snapshot = new(allCommands, this, secondary, hasOverflowCommands, hasSubmenu);
    }

    protected void NotifyContextMenuChanged() =>
        UpdateProperty(
            nameof(AllCommands),
            nameof(SecondaryCommand),
            nameof(SecondaryCommandName),
            nameof(HasSubmenu),
            nameof(HasOverflowCommands),
            nameof(CanOpenContextMenu));

    /// <summary>
    /// Copies cached entries back to the SDK for top-level item adapters, excluding the synthetic primary.
    /// </summary>
    internal void CopySdkContextItemsTo(List<IContextItem?> contextItems)
    {
        lock (_contextItemsLock)
        {
            foreach (var item in _contextItems)
            {
                if (item is SeparatorViewModel separator)
                {
                    contextItems.Add(separator);
                }
                else if (item is CommandContextItemViewModel command)
                {
                    contextItems.Add(command.Model.Unsafe);
                }
            }
        }
    }

    private void ClearContextMenu()
    {
        List<IContextItemViewModel> freedItems;
        lock (_contextItemsLock)
        {
            freedItems = [.. _contextItems];
            _contextItems.Clear();
            RefreshContextMenuSnapshotUnsafe(contextItemsChanged: true);
        }

        freedItems.OfType<CommandContextItemViewModel>()
                  .ToList()
                  .ForEach(c => c.SafeCleanup());
    }

    internal IDictionary<string, object?>? GetExtendedAttributes()
    {
        return ExtendedAttributesProvider?.Unsafe?.GetProperties();
    }

    /// <summary>
    /// A command together with whether this item is responsible for cleaning it up.
    /// </summary>
    /// <param name="Command">The command view-model.</param>
    /// <param name="Owned">
    /// <see langword="true"/> when this item constructed <paramref name="Command"/>,
    /// <see langword="false"/> when it is borrowing one owned elsewhere.
    /// </param>
    private sealed record CommandOwnership(CommandViewModel Command, bool Owned);
}

[Flags]
internal enum InitializedState
{
    Uninitialized = 0,
    FastInitialized = 1,
    Initialized = 2,
    SelectionInitialized = 4,
    Error = 8,
    CleanedUp = 16,
}
