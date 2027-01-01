// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.Common;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels;

public partial class ListViewModel : PageViewModel, IDisposable
{
    public const int IncrementalRefresh = -2;

    private static readonly IEqualityComparer<IListItem> VmCacheComparer = new ProxyReferenceEqualityComparer();

    private readonly TaskFactory filterTaskFactory = new(new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);

    // In-proc pages fetch inline from LoadMore; hide this scheduler so work they start doesn't queue behind it.
    private readonly TaskFactory _loadMoreTaskFactory = new(CancellationToken.None, TaskCreationOptions.HideScheduler, TaskContinuationOptions.None, new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);

    private readonly Lock _loadMoreRequestLock = new();

    private Task<bool> _loadMoreTask = Task.FromResult(false);

    // True also covers unknown availability until a background read completes.
    private volatile bool _hasMoreItems = true;

    private Dictionary<IListItem, ListItemViewModel> _vmCache = new(VmCacheComparer);

    // TODO: Do we want a base "ItemsPageViewModel" for anything that's going to have items?

    // Observable from MVVM Toolkit will auto create public properties that use INotifyPropertyChange change
    // https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/observablegroupedcollections for grouping support
    public ObservableCollection<ListItemViewModel> FilteredItems { get; } = [];

    public FiltersViewModel? Filters { get; set; }

    private ObservableCollection<ListItemViewModel> Items { get; set; } = [];

    private readonly ExtensionObject<IListPage> _model;

    // When both locks are needed, take the list lock before the fetch-state lock.
    private readonly Lock _fetchStateLock = new();
    private readonly Lock _listLock = new();
    private readonly IContextMenuFactory _contextMenuFactory;

    // Background fetches alone take this lock. Selection, realization, and teardown
    // never acquire it, so installing a coordinator cannot block the UI thread.
    private readonly Lock _initializationCoordinatorLock = new();

    // Reentrancy guard for FilteredItems mutations. WinUI3's ListView processes
    // CollectionChanged synchronously, and its layout pass can pump the message
    // loop — which lets a second DoOnUiThread task start mutating FilteredItems
    // while the first is still mid-update. C# lock is reentrant (same thread
    // re-acquires), so _listLock cannot prevent this. Instead we use a boolean
    // flag and defer the latest update until the in-flight one finishes.
    private bool _isUpdatingFilteredItems;
    private Action? _pendingFilteredItemsUpdate;

    // A filter can replace a pending collection mutation without completing the
    // fetch that supplied its items. Keep that generation until mutations drain.
    private int? _pendingPublication;

    [ThreadStatic]
    private static Dictionary<ListViewModel, int>? _getItemsDepthByViewModel;

    private InterlockedBoolean _isLoadingMore;
    private long _activeFetchGeneration = long.MinValue;
    private bool _deferredFetchRequested;
    private bool _deferredFetchKeepSelection = true;
    private bool _deferredFetchEnsureSelectionVisible;

    public event TypedEventHandler<ListViewModel, ItemsUpdatedEventArgs>? ItemsUpdated;

    public bool ShowEmptyContent =>
        IsInitialized &&
        FilteredItems.Count == 0 &&
        !IsFetching &&
        !IsLoading;

    public override bool HasContent =>
        !ShowEmptyContent ||
        EmptyContent.Model.HasValue ||
        !string.IsNullOrEmpty(ErrorMessage);

    public bool IsGridView { get; private set; }

    public IGridPropertiesViewModel? GridProperties { get; private set; }

    private bool IsFetching => IsCurrentFetch(Volatile.Read(ref _activeFetchGeneration));

    // Remember - "observable" properties from the model (via PropChanged)
    // cannot be marked [ObservableProperty]
    public bool ShowDetails { get; private set; }

    private string _modelPlaceholderText = string.Empty;

    public override string PlaceholderText => _modelPlaceholderText;

    public string SearchText { get; private set; } = string.Empty;

    public string InitialSearchText { get; private set; } = string.Empty;

    public CommandItemViewModel EmptyContent { get; private set; }

    public bool IsMainPage { get; init; }

    public bool IsTokenSearch { get; private set; }

    public bool HasCustomDebounceLogic => IsMainPage;

    private bool _isDynamic;

    private InterlockedBoolean _initializationStarted;
    private volatile bool _initializationPending;
    private TaskCompletionSource<bool>? _itemsChangedSubscription;
    private (int Offset, int Length) _initialFetchError;

    private ListPageLaunchOptions? _launchOptions;

    private Task? _initializeItemsTask;
    private ListItemInitializationCoordinator? _itemInitializationCoordinator;

    // Navigation may suspend and later restore this VM from the Frame back stack.
    // Dispose/SafeCleanup are terminal; resumption must never undo either of them.
    private ListPageWorkState _workState = new(0, ListPageWorkStatus.Active, ListPageFetchPhase.Published);

    private bool IsWorkActive => Volatile.Read(ref _workState).Status == ListPageWorkStatus.Active;

    // For cancelling the task to load the properties from the items in the list
    private CancellationTokenSource? _cancellationTokenSource;

    // For cancelling the task for calling GetItems on the extension
    private CancellationTokenSource? _fetchItemsCancellationTokenSource;

    // For cancelling ongoing calls to update the extension's SearchText
    private CancellationTokenSource? filterCancellationTokenSource;

    private ListItemViewModel? _lastSelectedItem;

    // Cache UI-owned selection position so background fetches never inspect FilteredItems.
    private volatile bool _selectionIsFirstOrAbsent = true;

    // Retain logical first-row selection until the view reports its deferred move.
    private bool _awaitingFirstSelection;

    private int _selectionNavigationVersion;

    // Persists across cancelled FetchItems calls so a forceFirstItem=true
    // intent is never lost when FetchItems(false) is cancelled by a
    // subsequent FetchItems(true), unless the user selects a later row.
    private int? _forceFirstItemSelectionVersion;

    // For cancelling a deferred SafeSlowInit when the user navigates rapidly
    private CancellationTokenSource? _selectedItemCts;

    public override bool IsInitialized
    {
        get => base.IsInitialized; protected set
        {
            base.IsInitialized = value;
            UpdateEmptyContent();
        }
    }

    public ListViewModel(IListPage model, TaskScheduler scheduler, AppExtensionHost host, ICommandProviderContext providerContext, IContextMenuFactory contextMenuFactory)
        : base(model, scheduler, host, providerContext)
    {
        _model = new(model);
        _contextMenuFactory = contextMenuFactory;
        EmptyContent = new(new(null), PageContext, contextMenuFactory: null);
    }

    internal void SetLaunchOptions(ListPageLaunchOptions launchOptions)
    {
        ArgumentNullException.ThrowIfNull(launchOptions);

        if (_initializationStarted.Value || _launchOptions is not null)
        {
            throw new InvalidOperationException("List page launch options must be set before initialization.");
        }

        if (launchOptions.IsEmpty)
        {
            throw new ArgumentException("List page launch options must contain a query or filter.", nameof(launchOptions));
        }

        _launchOptions = launchOptions;
    }

    private void FiltersPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FiltersViewModel.Filters))
        {
            var filtersViewModel = sender as FiltersViewModel;
            var hasFilters = filtersViewModel?.Filters.Length > 0;
            HasFilters = hasFilters;
            UpdateProperty(nameof(HasFilters));
        }
    }

    private void Model_ItemsChanged(object sender, IItemsChangedEventArgs args)
    {
        var isLoadingMore = _isLoadingMore.Value;

        // Perform a soft refresh when:
        // - the caller explicitly requests it through a flag piggybacked on args.TotalItems;
        // - incremental loading (LoadMore) is used, which implies a soft refresh by definition.
        RequestFetch(
            keepSelection: args.TotalItems == IncrementalRefresh || isLoadingMore,
            ensureSelectionVisible: !isLoadingMore);
    }

    protected override void OnSearchTextBoxUpdated(string searchTextBox)
    {
        using var operation = TryBeginPageOperation();
        if (operation is null)
        {
            return;
        }

        // Dynamic pages will handler their own filtering. They will tell us if
        // something needs to change, by raising ItemsChanged.
        if (_isDynamic)
        {
            CancelAndDisposeTokenSource(ref filterCancellationTokenSource);
            var filterCts = filterCancellationTokenSource = new CancellationTokenSource();
            var filterToken = filterCts.Token;

            // Hop off to an exclusive scheduler background thread to update the
            // extension. We do this to ensure that all filter update requests
            // are serialized and in-order, so providers know to cancel previous
            // requests when a new one comes in. Otherwise, they may execute
            // concurrently.
            _ = filterTaskFactory.StartNew(
                () =>
                {
                    filterToken.ThrowIfCancellationRequested();

                    try
                    {
                        if (_model.Unsafe is IDynamicListPage dynamic)
                        {
                            dynamic.SearchText = searchTextBox;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        ShowException(ex, _model?.Unsafe?.Name);
                    }
                },
                filterToken,
                TaskCreationOptions.None,
                filterTaskFactory.Scheduler!);
        }
        else
        {
            // But for all normal pages, we should run our fuzzy match on them.
            lock (_listLock)
            {
                _awaitingFirstSelection = true;
                UpdateSelectionPosition();
                RunFilteredItemsUpdate(ApplyFilterUnderLock);
            }

            ItemsUpdated?.Invoke(this, new ItemsUpdatedEventArgs(forceFirstItem: true, ensureSelectionVisible: true));
            UpdateEmptyContent();
            _isLoadingMore.Clear();
        }
    }

    public void UpdateCurrentFilter(string currentFilterId)
    {
        // We're getting called on the UI thread.
        // Hop off to a BG thread to update the extension.
        _ = Task.Run(() =>
        {
            try
            {
                if (_model.Unsafe is IListPage listPage)
                {
                    listPage.Filters?.CurrentFilterId = currentFilterId;
                }
            }
            catch (Exception ex)
            {
                ShowException(ex, _model?.Unsafe?.Name);
            }
        });
    }

    private void RequestFetch(bool keepSelection, bool ensureSelectionVisible)
    {
        var subscription = Volatile.Read(ref _itemsChangedSubscription)?.Task;
        if (subscription is null || DeferFetchWhileInactive(keepSelection, ensureSelectionVisible))
        {
            return;
        }

        // An event raised inside the add accessor must wait for the registration to succeed.
        if (!IsSubscriptionActive(subscription) || IsCurrentThreadUiThread())
        {
            QueueObservedBackgroundFetch(
                () => RequestFetch(keepSelection, ensureSelectionVisible),
                "Failed to request background fetch",
                subscription);
            return;
        }

        if (IsGetItemsActiveOnCurrentThread())
        {
            lock (_fetchStateLock)
            {
                _deferredFetchRequested = true;
                _deferredFetchKeepSelection &= keepSelection;
                _deferredFetchEnsureSelectionVisible |= ensureSelectionVisible;
            }

            return;
        }

        FetchItems(keepSelection, ensureSelectionVisible);
    }

    private void QueueDeferredFetchIfNeeded()
    {
        bool deferredFetchRequested;
        bool keepSelection;
        bool ensureSelectionVisible;
        lock (_fetchStateLock)
        {
            deferredFetchRequested = _deferredFetchRequested;
            keepSelection = _deferredFetchKeepSelection;
            ensureSelectionVisible = _deferredFetchEnsureSelectionVisible;
            _deferredFetchRequested = false;
            _deferredFetchKeepSelection = true;
            _deferredFetchEnsureSelectionVisible = false;
        }

        if (deferredFetchRequested)
        {
            QueueObservedBackgroundFetch(
                () => FetchItems(keepSelection, ensureSelectionVisible),
                "Failed to execute deferred fetch");
        }
    }

    private static Task QueueObservedBackgroundFetch(Action action, string logMessage, Task<bool>? subscription = null)
    {
        return Task.Run(
            async () =>
            {
                try
                {
                    if (subscription is null || await subscription.ConfigureAwait(false))
                    {
                        action();
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    CoreLogger.LogError(logMessage, ex);
                }
            });
    }

    //// Run on background thread, from InitializeAsync or Model_ItemsChanged
    private bool FetchItems(bool keepSelection, bool ensureSelectionVisible, int? recoveryGeneration = null)
    {
        using var operation = TryBeginPageOperation();
        if (operation is null)
        {
            return false;
        }

        System.Diagnostics.Debug.Assert(!IsCurrentThreadUiThread(), "FetchItems should not run on the UI thread.");

        CancellationToken cancellationToken;
        int fetchGeneration;
        lock (_fetchStateLock)
        {
            if (!TryBeginFetch(keepSelection, ensureSelectionVisible, recoveryGeneration, out var work))
            {
                return false;
            }

            fetchGeneration = work.Generation;

            // Capture selection intent before reused items are reordered.
            // Read the version first so newer navigation cannot pair its version with an old first-row position.
            var selectionVersion = Volatile.Read(ref _selectionNavigationVersion);
            if (!work.KeepSelection && (IsRootPage || _selectionIsFirstOrAbsent))
            {
                _forceFirstItemSelectionVersion = selectionVersion;
            }

            // Capture the token before publishing its owner: navigation can cancel
            // and dispose the source without acquiring this background fetch lock.
            var fetchCancellation = new CancellationTokenSource();
            cancellationToken = fetchCancellation.Token;
            var previousCancellation = Interlocked.Exchange(ref _fetchItemsCancellationTokenSource, fetchCancellation);
            CancelAndDisposeTokenSource(ref previousCancellation);
            if (!IsCurrentFetch(fetchGeneration))
            {
                if (Interlocked.CompareExchange(ref _fetchItemsCancellationTokenSource, null, fetchCancellation) == fetchCancellation)
                {
                    fetchCancellation.Dispose();
                }

                return false;
            }

            Volatile.Write(ref _activeFetchGeneration, fetchGeneration);
        }

        // Declared outside try so catch blocks can reference them
        List<ListItemViewModel> createdViewModels = [];
        var itemsTransferredToList = false;
        IListItem[]? fetchedItems = null;

        try
        {
            ThrowIfFetchCanceledOrStale(fetchGeneration, cancellationToken);
            UpdateEmptyContent();

            try
            {
                EnterGetItemsScope();
                fetchedItems = _model.Unsafe!.GetItems();
            }
            finally
            {
                ExitGetItemsScope();
            }

            ThrowIfFetchCanceledOrStale(fetchGeneration, cancellationToken);

            // Probe only the initial snapshot; later snapshots make cached exhaustion unknown.
            var initialFetch = !IsSubscriptionActive(Volatile.Read(ref _itemsChangedSubscription)?.Task);
            var hasMoreItems = !initialFetch || ReadHasMoreItems(_model.Unsafe!);
            ThrowIfFetchCanceledOrStale(fetchGeneration, cancellationToken);

            // Collect all the items into new viewmodels
            var newItems = fetchedItems;
            List<ListItemViewModel> newViewModels = new(newItems.Length);
            var currentCache = ReadVmCache();
            var nextCache = new Dictionary<IListItem, ListItemViewModel>(newItems.Length, VmCacheComparer);
            var showsTitle = GridProperties?.ShowTitle ?? true;
            var showsSubtitle = GridProperties?.ShowSubtitle ?? true;
            var imageStretch = (GridProperties as GalleryGridPropertiesViewModel)?.ImageStretch ?? Stretch.UniformToFill;
            var created = 0;
            var reused = 0;
            foreach (var item in newItems)
            {
                try
                {
                    if (item is null)
                    {
                        continue;
                    }

                    ThrowIfFetchCanceledOrStale(fetchGeneration, cancellationToken);

                    if (nextCache.TryGetValue(item, out var existing) || currentCache.TryGetValue(item, out existing))
                    {
                        existing.LayoutShowsTitle = showsTitle;
                        existing.LayoutShowsSubtitle = showsSubtitle;
                        existing.LayoutImageStretch = imageStretch;
                        newViewModels.Add(existing);
                        nextCache[item] = existing;
                        reused++;
                        continue;
                    }

                    var viewModel = new ListItemViewModel(item, new(this), _contextMenuFactory, FallbackContext);

                    // If an item fails to load, silently ignore it.
                    if (viewModel.SafeFastInit())
                    {
                        viewModel.LayoutShowsTitle = showsTitle;
                        viewModel.LayoutShowsSubtitle = showsSubtitle;
                        viewModel.LayoutImageStretch = imageStretch;

                        newViewModels.Add(viewModel);
                        createdViewModels.Add(viewModel);
                        nextCache[item] = viewModel;
                        created++;
                    }
                    else
                    {
                        viewModel.SafeCleanup();
                    }
                }
                catch (OperationCanceledException)
                {
                    // Our own stale/cancel checks throw OCE to stop the whole fetch
                    // promptly. Only swallow item-local cancellations.
                    ThrowIfFetchCanceledOrStale(fetchGeneration, cancellationToken);
                    CoreLogger.LogDebug("Item load cancelled during fetch");
                }
                catch (Exception ex)
                {
                    CoreLogger.LogError("Failed to load item:\n", ex);
                }
            }

#if DEBUG
            CoreLogger.LogInfo($"[ListViewModel] FetchItems: {created} created, {reused} reused, {nextCache.Count} cached");
#endif

            ThrowIfFetchCanceledOrStale(fetchGeneration, cancellationToken);

            var firstTwenty = newViewModels.Take(20);
            foreach (var item in firstTwenty)
            {
                ThrowIfFetchCanceledOrStale(fetchGeneration, cancellationToken);

                item?.InitializePropertiesOnce();
            }

            ThrowIfFetchCanceledOrStale(fetchGeneration, cancellationToken);

            if (initialFetch && _initializationPending)
            {
                SubscribeToItemsChanged(cancellationToken);
            }

            List<ListItemViewModel> removedItems;
            lock (_listLock)
            {
                ThrowIfFetchCanceledOrStale(fetchGeneration, cancellationToken);

                lock (_fetchStateLock)
                {
                    ThrowIfFetchCanceledOrStale(fetchGeneration, cancellationToken);

                    // Now that we have new ViewModels for everything from the
                    // extension, smartly update our list of VMs
                    ListHelpers.InPlaceUpdateList(Items, newViewModels, out removedItems);
                    _hasMoreItems = hasMoreItems;

                    PublishVmCache(nextCache);

                    // DO NOT ThrowIfCancellationRequested AFTER THIS! If you do,
                    // you'll clean up list items that we've now transferred into
                    // .Items
                }
            }

            itemsTransferredToList = true;
            AdvanceFetchPhase(fetchGeneration, ListPageFetchPhase.Committed);

            // If we removed items, we need to clean them up, to remove our event handlers
            foreach (var removedItem in removedItems)
            {
                removedItem.SafeCleanup();
            }
        }
        catch (Exception ex)
        {
            if (!itemsTransferredToList)
            {
                foreach (var vm in createdViewModels)
                {
                    vm.SafeCleanup();
                }
            }

            if (ex is OperationCanceledException || !IsCurrentFetch(fetchGeneration) || IsDiscarded)
            {
                return false;
            }

            if (!_initializationPending)
            {
                ShowException(ex, _model?.Unsafe?.Name);
                throw;
            }

            var message = DiagnosticsHelper.BuildExceptionMessage(ex, Name);
            DoOnUiThread(() =>
            {
                if (IsCurrentFetch(fetchGeneration) && !IsDiscarded)
                {
                    SetInitialFetchError(message);
                }
            });

            return false;
        }
        finally
        {
            if (fetchedItems is not null)
            {
                foreach (var item in fetchedItems)
                {
                    (item as FallbackResultListItem)?.ReleaseMaterializationLease();
                }
            }

            // A canceled extension call may return after another fetch has taken ownership.
            if (Interlocked.CompareExchange(ref _activeFetchGeneration, long.MinValue, fetchGeneration) == fetchGeneration && IsCurrentFetch(fetchGeneration))
            {
                UpdateEmptyContent();
            }
        }

        StartItemInitialization(fetchGeneration, cancellationToken);
        QueueItemsPublication(fetchGeneration);
        return IsCurrentFetch(fetchGeneration);
    }

    private void QueueItemsPublication(int fetchGeneration)
    {
        DoOnUiThread(() =>
        {
            lock (_listLock)
            {
                lock (_fetchStateLock)
                {
                    if (!IsCurrentFetch(fetchGeneration))
                    {
                        return;
                    }

                    _pendingPublication = fetchGeneration;
                    RunFilteredItemsUpdate(() => ApplyFetchedItemsUnderLock(fetchGeneration));
                }
            }
        });
    }

    private void ApplyFetchedItemsUnderLock(int fetchGeneration)
    {
        // RunFilteredItemsUpdate's callers hold _listLock, including when a
        // reentrant publication is deferred until an earlier mutation finishes.
        if (!IsCurrentFetch(fetchGeneration))
        {
            return;
        }

        // Reuse the same filtering/publication path after a fetch and when Back
        // recovers a committed snapshot whose callback was cancelled.
        if (!_isDynamic)
        {
            ApplyFilterUnderLock();
        }
        else
        {
            var snapshot = Items.Where(i => !i.IsInErrorState).ToList();
            ListHelpers.InPlaceUpdateList(FilteredItems, snapshot);
        }
    }

    private void CompleteItemsPublication(int fetchGeneration)
    {
        if (_initializationPending)
        {
            if (_initialFetchError.Length != 0)
            {
                SetInitialFetchError(string.Empty);
            }

            if (!IsCurrentFetch(fetchGeneration) || IsDiscarded)
            {
                return;
            }

            _initializationPending = false;
            CompleteInitialization();
        }
        else
        {
            UpdateEmptyContent();
        }

        ListPageWorkState work;
        bool forceFirst;
        lock (_fetchStateLock)
        {
            work = Volatile.Read(ref _workState);
            if (work.Status != ListPageWorkStatus.Active || work.Generation != fetchGeneration)
            {
                return;
            }

            // Consume selection intent only when the retained snapshot reaches the
            // UI, including a request originally received while suspended.
            forceFirst = (_forceFirstItemSelectionVersion == Volatile.Read(ref _selectionNavigationVersion)) ||
                (IsRootPage && !work.KeepSelection);
            _forceFirstItemSelectionVersion = null;
            _awaitingFirstSelection |= forceFirst;
            UpdateSelectionPosition();
        }

        ItemsUpdated?.Invoke(
            this,
            new ItemsUpdatedEventArgs(
                forceFirstItem: forceFirst,
                ensureSelectionVisible: work.EnsureSelectionVisible));
        _isLoadingMore.Clear();
        AdvanceFetchPhase(fetchGeneration, ListPageFetchPhase.Published);
    }

    private void StartItemInitialization(int fetchGeneration, CancellationToken fetchCancellationToken)
    {
        System.Diagnostics.Debug.Assert(!IsCurrentThreadUiThread(), "Coordinator installation belongs to the background fetch.");

        lock (_initializationCoordinatorLock)
        {
            if (!IsCurrentFetch(fetchGeneration) || fetchCancellationToken.IsCancellationRequested)
            {
                return;
            }

            ListItemViewModel[] itemSnapshot;
            lock (_listLock)
            {
                itemSnapshot = Items.ToArray();
            }

            // Serialize only background installations. A superseded fetch must not
            // attach items to an older coordinator after a newer one was installed.
            var initializeItemsCts = new CancellationTokenSource();
            var initializeItemsToken = initializeItemsCts.Token;
            var coordinator = new ListItemInitializationCoordinator(itemSnapshot);
            var previousCoordinator = Interlocked.Exchange(ref _itemInitializationCoordinator, coordinator);
            var previousCancellation = Interlocked.Exchange(ref _cancellationTokenSource, initializeItemsCts);

            // The constructor above must reattach and replay live demand before Stop:
            // stopping (or a racing producer observing it) can discard queue entries
            // whose publishers already returned success. Item-owned demand survives
            // that discard only because the replacement has already replayed it.
            previousCoordinator?.Stop();
            CancelAndDisposeTokenSource(ref previousCancellation);

            // Navigation/teardown never wait for the background-only lock. Recheck
            // the generation too: a suspend/resume cycle must not revive this fetch.
            // A Stop after this check is also safe before Run starts.
            if (!IsCurrentFetch(fetchGeneration) || fetchCancellationToken.IsCancellationRequested)
            {
                coordinator.Stop();
                Interlocked.CompareExchange(ref _itemInitializationCoordinator, null, coordinator);
                if (Interlocked.CompareExchange(ref _cancellationTokenSource, null, initializeItemsCts) == initializeItemsCts)
                {
                    initializeItemsCts.Dispose();
                }

                return;
            }

            _initializeItemsTask = new Task(() => coordinator.Run(initializeItemsToken));
            _initializeItemsTask.Start();
        }
    }

    /// <summary>
    /// Apply our current filter text to the list of items, and update
    /// FilteredItems to match the results.
    /// </summary>
    private void ApplyFilterUnderLock() => ListHelpers.InPlaceUpdateList(FilteredItems, FilterList(Items, SearchTextBox));

    /// <summary>
    /// Executes an action that mutates <see cref="FilteredItems"/> with a
    /// reentrancy guard.  WinUI3's native XAML renderer can pump the
    /// message loop while processing a <c>CollectionChanged</c>
    /// notification, which allows a second queued UI-thread task to begin
    /// mutating the same collection before the first task finishes.  This
    /// causes heap corruption inside the native ItemsRepeater / ListView
    /// and manifests as an access-violation in ntdll.dll.
    ///
    /// The guard detects reentrancy (same UI thread re-entering) and
    /// stores only the <em>latest</em> pending action.  Once the
    /// in-flight mutation completes, the pending action (if any) executes
    /// immediately, ensuring the UI always converges to the newest state
    /// without overlapping mutations.
    /// </summary>
    private void RunFilteredItemsUpdate(Action updateAction)
    {
        if (_isUpdatingFilteredItems)
        {
            // Reentrant call — store only the latest; earlier stale
            // updates are intentionally dropped.
            _pendingFilteredItemsUpdate = updateAction;
            return;
        }

        _isUpdatingFilteredItems = true;
        try
        {
            updateAction();

            // Finish the latest mutation before publishing its fetch. Completion
            // callbacks can reenter too, so drain any updates they request before
            // considering another publication.
            while (true)
            {
                if (_pendingFilteredItemsUpdate is { } pending)
                {
                    _pendingFilteredItemsUpdate = null;
                    pending();
                }
                else if (_pendingPublication is { } generation)
                {
                    _pendingPublication = null;
                    if (IsCurrentFetch(generation))
                    {
                        CompleteItemsPublication(generation);
                    }
                }
                else
                {
                    UpdateSelectionPosition();
                    break;
                }
            }
        }
        finally
        {
            _isUpdatingFilteredItems = false;
        }
    }

    private Dictionary<IListItem, ListItemViewModel> ReadVmCache() => Volatile.Read(ref _vmCache);

    private static bool IsCurrentThreadUiThread()
    {
        try
        {
            return DispatcherQueue.GetForCurrentThread()?.HasThreadAccess == true;
        }
        catch (COMException)
        {
            return false;
        }
    }

    /// <summary>
    /// Detects if we're currently within a GetItems call on this thread for this view model. This is used to detect
    /// reentrant calls to GetItems, so we can defer subsequent calls until the first one finishes, to avoid
    /// concurrent GetItems calls which most extensions won't be expecting.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> if we're currently within a GetItems call on this thread for this view model; otherwise, <see langword="false"/>.
    /// </returns>
    private bool IsGetItemsActiveOnCurrentThread()
    {
        var depths = _getItemsDepthByViewModel;
        return depths is not null &&
               depths.TryGetValue(this, out var depth) &&
               depth > 0;
    }

    private void EnterGetItemsScope()
    {
        var depths = _getItemsDepthByViewModel ??= [];
        depths.TryGetValue(this, out var depth);
        depths[this] = depth + 1;
    }

    private void ExitGetItemsScope()
    {
        var depths = _getItemsDepthByViewModel;
        if (depths is null || !depths.TryGetValue(this, out var depth))
        {
            return;
        }

        if (depth == 1)
        {
            depths.Remove(this);
            if (depths.Count == 0)
            {
                _getItemsDepthByViewModel = null;
            }

            try
            {
                QueueDeferredFetchIfNeeded();
            }
            catch (Exception ex)
            {
                CoreLogger.LogError("Failed to queue deferred fetch", ex);
            }
        }
        else
        {
            depths[this] = depth - 1;
        }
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

    private void ThrowIfFetchCanceledOrStale(int fetchGeneration, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrentFetch(fetchGeneration))
        {
            throw new OperationCanceledException();
        }
    }

    private bool IsCurrentFetch(long fetchGeneration)
    {
        var work = Volatile.Read(ref _workState);
        return work.Status == ListPageWorkStatus.Active && work.Generation == fetchGeneration;
    }

    private void PublishVmCache(Dictionary<IListItem, ListItemViewModel> newCache)
    {
        Volatile.Write(ref _vmCache, newCache);
    }

    /// <summary>
    /// Helper to generate a weighting for a given list item, based on title,
    /// subtitle, etc. Largely a copy of the version in ListHelpers, but
    /// operating on ViewModels instead of extension objects.
    /// </summary>
    private static int ScoreListItem(string query, CommandItemViewModel listItem)
    {
        if (string.IsNullOrEmpty(query))
        {
            return 1;
        }

        var nameMatch = FuzzyStringMatcher.ScoreFuzzy(query, listItem.Title);
        var descriptionMatch = FuzzyStringMatcher.ScoreFuzzy(query, listItem.Subtitle);
        return new[] { nameMatch, (descriptionMatch - 4) / 2, 0 }.Max();
    }

    private struct ScoredListItemViewModel
    {
        public int Score;
        public ListItemViewModel ViewModel;
    }

    // Similarly stolen from ListHelpers.FilterList
    public static IEnumerable<ListItemViewModel> FilterList(IEnumerable<ListItemViewModel> items, string query)
    {
        var scores = items
            .Where(i => !i.IsInErrorState)
            .Select(li => new ScoredListItemViewModel() { ViewModel = li, Score = ScoreListItem(query, li) })
            .Where(score => score.Score > 0)
            .OrderByDescending(score => score.Score);
        return scores
            .Select(score => score.ViewModel);
    }

    // InvokeItemCommand is what this will be in Xaml due to source generator
    // This is what gets invoked when the user presses <enter>
    [RelayCommand]
    private void InvokeItem(ListItemViewModel? item)
    {
        if (item is not null)
        {
            var message = new PerformCommandMessage(item, item.Model.Unsafe, this);
            WeakReferenceMessenger.Default.Send(message);
        }
        else if (ShowEmptyContent && EmptyContent.PrimaryCommand?.Model.Unsafe is not null)
        {
            var message = new PerformCommandMessage(
                EmptyContent.PrimaryCommand.Command,
                EmptyContent.PrimaryCommand.Model,
                this);
            WeakReferenceMessenger.Default.Send(message);
        }
    }

    // This is what gets invoked when the user presses <ctrl+enter>
    [RelayCommand]
    private void InvokeSecondaryCommand(ListItemViewModel? item)
    {
        if (item is not null)
        {
            if (item.SecondaryCommand is not null)
            {
                var message = new PerformCommandMessage(item.SecondaryCommand, item.Model.Unsafe, this);
                WeakReferenceMessenger.Default.Send(message);
            }
        }
        else if (ShowEmptyContent && EmptyContent.SecondaryCommand?.Model.Unsafe is not null)
        {
            var message = new PerformCommandMessage(
                EmptyContent.SecondaryCommand.Command,
                EmptyContent.SecondaryCommand.Model,
                this);
            WeakReferenceMessenger.Default.Send(message);
        }
    }

    public void AcknowledgeSelection(ListItemViewModel? item)
    {
        if (!ReferenceEquals(_lastSelectedItem, item))
        {
            UpdateSelectedItem(item);
        }
        else if (Volatile.Read(ref _workState).Status != ListPageWorkStatus.Stopped)
        {
            _awaitingFirstSelection = false;
            UpdateSelectionPosition();
        }
    }

    [RelayCommand]
    private void UpdateSelectedItem(ListItemViewModel? item)
    {
        if (Volatile.Read(ref _workState).Status == ListPageWorkStatus.Stopped)
        {
            return;
        }

        if (_lastSelectedItem is not null)
        {
            _lastSelectedItem.PropertyChanged -= SelectedItemPropertyChanged;
        }

        // Retain selection changes, including clearing selection, during navigation.
        // Only the active page may update the shared command bar and details.
        var selectionChanged = !ReferenceEquals(_lastSelectedItem, item);
        _lastSelectedItem = item;
        _awaitingFirstSelection = false;
        UpdateSelectionPosition();
        if (selectionChanged && !_selectionIsFirstOrAbsent)
        {
            // Publish the new position before invalidating older reset requests.
            Interlocked.Increment(ref _selectionNavigationVersion);
        }

        if (!IsWorkActive)
        {
            return;
        }

        if (item is not null)
        {
            SetSelectedItem(item);
        }
        else
        {
            ClearSelectedItem();
        }
    }

    private void UpdateSelectionPosition()
        => _selectionIsFirstOrAbsent = _awaitingFirstSelection || _lastSelectedItem is null ||
            ReferenceEquals(_lastSelectedItem, FilteredItems.FirstOrDefault(item => item.IsInteractive));

    private void SetSelectedItem(ListItemViewModel item)
    {
        item.PropertyChanged += SelectedItemPropertyChanged;

        SetCommandBarContext(item);
        SetDetails(null);

        // Cancel any in-flight slow init from a previous selection and defer
        // the expensive work (extension IPC for MoreCommands, details) so
        // rapid arrow-key navigation skips intermediate items entirely.
        CancelAndDisposeTokenSource(ref _selectedItemCts);
        var cts = _selectedItemCts = new CancellationTokenSource();
        var ct = cts.Token;

        _ = Task.Run(
            async () =>
            {
                try
                {
                    if (ct.IsCancellationRequested)
                    {
                        return;
                    }

                    var initialized = await item.RequestInitializationAsync(ct).ConfigureAwait(false);

                    if (!initialized || ct.IsCancellationRequested)
                    {
                        if (!ct.IsCancellationRequested)
                        {
                            SetDetails(null);
                        }

                        return;
                    }

                    if (!item.SafeSlowInit())
                    {
                        if (ct.IsCancellationRequested)
                        {
                            return;
                        }

                        SetDetails(null);

                        return;
                    }

                    if (ct.IsCancellationRequested)
                    {
                        return;
                    }

                    // SafeSlowInit completed on a background thread — details
                    // messages will be marshalled to the UI thread by the receiver.
                    if (ShowDetails && item.HasDetails)
                    {
                        SetDetails(item.Details);
                    }
                    else
                    {
                        SetDetails(null);
                    }

                    var suggestion = item.TextToSuggest;
                    DoOnUiThread(() =>
                    {
                        if (ct.IsCancellationRequested)
                        {
                            return;
                        }

                        TextToSuggest = suggestion;
                        SetSearchSuggestion(suggestion);
                    });
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                }
                catch (Exception ex)
                {
                    CoreLogger.LogError("Failed to initialize the selected list item", ex);
                    if (!ct.IsCancellationRequested)
                    {
                        SetDetails(null);
                    }
                }
            },
            ct);
    }

    private void SelectedItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        var item = _lastSelectedItem;
        if (!IsWorkActive || item is null)
        {
            return;
        }

        // already on the UI thread here
        switch (e.PropertyName)
        {
            case nameof(item.Command):
            case nameof(item.SecondaryCommand):
            case nameof(item.AllCommands):
            case nameof(item.Name):
                SetCommandBarContext(item);
                break;
            case nameof(item.Details):
                if (ShowDetails && item.HasDetails)
                {
                    SetDetails(item.Details);
                }
                else
                {
                    SetDetails(null);
                }

                break;
            case nameof(item.TextToSuggest):
                TextToSuggest = item.TextToSuggest;
                SetSearchSuggestion(TextToSuggest);
                break;
        }
    }

    private void ClearSelectedItem()
    {
        CancelAndDisposeTokenSource(ref _selectedItemCts);

        SetCommandBarContext(ShowEmptyContent && EmptyContent.Model.Unsafe is not null ? EmptyContent : null);
        SetDetails(null);
        SetSearchSuggestion(string.Empty);
        TextToSuggest = string.Empty;
    }

    public override void InitializeProperties()
    {
        InitializeList(initializePage: false);
    }

    private protected override bool InitializePage()
    {
        return InitializeList(initializePage: true);
    }

    private bool InitializeList(bool initializePage)
    {
        using var operation = TryBeginPageOperation();
        if (operation is null || _model.Unsafe is not { } model)
        {
            return false;
        }

        if (!_initializationStarted.Set())
        {
            return IsInitialized;
        }

        base.InitializeProperties();

        _isDynamic = model is IDynamicListPage;

        IsGridView = model.GridProperties is not null;
        UpdateProperty(nameof(IsGridView));

        GridProperties = LoadGridPropertiesViewModel(model.GridProperties);
        GridProperties?.InitializeProperties();
        UpdateProperty(nameof(GridProperties));
        ApplyLayoutToItems();

        ShowDetails = model.ShowDetails;
        UpdateProperty(nameof(ShowDetails));

        _modelPlaceholderText = model.PlaceholderText;
        UpdateProperty(nameof(PlaceholderText));

        if (!TryApplyLaunchOptions(model, out var initialSearchText))
        {
            // Invalid launch options show a page error without fetching items.
            if (initializePage)
            {
                DoOnUiThread(CompleteInitialization);
            }

            return true;
        }

        InitialSearchText = SearchText = initialSearchText;
        UpdateProperty(nameof(SearchText));
        UpdateProperty(nameof(InitialSearchText));

        EmptyContent = new(new(model.EmptyContent), PageContext, _contextMenuFactory);
        EmptyContent.SlowInitializeProperties();

        Filters?.PropertyChanged -= FiltersPropertyChanged;
        Filters = new(new(model.Filters), PageContext);
        Filters?.PropertyChanged += FiltersPropertyChanged;

        Filters?.InitializeProperties();
        UpdateProperty(nameof(Filters));

        if (model is IExtendedAttributesProvider haveProperties)
        {
            LoadExtendedAttributes(haveProperties.GetProperties().AsReadOnly());
        }

        _initializationPending = initializePage;
        var fetched = FetchItems(keepSelection: true, ensureSelectionVisible: true);
        if (!initializePage)
        {
            // Embedded lists initialize their properties outside the page command.
            SubscribeToItemsChanged();
        }

        return fetched;
    }

    private static bool IsSubscriptionActive(Task<bool>? subscription)
    {
        return subscription is { IsCompleted: true } && subscription.Result;
    }

    private void SubscribeToItemsChanged(CancellationToken cancellationToken = default)
    {
        // A previous visit may still be inside the extension's event accessor.
        var subscription = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        while (Interlocked.CompareExchange(ref _itemsChangedSubscription, subscription, null) is { } previous)
        {
            previous.Task.Wait(cancellationToken);
            if (previous.Task.Result)
            {
                return;
            }
        }

        IListPage? model = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            model = _model.Unsafe!;
            model.ItemsChanged += Model_ItemsChanged;
        }
        catch
        {
            // Some extensions attach the handler before running code that can throw.
            if (model is not null)
            {
                UnsubscribeFromItemsChanged(model);
            }

            Interlocked.CompareExchange(ref _itemsChangedSubscription, null, subscription);
            subscription.TrySetResult(false);
            throw;
        }

        if (!subscription.TrySetResult(true))
        {
            UnsubscribeFromItemsChanged(model);
        }
    }

    private void UnsubscribeFromItemsChanged(IListPage model)
    {
        try
        {
            model.ItemsChanged -= Model_ItemsChanged;
        }
        catch (Exception ex)
        {
            CoreLogger.LogError("Failed to unsubscribe from list changes", ex);
        }
    }

    private void SetInitialFetchError(string message)
    {
        // Page errors are appended. Remove only the part owned by the failed fetch.
        var otherErrors = ErrorMessage.Remove(_initialFetchError.Offset, _initialFetchError.Length);
        _initialFetchError = (otherErrors.Length, message.Length);
        ErrorMessage = otherErrors + message;
    }

    private bool TryApplyLaunchOptions(IListPage model, out string initialSearchText)
    {
        initialSearchText = model.SearchText;
        if (_launchOptions is not { } launchOptions)
        {
            return true;
        }

        if (launchOptions.FilterId is { } filterId)
        {
            var filters = model.Filters;
            var filterExists = filters?.GetFilters()?
                .OfType<IFilter>()
                .Any(candidate => string.Equals(candidate.Id, filterId, StringComparison.Ordinal)) == true;
            if (!filterExists)
            {
                _launchOptions = null;
                ShowErrorMessage(Properties.Resources.list_page_requested_filter_unavailable);
                return false;
            }

            filters!.CurrentFilterId = filterId;
        }

        if (launchOptions.Query is { } query)
        {
            if (model is IDynamicListPage dynamicListPage)
            {
                dynamicListPage.SearchText = query;
            }

            initialSearchText = query;
            SetInitialSearchTextBox(query);
        }

        _launchOptions = null;
        return true;
    }

    private static IGridPropertiesViewModel? LoadGridPropertiesViewModel(IGridProperties? gridProperties)
    {
        return gridProperties switch
        {
            IMediumGridLayout mediumGridLayout => new MediumGridPropertiesViewModel(mediumGridLayout),
            IGalleryGridLayout galleryGridLayout => new GalleryGridPropertiesViewModel(galleryGridLayout),
            ISmallGridLayout smallGridLayout => new SmallGridPropertiesViewModel(smallGridLayout),
            _ => null,
        };
    }

    private void LoadExtendedAttributes(IReadOnlyDictionary<string, object> properties)
    {
        // Check if this is a token page
        if (properties.TryGetValue("TokenSearch", out var isTokenSearchObj) &&
            isTokenSearchObj is bool isTokenSearch)
        {
            IsTokenSearch = isTokenSearch;
            UpdateProperty(nameof(IsTokenSearch));
        }
    }

    /// <summary>
    /// Requests another batch, bypassing cached exhaustion and sharing any pending request.
    /// </summary>
    public void LoadMoreIfNeeded()
    {
        _ = RequestLoadMoreAsync(useCachedAvailability: false);
    }

    /// <summary>
    /// Requests another batch for keyboard wrapping, using cached exhaustion when available.
    /// </summary>
    /// <returns>
    /// The shared request result: true if a batch was requested; false for exhaustion or failure.
    /// Completion does not imply that the batch has been published.
    /// </returns>
    public Task<bool> TryLoadMoreBeforeWrapAsync()
    {
        return RequestLoadMoreAsync(useCachedAvailability: true);
    }

    private Task<bool> RequestLoadMoreAsync(bool useCachedAvailability)
    {
        var model = _model.Unsafe;
        if (model is null)
        {
            return Task.FromResult(false);
        }

        lock (_loadMoreRequestLock)
        {
            // Share a request until its batch publishes. LoadMore may return before or after
            // publication; a request made after publication queues behind it on the scheduler.
            if (_isLoadingMore.Value)
            {
                return _loadMoreTask;
            }

            if (useCachedAvailability && !_hasMoreItems)
            {
                return Task.FromResult(false);
            }

            _isLoadingMore.Set();
            var generation = Volatile.Read(ref _workState).Generation;
            return _loadMoreTask = _loadMoreTaskFactory.StartNew(() =>
            {
                // Keep provider calls off the UI thread to avoid COM message-pump reentrancy.
                var loadRequested = false;
                try
                {
                    var hasMoreItems = model.HasMoreItems;
                    lock (_fetchStateLock)
                    {
                        if (_workState.Generation == generation)
                        {
                            _hasMoreItems = hasMoreItems;
                        }
                    }

                    if (hasMoreItems)
                    {
                        model.LoadMore();

                        // ItemsChanged publication clears the pending batch guard.
                        loadRequested = true;
                    }
                }
                catch (Exception ex)
                {
                    ShowException(ex);
                }
                finally
                {
                    if (!loadRequested)
                    {
                        _isLoadingMore.Clear();
                    }
                }

                return loadRequested;
            });
        }
    }

    private bool ReadHasMoreItems(IListPage model)
    {
        try
        {
            return model.HasMoreItems;
        }
        catch (Exception)
        {
            // This cache is optional; paging requests report provider errors.
            return true;
        }
    }

    protected override void FetchProperty(string propertyName)
    {
        base.FetchProperty(propertyName);

        var model = _model.Unsafe;
        if (model is null)
        {
            return; // throw?
        }

        switch (propertyName)
        {
            case nameof(IListPage.HasMoreItems):
                _hasMoreItems = true;
                var generation = Volatile.Read(ref _workState).Generation;
                _ = _loadMoreTaskFactory.StartNew(() =>
                {
                    var hasMoreItems = ReadHasMoreItems(model);
                    lock (_fetchStateLock)
                    {
                        // A newer fetch resets availability to unknown; an older read must not overwrite it.
                        if (_workState.Generation == generation)
                        {
                            _hasMoreItems = hasMoreItems;
                        }
                    }
                });
                return;
            case nameof(GridProperties):
                IsGridView = model.GridProperties is not null;
                GridProperties = LoadGridPropertiesViewModel(model.GridProperties);
                GridProperties?.InitializeProperties();
                UpdateProperty(nameof(IsGridView), nameof(GridProperties));
                ApplyLayoutToItems();
                break;
            case nameof(ShowDetails):
                ShowDetails = model.ShowDetails;
                break;
            case nameof(PlaceholderText):
                _modelPlaceholderText = model.PlaceholderText;
                break;
            case nameof(SearchText):
                SearchText = model.SearchText;
                break;
            case nameof(EmptyContent):
                EmptyContent = new(new(model.EmptyContent), PageContext, contextMenuFactory: null);
                EmptyContent.SlowInitializeProperties();

                // Refresh the command bar when a visible empty state gets a new command.
                UpdateEmptyContent();
                break;
            case nameof(Filters):
                Filters?.PropertyChanged -= FiltersPropertyChanged;
                Filters = new(new(model.Filters), PageContext);
                Filters?.PropertyChanged += FiltersPropertyChanged;
                Filters?.InitializeProperties();
                break;
            case nameof(IsLoading):
                UpdateEmptyContent();
                break;
        }

        UpdateProperty(propertyName);
    }

    private void UpdateEmptyContent()
    {
        UpdateProperty(nameof(ShowEmptyContent), nameof(HasContent));
        if (!ShowEmptyContent)
        {
            return;
        }

        UpdateProperty(nameof(EmptyContent));

        DoOnActivePage(() =>
        {
            // Results and their selection may have reached the UI while this update was queued.
            if (ShowEmptyContent)
            {
                var context = EmptyContent;
                SetCommandBarContext(context.Model.Unsafe is not null ? context : null);
            }
        });
    }

    private void ApplyLayoutToItems()
    {
        lock (_listLock)
        {
            var showsTitle = GridProperties?.ShowTitle ?? true;
            var showsSubtitle = GridProperties?.ShowSubtitle ?? true;
            var imageStretch = (GridProperties as GalleryGridPropertiesViewModel)?.ImageStretch ?? Stretch.UniformToFill;

            foreach (var item in Items)
            {
                item.LayoutShowsTitle = showsTitle;
                item.LayoutShowsSubtitle = showsSubtitle;
                item.LayoutImageStretch = imageStretch;
            }
        }
    }

    // The shell serializes navigation transitions on the UI thread. Terminal
    // cleanup may race them, but resumption can only transition Suspended -> Active.
    internal override void SuspendForNavigation()
    {
        base.SuspendForNavigation();
        if (TryChangeWorkStatus(ListPageWorkStatus.Active, ListPageWorkStatus.Suspended) is not null)
        {
            CancelPendingWork();
        }
    }

    internal override Task ResumeAfterNavigation()
    {
        base.ResumeAfterNavigation();
        var work = TryChangeWorkStatus(ListPageWorkStatus.Suspended, ListPageWorkStatus.Active);
        if (work is null)
        {
            return Task.CompletedTask;
        }

        UpdateSelectedItem(_lastSelectedItem);

        // Do not consume the recovery record when queueing: another navigation
        // can invalidate this visit before the worker or UI callback ever runs.
        return QueueObservedBackgroundFetch(
            () =>
            {
                if (!IsCurrentFetch(work.Generation))
                {
                    return;
                }

                if (work.Phase == ListPageFetchPhase.Fetching)
                {
                    FetchItems(work.KeepSelection, work.EnsureSelectionVisible, work.Generation);
                }
                else
                {
                    StartItemInitialization(work.Generation, CancellationToken.None);
                    if (work.Phase == ListPageFetchPhase.Committed)
                    {
                        QueueItemsPublication(work.Generation);
                    }
                }
            },
            "Failed to resume list page after navigation");
    }

    private bool DeferFetchWhileInactive(bool keepSelection, bool ensureSelectionVisible)
    {
        while (true)
        {
            var work = Volatile.Read(ref _workState);
            if (work.Status == ListPageWorkStatus.Active)
            {
                return false;
            }

            if (work.Status == ListPageWorkStatus.Stopped)
            {
                return true;
            }

            var pendingKeepSelection = work.KeepSelection && keepSelection;
            var pendingEnsureSelectionVisible = work.EnsureSelectionVisible || ensureSelectionVisible;
            var pending = work.Phase == ListPageFetchPhase.Fetching &&
                work.KeepSelection == pendingKeepSelection &&
                work.EnsureSelectionVisible == pendingEnsureSelectionVisible
                    ? work
                    : work with
                    {
                        Phase = ListPageFetchPhase.Fetching,
                        KeepSelection = pendingKeepSelection,
                        EnsureSelectionVisible = pendingEnsureSelectionVisible,
                    };

            // Even an already-covered request verifies ownership with a no-op CAS:
            // if resume won, this request must retry on the now-active page.
            if (ReferenceEquals(Interlocked.CompareExchange(ref _workState, pending, work), work))
            {
                return true;
            }

            // Status and pending intent share one CAS. If resume won, retry sees
            // Active and the caller fetches normally; no late flag can be stranded.
        }
    }

    private bool TryBeginFetch(bool keepSelection, bool ensureSelectionVisible, int? recoveryGeneration, out ListPageWorkState work)
    {
        while (true)
        {
            var previous = Volatile.Read(ref _workState);
            work = previous;
            if (recoveryGeneration.HasValue && previous.Generation != recoveryGeneration.Value)
            {
                return false;
            }

            if (previous.Status != ListPageWorkStatus.Active)
            {
                if (DeferFetchWhileInactive(keepSelection, ensureSelectionVisible))
                {
                    return false;
                }

                continue;
            }

            work = new(
                unchecked(previous.Generation + 1),
                ListPageWorkStatus.Active,
                ListPageFetchPhase.Fetching,
                previous.KeepSelection && keepSelection,
                previous.EnsureSelectionVisible || ensureSelectionVisible);

            // Use ReferenceEquals for all work-state CAS results: record == can
            // mistake a distinct-but-equal snapshot for a successful exchange.
            if (ReferenceEquals(Interlocked.CompareExchange(ref _workState, work, previous), previous))
            {
                return true;
            }
        }
    }

    private void AdvanceFetchPhase(int generation, ListPageFetchPhase phase)
    {
        var work = Volatile.Read(ref _workState);
        if (work.Status != ListPageWorkStatus.Active || work.Generation != generation)
        {
            return;
        }

        var completed = work with
        {
            Phase = phase,
            KeepSelection = phase == ListPageFetchPhase.Published || work.KeepSelection,
            EnsureSelectionVisible = phase != ListPageFetchPhase.Published && work.EnsureSelectionVisible,
        };

        // A failed CAS means another fetch or navigation owns recovery now. Never
        // let a late unwind/commit/publication rewrite that owner's obligation.
        Interlocked.CompareExchange(ref _workState, completed, work);
    }

    private ListPageWorkState? TryChangeWorkStatus(ListPageWorkStatus from, ListPageWorkStatus to)
    {
        while (true)
        {
            var work = Volatile.Read(ref _workState);
            if (work.Status != from)
            {
                return null;
            }

            var next = work with { Status = to, Generation = unchecked(work.Generation + 1) };
            if (ReferenceEquals(Interlocked.CompareExchange(ref _workState, next, work), work))
            {
                return next;
            }
        }
    }

    private void CancelPendingWork()
    {
        // The status transition already invalidated callbacks and retained their
        // unfinished phase atomically. Never take worker-owned locks on navigation.
        CancelAndDisposeTokenSource(ref _selectedItemCts);
        CancelAndDisposeTokenSource(ref _cancellationTokenSource);
        Interlocked.Exchange(ref _itemInitializationCoordinator, null)?.Stop();
        CancelAndDisposeTokenSource(ref filterCancellationTokenSource);
        CancelAndDisposeTokenSource(ref _fetchItemsCancellationTokenSource);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        StopWork();
    }

    private void StopWork()
    {
        while (true)
        {
            var work = Volatile.Read(ref _workState);
            if (work.Status == ListPageWorkStatus.Stopped)
            {
                return;
            }

            if (TryChangeWorkStatus(work.Status, ListPageWorkStatus.Stopped) is not null)
            {
                break;
            }
        }

        CancelPendingWork();
    }

    protected override void OnCleanupRequested() => StopWork();

    protected override void UnsafeCleanup()
    {
        StopWork();
        base.UnsafeCleanup();

        EmptyContent?.SafeCleanup();
        EmptyContent = new(new(null), PageContext, contextMenuFactory: null); // necessary?

        lock (_listLock)
        {
            foreach (var item in Items)
            {
                item.SafeCleanup();
            }

            Items.Clear();
            RunFilteredItemsUpdate(() =>
            {
                foreach (var item in FilteredItems)
                {
                    item.SafeCleanup();
                }

                FilteredItems.Clear();
            });
        }

        PublishVmCache(new(VmCacheComparer));

        Filters?.PropertyChanged -= FiltersPropertyChanged;
        Filters?.SafeCleanup();

        // If registration is still running, its owner must detach after the add returns.
        var subscription = Interlocked.Exchange(ref _itemsChangedSubscription, null);
        if (subscription is not null && !subscription.TrySetResult(false) && _model.Unsafe is { } model)
        {
            UnsubscribeFromItemsChanged(model);
        }
    }

    private sealed class ProxyReferenceEqualityComparer : IEqualityComparer<IListItem>
    {
        public bool Equals(IListItem? x, IListItem? y) => ReferenceEquals(x, y);

        public int GetHashCode(IListItem obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
