// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using ManagedCommon;
using Microsoft.CmdPal.Common.Messages;
using Microsoft.CmdPal.Common.Text;
using Microsoft.CmdPal.UI.Controls;
using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.Events;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.Messages;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.Settings;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using KeyChordHelpers = Microsoft.CommandPalette.Extensions.Toolkit.KeyChordHelpers;
using VirtualKey = Windows.System.VirtualKey;
using VirtualKeyModifiers = Windows.System.VirtualKeyModifiers;

namespace Microsoft.CmdPal.UI.Pages;

/// <summary>
/// An empty page that can be used on its own or navigated to within a Frame.
/// </summary>
public sealed partial class ShellPage : Microsoft.UI.Xaml.Controls.Page,
    IRecipient<OpenSettingsMessage>,
    IRecipient<HotkeySummonMessage>,
    IRecipient<ClearSearchMessage>,
    IRecipient<LaunchUriMessage>,
    IRecipient<SettingsWindowClosedMessage>,
    IRecipient<ShowConfirmationMessage>,
    IRecipient<ExternalCommandLinkRequestedMessage>,
    IRecipient<ShowToastMessage>,
    IRecipient<ShowHideDockMessage>,
    IRecipient<FocusDockMessage>,
    IRecipient<ShowPinToDockDialogMessage>,
    IRecipient<ExpandCompactModeMessage>,
    IContextMenuOwner,
    INotifyPropertyChanged,
    ISearchBarHost,
    IDisposable
{
    // Set to false to compare against fixed-height compact pages during development.
    private const bool FitCompactContentPages = true;

    private const double QuickAccessShelfButtonWidth = 40;
    private const double QuickAccessShelfSpacing = 4;
    private const double QuickAccessShelfDragThreshold = 4;
    private const string QuickAccessShelfDragProperty = "Microsoft.CmdPal.UI.QuickAccessShelfItem";
    private const string QuickAccessShelfDropIndicatorTag = "QuickAccessShelfDropIndicator";

    private readonly DispatcherQueue _queue = DispatcherQueue.GetForCurrentThread();

    private readonly ItemActionController _itemActions;
    private readonly ContextMenuHost _quickAccessShelfMenuHost;

    private readonly DispatcherQueueTimer _debounceTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly SurfaceFade _detailsFade = new();
    private readonly DispatcherQueueTimer _compactLayoutTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly DispatcherQueueTimer _contentHeightTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly CompactContentHeight _contentHeight = new();

    private readonly TaskScheduler _mainTaskScheduler = TaskScheduler.FromCurrentSynchronizationContext();

    private readonly SurfaceFade _pageFade = new();
    private readonly DispatcherQueueTimer _pageLoadingTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly DispatcherQueueTimer _contentWaitTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly SuppressNavigationTransitionInfo _noAnimation = new();

    private readonly ToastWindow _toast = new();

    private readonly CompositeFormat _pageNavigatedAnnouncement;
    private readonly string _quickAccessShelfChangeOrderDragCaption;

    private readonly ISettingsService _settingsService;
    private readonly ShellContentDialogHost _dialogHost;
    private readonly ExternalCommandLinkCoordinator _externalCommandLinks;

    private readonly PageInteractionCoordinator _pageInteractions;

    private readonly IContextMenuFactory _contextMenuFactory;

    private readonly AccessKeyModeController _accessKeyMode;

    private UISettings? _uiSettings;

    // The last compact-layout settings we reacted to. Lets us ignore hot-reloads of unrelated
    // settings and only re-evaluate the layout when one of these settings changes.
    private bool _compactMode;
    private bool _quickAccessShelfEnabled;
    private bool _pendingShelfEnabledFeedback;

    private SettingsWindow? _settingsWindow;
    private DockWindowManager? _dockWindowManager;

    private CancellationTokenSource? _focusAfterLoadedCts;
    private WeakReference<Page>? _lastNavigatedPageRef;

    // When the shell goes from compact (collapsed) to expanded, the content frame's page
    // — which was collapsed and therefore never laid out — finally fires its Loaded event.
    // That late Loaded would otherwise run the post-navigation focus/select logic and
    // select-all the character the user just typed (which triggered the expand). This
    // one-shot flag suppresses that select for the expand-driven load.
    private bool _suppressSelectOnNextLoad;
    private bool _pendingTopBarFocusRestore;
    private QuickAccessShelfItem? _quickAccessShelfContextItem;
    private ListItemViewModel? _quickAccessShelfContextViewModel;
    private Task<ListItemViewModel?>? _quickAccessShelfContextTask;
    private Button? _quickAccessShelfContextAnchor;
    private long _quickAccessShelfContextVersion;
    private ListViewModel? _quickAccessShelfContextPage;
    private bool _quickAccessShelfContextVisibilityCheckPending;
    private QuickAccessShelfItem? _draggedQuickAccessShelfItem;
    private string? _quickAccessShelfDragToken;
    private Grid? _quickAccessShelfDropTarget;
    private bool _quickAccessShelfDropAfter;
    private bool _quickAccessShelfDragStarted;
    private Button? _quickAccessShelfPendingDragSource;
    private uint? _quickAccessShelfPendingDragPointerId;
    private Point _quickAccessShelfPendingDragStart;
    private bool _quickAccessShelfStartDragPending;

    // The keyboard hook reads this synchronously, so update it only when XAML focus changes.
    private bool _canHandleAccessKeys = true;
    private bool _isDisposed;
    private int _compactLayoutVersion;
    private IListInteractionSource? _listInteractionSource;

    public event EventHandler<PageDragStateChangedEventArgs>? DragStateChanged;

    internal event Action<bool, bool>? CompactLayoutChanged;

    private IHostWindow? _hostWindow;
    private PageViewModel? _compactLayoutPage;
    private PageNavigationRequestedEventArgs? _pendingContent;

    public ShellViewModel ViewModel { get; private set; }

    public QuickAccessShelfViewModel QuickAccessShelf { get; }

    bool ISearchBarHost.CanFocusSearchBar => HostWindow?.IsVisibleToUser == true;

    public IHostWindow? HostWindow
    {
        get => _hostWindow;
        set
        {
            if (ReferenceEquals(_hostWindow, value))
            {
                return;
            }

            if (_hostWindow is not null)
            {
                _hostWindow.IsVisibleToUserChanged -= HostWindow_IsVisibleToUserChanged;
            }

            _hostWindow = value;

            if (_hostWindow is not null)
            {
                _hostWindow.IsVisibleToUserChanged += HostWindow_IsVisibleToUserChanged;
            }
        }
    }

    public bool ExpandedMode { get; set; }

    public bool IsQuickAccessShelfVisible =>
        _compactMode &&
        _quickAccessShelfEnabled &&
        !ExpandedMode &&
        (ViewModel.CurrentPage?.IsRootPage ?? false) &&
        QuickAccessShelf.HasItems;

    // Item keybindings act on the selected item, which is hidden while collapsed — only honor them when expanded.
    private bool ItemActionsAllowed => !_compactMode || ExpandedMode;

    // Ignore shell shortcuts while a ContentDialog is active.
    private bool IsContentDialogActive => _dialogHost.IsDialogActive;

    private bool AnimationsEnabled => MotionPreferences.AreAnimationsEnabled(
        _settingsService.Settings.DisableAnimations,
        (_uiSettings ??= new UISettings()).AnimationsEnabled);

    private bool CanAnimateDetails => ExpandedMode && HostWindow?.IsVisibleToUser == true && AnimationsEnabled;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ShellPage()
        : this(
            App.Current.Services.GetRequiredService<ShellViewModel>(),
            App.Current.Services.GetRequiredService<ISettingsService>(),
            App.Current.Services.GetRequiredService<ExternalCommandLinkCoordinatorFactory>())
    {
    }

    internal ShellPage(
        ShellViewModel viewModel,
        ISettingsService settingsService,
        ExternalCommandLinkCoordinatorFactory externalCommandLinkCoordinatorFactory)
    {
        ViewModel = viewModel;
        _settingsService = settingsService;
        _contextMenuFactory = App.Current.Services.GetRequiredService<IContextMenuFactory>();
        _accessKeyMode = App.Current.Services.GetRequiredService<AccessKeyModeController>();
        var settings = _settingsService.Settings;
        _compactMode = settings.CompactMode;
        _quickAccessShelfEnabled = settings.ShowQuickAccessShelf;
        this.ExpandedMode = !_compactMode;

        QuickAccessShelf = new(
            App.Current.Services.GetRequiredService<TopLevelCommandManager>(),
            App.Current.Services.GetRequiredService<IAppStateService>(),
            _settingsService,
            GetQuickAccessShelfRecentCommandsPlacement(settings),
            settings.QuickAccessShelfPinnedCommandLimit,
            settings.RecentCommandsDisplayLimit,
            _mainTaskScheduler);
        QuickAccessShelf.PropertyChanged += QuickAccessShelf_PropertyChanged;
        QuickAccessShelf.RebuildCompleted += QuickAccessShelf_RebuildCompleted;

        this.InitializeComponent();
        SearchBox.MultilineSearchInput = settings.MultilineSearchInput;
        _pageInteractions = new(MainCommandBar);
        _pageInteractions.DetailsChanged += PageInteractions_DetailsChanged;
        _pageInteractions.FocusSearchRequested += PageInteractions_FocusSearchRequested;
        _pageInteractions.DragStateChanged += PageInteractions_DragStateChanged;
        SearchBox.BackRequested += SearchBox_BackRequested;
        SearchBox.NavigationRequested += SearchBox_NavigationRequested;
        FiltersDropDown.FocusSearchRequested += FiltersDropDown_FocusSearchRequested;
        ViewModel.PageNavigationRequested += ViewModel_PageNavigationRequested;
        ViewModel.GoHomeRequested += ViewModel_GoHomeRequested;
        ViewModel.GoBackRequested += ViewModel_GoBackRequested;
        SearchBox.AdditionalContextMenuItemsFactory = CreateSearchBoxContextMenuItems;
        SearchBox.SearchTextChanging += SearchBox_SearchTextChanging;
        QuickAccessShelf.VisibleItems.CollectionChanged += QuickAccessShelfVisibleItems_CollectionChanged;
        UpdateQuickAccessShelfOverflowButton();

        _quickAccessShelfMenuHost = new ContextMenuHost(GetDefaultContextMenuAnchor, QuickAccessShelfContextMenuFlyout);
        _dialogHost = new ShellContentDialogHost(this, SetContentDialogMode);
        _externalCommandLinks = externalCommandLinkCoordinatorFactory.Create(_dialogHost, DispatcherQueue);
        _itemActions = new ItemActionController(
            () => _pageInteractions.CurrentCommandContext,
            () => IsLoaded && ItemActionsAllowed && !IsContentDialogActive,
            new ContextMenuHost(GetDefaultContextMenuAnchor, ItemContextMenuFlyout),
            WeakReferenceMessenger.Default);
        MainCommandBar.ContextMenuOwner = this;

        // how we are doing navigation around
        WeakReferenceMessenger.Default.Register<OpenSettingsMessage>(this);
        WeakReferenceMessenger.Default.Register<HotkeySummonMessage>(this);
        WeakReferenceMessenger.Default.Register<SettingsWindowClosedMessage>(this);

        WeakReferenceMessenger.Default.Register<ClearSearchMessage>(this);
        WeakReferenceMessenger.Default.Register<LaunchUriMessage>(this);

        WeakReferenceMessenger.Default.Register<ShowConfirmationMessage>(this);
        WeakReferenceMessenger.Default.Register<ExternalCommandLinkRequestedMessage>(this);
        WeakReferenceMessenger.Default.Register<ShowToastMessage>(this);

        WeakReferenceMessenger.Default.Register<ShowHideDockMessage>(this);
        WeakReferenceMessenger.Default.Register<FocusDockMessage>(this);
        WeakReferenceMessenger.Default.Register<ShowPinToDockDialogMessage>(this);

        WeakReferenceMessenger.Default.Register<ExpandCompactModeMessage>(this);

        // The compact-mode setting can be toggled while the palette is open. React to the
        // hot-reload so the expanded/collapsed layout updates immediately instead of waiting
        // for the next navigation or search-text change.
        _settingsService.SettingsChanged += OnSettingsChanged;

        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(ShellPage_OnPreviewKeyDown), false);
        AddHandler(KeyDownEvent, new KeyEventHandler(ShellPage_OnKeyDown), false);
        AddHandler(PointerPressedEvent, new PointerEventHandler(ShellPage_OnPointerPressed), true);
        AddHandler(PointerMovedEvent, new PointerEventHandler(ShellPage_OnPointerMoved), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler(ShellPage_OnPointerReleased), true);
        AddHandler(PointerCanceledEvent, new PointerEventHandler(ShellPage_OnPointerCanceled), true);
        AddHandler(PointerCaptureLostEvent, new PointerEventHandler(ShellPage_OnPointerCaptureLost), true);
        AddHandler(LosingFocusEvent, new TypedEventHandler<UIElement, LosingFocusEventArgs>(ShellPage_LosingFocus), false);
        FocusManager.GotFocus += FocusManager_GotFocus;
        FocusManager.LosingFocus += FocusManager_LosingFocus;

        _contentWaitTimer.Interval = TimeSpan.FromMilliseconds(650);
        _contentWaitTimer.IsRepeating = false;
        _contentWaitTimer.Tick += ContentWaitTimer_Tick;
        _contentHeightTimer.Interval = TimeSpan.FromMilliseconds(100);
        _contentHeightTimer.IsRepeating = false;
        _contentHeightTimer.Tick += ContentHeightTimer_Tick;
        _pageLoadingTimer.Interval = TimeSpan.FromMilliseconds(180);
        _pageLoadingTimer.IsRepeating = false;
        _pageLoadingTimer.Tick += PageLoadingTimer_Tick;
        RootFrame.Navigate(typeof(LoadingPage), new AsyncNavigationRequest(ViewModel, CancellationToken.None), _noAnimation);

        var pageAnnouncementFormat = ResourceLoaderInstance.GetString("ScreenReader_Announcement_NavigatedToPage0");
        _pageNavigatedAnnouncement = CompositeFormat.Parse(pageAnnouncementFormat);
        _quickAccessShelfChangeOrderDragCaption = ResourceLoaderInstance.GetString("QuickAccessShelfChangeOrderDragCaption");
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var desired = base.MeasureOverride(availableSize);

        // Measure the whole shell, including the header and command bar. Keep
        // reporting the previous height until the new content has settled.
        if (_compactMode && ExpandedMode && double.IsFinite(availableSize.Height))
        {
            if (CanFitContent && _contentHeight.Observe(desired.Height, availableSize.Height))
            {
                _contentHeightTimer.Stop();
                _contentHeightTimer.Start();
            }

            desired.Height = _contentHeight.GetHeight(availableSize.Height);
        }

        return desired;
    }

    private bool CanFitContent => FitCompactContentPages && !_isDisposed && _compactMode && ExpandedMode &&
        _compactLayoutPage is ContentPageViewModel { IsLoading: false, Content.Count: > 0 } &&
        _pendingContent is null && HostWindow?.IsVisibleToUser == true;

    private void ContentHeightTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (!CanFitContent)
        {
            _contentHeight.Cancel();
            return;
        }

        if (_contentHeight.TryCommit())
        {
            InvalidateMeasure();
            CompactLayoutChanged?.Invoke(ExpandedMode, true);
        }
    }

    private void CancelContentHeightUpdate()
    {
        _contentHeightTimer.Stop();
        _contentHeight.Cancel();
    }

    private void HandleNavigateBack(bool fromBackspace = false)
    {
        if (CancelPendingContent())
        {
            return;
        }

        var settings = App.Current.Services.GetRequiredService<ISettingsService>().Settings;

        if (RootFrame.CanGoBack)
        {
            if (!fromBackspace ||
                settings.BackspaceGoesBack)
            {
                GoBack();
            }
        }
        else
        {
            if (!fromBackspace)
            {
                // If we can't go back then we must be at the top and thus escape again should quit.
                RequestDismiss(static () => WeakReferenceMessenger.Default.Send(new DismissMessage()));

                PowerToysTelemetry.Log.WriteEvent(new CmdPalDismissedOnEsc());
            }
        }
    }

    private void RequestDismiss(Action dismiss)
    {
        if (HostWindow is { } host)
        {
            host.RequestDismiss(dismiss);
        }
        else
        {
            dismiss();
        }
    }

    private void ViewModel_PageNavigationRequested(object? sender, PageNavigationRequestedEventArgs message)
    {
        var prepareContent = message.Page is ContentPageViewModel && !message.TransientPage;
        if (prepareContent)
        {
            message.DeferActivation();
        }

        if (!_queue.TryEnqueue(DispatcherQueuePriority.High, () =>
        {
            CancelPendingContent();
            if (_isDisposed || message.CancellationToken.IsCancellationRequested)
            {
                if (prepareContent)
                {
                    _ = message.Page.CleanupAsync();
                }

                return;
            }

            // Keep the real outgoing page in place for a short fetch. Back and
            // typing can cancel without pushing an empty page onto the stack.
            if (prepareContent && ExpandedMode && HostWindow?.IsVisibleToUser == true &&
                message.Page is ContentPageViewModel content && content.Content.Count == 0 &&
                string.IsNullOrEmpty(content.ErrorMessage))
            {
                MainCommandBar.CloseContextMenu();
                CancelContentHeightUpdate();
                _pendingContent = message;
                content.Content.CollectionChanged += PendingContent_CollectionChanged;
                content.PropertyChanged += PendingContent_PropertyChanged;
                _contentWaitTimer.Start();
                UpdatePageLoadingProgress();
                return;
            }

            NavigateToPage(message);
        }) && prepareContent)
        {
            _ = message.Page.CleanupAsync();
        }
    }

    private void PendingContent_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems?.Count > 0)
        {
            // Let the provider finish publishing the entire collection first.
            var pending = _pendingContent;
            _queue.TryEnqueue(() => CompletePendingContent(pending));
        }
    }

    private void PendingContent_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PageViewModel.ErrorMessage) && !string.IsNullOrEmpty(_pendingContent?.Page.ErrorMessage))
        {
            CompletePendingContent(_pendingContent);
        }
    }

    private void ContentWaitTimer_Tick(DispatcherQueueTimer sender, object args) => CompletePendingContent(_pendingContent);

    private void CompletePendingContent(PageNavigationRequestedEventArgs? pending)
    {
        if (pending is null || !ReferenceEquals(_pendingContent, pending))
        {
            return;
        }

        if (pending.CancellationToken.IsCancellationRequested || _isDisposed || HostWindow?.IsVisibleToUser != true)
        {
            CancelPendingContent();
            return;
        }

        DetachPendingContent();
        NavigateToPage(pending);
    }

    private bool CancelPendingContent()
    {
        if (_pendingContent is not { } pending)
        {
            return false;
        }

        DetachPendingContent();
        _ = pending.Page.CleanupAsync();
        InvalidateMeasure();
        UpdatePageLoadingProgress();
        return true;
    }

    private void DetachPendingContent()
    {
        _contentWaitTimer.Stop();
        if (_pendingContent?.Page is ContentPageViewModel content)
        {
            content.Content.CollectionChanged -= PendingContent_CollectionChanged;
            content.PropertyChanged -= PendingContent_PropertyChanged;
        }

        _pendingContent = null;
    }

    private void NavigateToPage(PageNavigationRequestedEventArgs message)
    {
        // Also hide our details pane about here, if we had one
        HideDetails();
        MainCommandBar.CloseContextMenu();
        _pageInteractions.AttachPage(message.Page);
        AttachInteractionTarget(null);

        // Navigate to the appropriate host page for that VM
        RootFrame.Navigate(
            message.Page switch
            {
                ListViewModel => typeof(ListPage),
                ContentPageViewModel => typeof(ContentPage),
                ParametersPageViewModel => typeof(ParametersPage),
                _ => throw new NotSupportedException(),
            },
            new AsyncNavigationRequest(message.Page, message.CancellationToken),
            _noAnimation);
        FadeNavigatedPage(message.WithAnimation);

        PowerToysTelemetry.Log.WriteEvent(new OpenPage(RootFrame.BackStackDepth, message.Page.Id));

        // Telemetry: Send navigation depth for session max depth tracking
        WeakReferenceMessenger.Default.Send(new NavigationDepthMessage(RootFrame.BackStackDepth));

        if (!ViewModel.IsNested)
        {
            ClearPageHistory(RootFrame.BackStack);
        }
    }

    private void FadeNavigatedPage(bool withAnimation)
    {
        _pageFade.Stop();
        if (MotionPreferences.ShouldFadePage(
            _settingsService.Settings.AnimatePageNavigation,
            (_uiSettings ??= new UISettings()).AnimationsEnabled,
            withAnimation,
            ExpandedMode && HostWindow?.IsVisibleToUser == true))
        {
            _pageFade.Show(RootFrame);
        }
    }

    private static void ClearPageHistory(IList<Microsoft.UI.Xaml.Navigation.PageStackEntry> history)
    {
        var discardedEntries = history.ToArray();
        history.Clear();
        foreach (var entry in discardedEntries)
        {
            if (entry.Parameter is AsyncNavigationRequest { TargetViewModel: PageViewModel page })
            {
                _ = page.CleanupAsync();
            }
        }
    }

    public void Receive(ShowConfirmationMessage message)
    {
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            using var snapshotLease = message.SnapshotLease;
            try
            {
                await HandleConfirmArgsOnUiThread(message.Args, message.FallbackContext);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex.ToString());
            }
        }))
        {
            message.SnapshotLease?.Dispose();
        }
    }

    public void Receive(ExternalCommandLinkRequestedMessage message) => _externalCommandLinks.Enqueue(message.Route);

    private void SetContentDialogMode(bool active)
    {
        WeakReferenceMessenger.Default.Send(new MaximizeForDialogMessage(active));
        if (active)
        {
            HandleExpandCompactOnUiThread(true);
        }
        else
        {
            UpdateCompactModeForCurrentPage();
        }
    }

    public void Receive(ShowToastMessage message)
    {
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            _toast.ShowToast(message);
        }))
        {
            message.SnapshotLease?.Dispose();
        }
    }

    public void Receive(ShowPinToDockDialogMessage message)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                await HandlePinToDockDialogOnUiThread(message);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex.ToString());
            }
        });
    }

    private async Task HandlePinToDockDialogOnUiThread(ShowPinToDockDialogMessage message)
    {
        (ContentDialogResult Result, PinToDockDialogContent Content) dialogResult;
        using (var dialogLease = await _dialogHost.AcquireAsync(enterDialogMode: true))
        {
            if (dialogLease is null)
            {
                return;
            }

            // Ask each dock window to display a teaching tip identifying its monitor,
            // so the user can correlate the dialog's monitor list with the physical docks.
            WeakReferenceMessenger.Default.Send(new ShowDockMonitorLabelsMessage(true));

            try
            {
                dialogResult = await PinToDockDialogContent.ShowAsync(
                    this.XamlRoot,
                    message.Title,
                    message.Subtitle,
                    message.Icon,
                    message.DockSide,
                    message.AvailableMonitors);
            }
            finally
            {
                // Hide the teaching tips once the dialog is saved or dismissed.
                WeakReferenceMessenger.Default.Send(new ShowDockMonitorLabelsMessage(false));
            }
        }

        if (dialogResult.Result == ContentDialogResult.Primary)
        {
            var content = dialogResult.Content;
            var pinMessage = new PinToDockMessage(
                message.ProviderId,
                message.CommandId,
                Pin: true,
                Side: content.SelectedSide,
                ShowTitles: content.ShowTitles,
                ShowSubtitles: content.ShowSubtitles,
                MonitorDeviceId: content.SelectedMonitorDeviceId);
            WeakReferenceMessenger.Default.Send(pinMessage);
        }
    }

    // This gets called from the UI thread
    private async Task HandleConfirmArgsOnUiThread(
        IConfirmationArgs? args,
        FallbackQueryContext? fallbackContext)
    {
        if (args is null)
        {
            return;
        }

        if (fallbackContext?.CanInvoke == false)
        {
            return;
        }

        ConfirmResultViewModel vm = new(args, new(ViewModel.CurrentPage), fallbackContext);
        var initializeDialogTask = Task.Run(() => { InitializeConfirmationDialog(vm); });
        await initializeDialogTask;

        var resourceLoader = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance.ResourceLoader;
        var confirmText = resourceLoader.GetString("ConfirmationDialog_ConfirmButtonText");
        var cancelText = resourceLoader.GetString("ConfirmationDialog_CancelButtonText");

        var name = string.IsNullOrEmpty(vm.PrimaryCommand.Name) ? confirmText : vm.PrimaryCommand.Name;
        ContentDialog dialog = new()
        {
            Title = vm.Title,
            Content = vm.Description,
            PrimaryButtonText = name,
            CloseButtonText = cancelText,
            XamlRoot = this.XamlRoot,
        };

        if (vm.IsPrimaryCommandCritical)
        {
            dialog.DefaultButton = ContentDialogButton.Close;

            // TODO: Maybe we need to style the primary button to be red?
            // dialog.PrimaryButtonStyle = new Style(typeof(Button))
            // {
            //     Setters =
            //     {
            //         new Setter(Button.ForegroundProperty, new SolidColorBrush(Colors.Red)),
            //         new Setter(Button.BackgroundProperty, new SolidColorBrush(Colors.Red)),
            //     },
            // };
        }

        // Dialog mode expands the compact card so the popup is not clipped by its HWND region.
        ContentDialogResult result;
        using (var dialogLease = await _dialogHost.AcquireAsync(enterDialogMode: true))
        {
            if (dialogLease is null)
            {
                return;
            }

            result = await dialog.ShowAsync();
        }

        if (result == ContentDialogResult.Primary)
        {
            var performMessage = new PerformCommandMessage(vm);
            WeakReferenceMessenger.Default.Send(performMessage);
        }
        else
        {
            // cancel
        }
    }

    private void InitializeConfirmationDialog(ConfirmResultViewModel vm) => vm.SafeInitializePropertiesSynchronous();

    public void Receive(OpenSettingsMessage message)
    {
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            if (_isDisposed)
            {
                return;
            }

            OpenSettings(message);
        });
    }

    public void OpenSettings(OpenSettingsMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(
                App.Current.Services.GetRequiredService<TopLevelCommandManager>(),
                App.Current.Services.GetRequiredService<ISettingsLinkResolver>(),
                App.Current.Services.GetRequiredService<SettingsLinkContextMenuService>(),
                _settingsService,
                App.Current.Services.GetRequiredService<IFuzzyMatcherProvider>());
        }

        _settingsWindow.Activate();
        _settingsWindow.BringToFront();
        _settingsWindow.Navigate(message);
    }

    private void PageInteractions_DetailsChanged(object? sender, PageDetailsChangedEventArgs e)
    {
        var sourcePage = _pageInteractions.CurrentPage;
        if (e.Details is null)
        {
            _debounceTimer.Debounce(
                () =>
                {
                    if (ReferenceEquals(sourcePage, _pageInteractions.CurrentPage))
                    {
                        if (ViewModel.IsDetailsVisible && CanAnimateDetails)
                        {
                            _detailsFade.Hide(DetailsContent, HideDetails);
                        }
                        else
                        {
                            HideDetails();
                        }
                    }
                },
                interval: TimeSpan.FromMilliseconds(CanAnimateDetails ? 100 : 150),
                immediate: false);
            return;
        }

        ShowDetails(sourcePage, e.Details);
    }

    private void ShowDetails(PageViewModel? sourcePage, DetailsViewModel details)
    {
        var wasVisible = ViewModel.IsDetailsVisible && !_detailsFade.IsHiding;

        // GH #322:
        // For inexplicable reasons, if you try to change the details too fast,
        // we'll explode. This seemingly only happens if you change the details
        // while we're also scrolling a new list view item into view.
        //
        // Always debounce through the DispatcherQueue
        // timer so the UI settles between updates. Use immediate=true for
        // the first show so the panel appears without delay; subsequent
        // updates during rapid navigation are coalesced.
        _debounceTimer.Debounce(ApplyDetails, interval: TimeSpan.FromMilliseconds(100), immediate: !wasVisible);

        void ApplyDetails()
        {
            if (!ReferenceEquals(sourcePage, _pageInteractions.CurrentPage))
            {
                return;
            }

            // Since immediate=true means we're called synchronously from this method, we need to check
            // if we're on the UI thread and re-queue if not.
            if (!_queue.HasThreadAccess)
            {
                var enqueued = _queue.TryEnqueue(ApplyDetails);
                if (!enqueued)
                {
                    Logger.LogError("Failed to enqueue show details action on UI thread");
                }

                return;
            }

            try
            {
                var opening = !ViewModel.IsDetailsVisible || _detailsFade.IsHiding;
                DetailsContent.ChangeView(null, 0, null, true);
                ViewModel.Details = details;
                ViewModel.IsDetailsVisible = true;
                if (opening && CanAnimateDetails)
                {
                    _detailsFade.Show(DetailsContent);
                }
                else if (_detailsFade.IsHiding)
                {
                    _detailsFade.Stop();
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to show detail", ex);
            }
        }
    }

    public void Receive(LaunchUriMessage message) => _ = global::Windows.System.Launcher.LaunchUriAsync(message.Uri);

    private void HideDetails()
    {
        _detailsFade.Stop();
        ViewModel.Details = null;
        ViewModel.IsDetailsVisible = false;
    }

    public void Receive(ClearSearchMessage message) => SearchBox.ClearSearch();

    public void Receive(HotkeySummonMessage message) => _ = DispatcherQueue.TryEnqueue(() => SummonOnUiThread(message));

    public void Receive(SettingsWindowClosedMessage message) => _settingsWindow = null;

    private void SummonOnUiThread(HotkeySummonMessage message)
    {
        var settings = App.Current.Services.GetRequiredService<ISettingsService>().Settings;
        var commandId = message.CommandId;
        var isRoot = string.IsNullOrEmpty(commandId);
        if (isRoot)
        {
            // If this is the hotkey for the root level, then always show us
            WeakReferenceMessenger.Default.Send<ShowWindowMessage>(new(message.Hwnd));

            // Depending on the settings, either
            // * Go home, or
            // * Select the search text (if we should remain open on this page)
            if (settings.AutoGoHomeInterval == TimeSpan.Zero)
            {
                GoHome(false);
            }
            else if (settings.HighlightSearchOnActivate)
            {
                SearchBox.SelectSearch();
            }
        }
        else
        {
            try
            {
                // For a hotkey bound to a command, first lookup the
                // command from our list of toplevel commands.
                var tlcManager = App.Current.Services.GetService<TopLevelCommandManager>()!;
                var topLevelCommand = tlcManager.LookupCommand(commandId);
                if (topLevelCommand is not null)
                {
                    // If the bound command is an invokable command, then
                    // we don't want to open the window at all - we want to
                    // just do it.
                    if (topLevelCommand.CommandViewModel.IsPage)
                    {
                        // If we're here, then the bound command was a page
                        // of some kind. Reset to root (clearing any transient dock state),
                        // show the window, and navigate to it.
                        ViewModel.ResetToHome();

                        WeakReferenceMessenger.Default.Send<ShowWindowMessage>(new(message.Hwnd));
                    }

                    var msg = topLevelCommand.GetPerformCommandMessage();
                    msg.WithAnimation = false;
                    WeakReferenceMessenger.Default.Send<PerformCommandMessage>(msg);

                    // we can't necessarily SelectSearch() here, because when the page is loaded,
                    // we'll fetch the SearchText from the page itself, and that'll stomp the
                    // selection we start now.
                    // That's probably okay though.
                }
            }
            catch
            {
            }
        }

        // When re-showing the palette, the previous session's query may still be present
        // (e.g. after a light dismiss with HighlightSearchOnActivate). Recompute the
        // compact/expanded state so a retained query restores the expanded results instead
        // of being stuck in the collapsed search-only layout.
        UpdateCompactModeForCurrentPage();

        RequestTopBarFocusRestore();
    }

    private void ViewModel_GoBackRequested(object? sender, ShellNavigationRequestedEventArgs e) =>
        _ = DispatcherQueue.TryEnqueue(() => GoBack(e.WithAnimation, e.FocusSearch));

    private void GoBack(bool withAnimation = true, bool focusSearch = true)
    {
        if (CancelPendingContent())
        {
            return;
        }

        HideDetails();

        ViewModel.CancelNavigation();

        // Note: That we restore the VM state below in RootFrame_Navigated call back after this occurs.
        // In the future, we may want to manage the back stack ourselves vs. relying on Frame
        // We could replace Frame with a ContentPresenter, but then have to manage transition animations ourselves.
        // However, then we have more fine-grained control on the back stack, managing the VM cache, and not
        // having that all be a black box, though then we wouldn't cache the XAML page itself, but sometimes that is a drawback.
        // However, we do a good job here, see ForwardStack.Clear below, and BackStack.Clear above about managing that.
        if (RootFrame.CanGoBack)
        {
            RootFrame.GoBack(_noAnimation);
            FadeNavigatedPage(withAnimation);

            // Don't store pages we're navigating away from in the Frame cache
            // TODO: In the future we probably want a short cache (3-5?) of recent VMs in case the user re-navigates
            // back to a recent page they visited (like the Pokedex) so we don't have to reload it from  scratch.
            // That'd be retrieved as we re-navigate in the PerformCommandMessage logic above
            ClearPageHistory(RootFrame.ForwardStack);
        }

        if (!RootFrame.CanGoBack)
        {
            // GoHome() clears search on the root page, use OnNavigatedHome()
            ViewModel.OnNavigatedHome();
        }

        // Only move focus when the palette is actually on screen. FocusActiveControl uses keyboard
        // focus so the screen reader announces the box; doing that while the window is hidden
        // would announce it prematurely.
        if (focusSearch && HostWindow?.IsVisibleToUser == true)
        {
            SearchBox.FocusActiveControl();
            SearchBox.SelectSearch();
        }
    }

    private void ViewModel_GoHomeRequested(object? sender, ShellNavigationRequestedEventArgs e) =>
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            SearchBox.HandleGoHome();
            GoHome(e.WithAnimation, e.FocusSearch);
        });

    private void GoHome(bool withAnimation = true, bool focusSearch = true)
    {
        CancelPendingContent();
        while (RootFrame.CanGoBack)
        {
            // don't focus on each step, just at the end
            GoBack(withAnimation && RootFrame.BackStackDepth == 1, focusSearch: false);
        }

        // focus search box, even if we were already home (but only when the palette is on
        // screen - see GoBack; keyboard focus while hidden announces prematurely).
        if (focusSearch && HostWindow?.IsVisibleToUser == true)
        {
            SearchBox.FocusActiveControl();
            SearchBox.SelectSearch();
        }
    }

    public void Receive(ShowHideDockMessage message)
    {
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            if (_isDisposed)
            {
                return;
            }

            if (message.ShowDock)
            {
                if (_dockWindowManager is null)
                {
                    _dockWindowManager = App.Current.Services.GetService<DockWindowManager>();
                }

                _dockWindowManager?.ShowDocks();
            }
            else
            {
                _dockWindowManager?.HideDocks();
            }
        });
    }

    public void Receive(FocusDockMessage message)
    {
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            if (_isDisposed)
            {
                return;
            }

            // No manager means no dock has ever been shown, so there is nothing to focus.
            _dockWindowManager?.FocusDock(reverse: message.Reverse);
        });
    }

    private void ToggleFilterFocus()
    {
        if (!FiltersDropDown.IsFilterVisible)
        {
            return;
        }

        if (FiltersDropDown.IsActive)
        {
            FiltersDropDown.CloseDropDownAndFocusSearch();
        }
        else
        {
            FiltersDropDown.OpenDropDown();
        }
    }

    private void SearchBox_ActiveFocusTargetChanged(object? sender, EventArgs e)
    {
        RequestTopBarFocusRestore();
    }

    private void SearchBox_BackRequested(object? sender, SearchBarBackRequestedEventArgs e)
    {
        switch (e.Kind)
        {
            case SearchBarBackRequestKind.GoBack:
                HandleNavigateBack(e.FromBackspace);
                break;
            case SearchBarBackRequestKind.Dismiss:
                RequestDismiss(static () => WeakReferenceMessenger.Default.Send(new DismissMessage(ForceGoHome: true)));
                break;
            case SearchBarBackRequestKind.Hide:
                RequestDismiss(static () => WeakReferenceMessenger.Default.Send(new HideWindowMessage()));
                break;
        }
    }

    private void SearchBox_NavigationRequested(object? sender, SearchBarNavigationRequestedEventArgs e)
    {
        switch (e.Direction)
        {
            case SearchBarNavigationDirection.Previous:
                _pageInteractions.NavigatePrevious();
                break;
            case SearchBarNavigationDirection.Next:
                _pageInteractions.NavigateNext();
                break;
            case SearchBarNavigationDirection.Left:
                _pageInteractions.NavigateLeft();
                break;
            case SearchBarNavigationDirection.Right:
                _pageInteractions.NavigateRight();
                break;
            case SearchBarNavigationDirection.PageUp:
                _pageInteractions.NavigatePageUp();
                break;
            case SearchBarNavigationDirection.PageDown:
                _pageInteractions.NavigatePageDown();
                break;
        }
    }

    private void PageInteractions_FocusSearchRequested(object? sender, EventArgs e) => RequestTopBarFocusRestore();

    private void FiltersDropDown_FocusSearchRequested(object? sender, EventArgs e) => RequestTopBarFocusRestore();

    private void PageInteractions_DragStateChanged(object? sender, PageDragStateChangedEventArgs e) =>
        DragStateChanged?.Invoke(this, e);

    private void Page_ContextMenuRequested(object? sender, ListItemsContextMenuRequestedEventArgs e) =>
        MainCommandBar.OpenContextMenu(e.Context, e.Element, e.Placement, e.Position, e.FilterLocation);

    private void AttachInteractionTarget(IPageInteractionTarget? target)
    {
        if (_listInteractionSource is not null)
        {
            _listInteractionSource.ContextMenuRequested -= Page_ContextMenuRequested;
        }

        _listInteractionSource = target as IListInteractionSource;
        if (_listInteractionSource is not null)
        {
            _listInteractionSource.ContextMenuRequested += Page_ContextMenuRequested;
        }

        _pageInteractions.AttachTarget(target);
    }

    private void ContextMenuFlyout_BackRequested(object? sender, EventArgs e) => RequestTopBarFocusRestore();

    private void SearchBox_SearchTextChanging(object? sender, EventArgs e)
    {
        CancelPendingContent();
        _pendingShelfEnabledFeedback = false;
        if (QuickAccessShelfEmptyTeachingTip.IsOpen)
        {
            // TextChanging can run during layout, so close the popup on the next UI turn.
            _ = DispatcherQueue.TryEnqueue(() =>
            {
                if (!_isDisposed)
                {
                    QuickAccessShelfEmptyTeachingTip.IsOpen = false;
                }
            });
        }
    }

    private void DismissQuickAccessShelfFeedback()
    {
        _pendingShelfEnabledFeedback = false;
        QuickAccessShelfEmptyTeachingTip.IsOpen = false;
    }

    private void HostWindow_IsVisibleToUserChanged(object? sender, EventArgs e)
    {
        UpdatePageLoadingProgress();
        if (HostWindow?.IsVisibleToUser != true)
        {
            CancelPendingContent();
            _pageFade.Stop();
            CancelContentHeightUpdate();
            CancelCompactLayoutUpdate();
            if (_detailsFade.IsHiding)
            {
                HideDetails();
            }
            else
            {
                _detailsFade.Stop();
            }

            ReleaseQuickAccessShelfContext();
            DismissQuickAccessShelfFeedback();
            return;
        }

        if (_compactLayoutPage is ContentPageViewModel)
        {
            InvalidateMeasure();
        }

        if (_pendingTopBarFocusRestore &&
            ViewModel.CurrentPage?.HasSearchBox == true)
        {
            SearchBox.FocusActiveControl(() => _pendingTopBarFocusRestore = false);
        }
    }

    private void RequestTopBarFocusRestore()
    {
        if (ViewModel.CurrentPage?.HasSearchBox != true)
        {
            _pendingTopBarFocusRestore = false;
            return;
        }

        _pendingTopBarFocusRestore = true;
        if (HostWindow?.IsVisibleToUser == true)
        {
            SearchBox.FocusActiveControl(() => _pendingTopBarFocusRestore = false);
        }
    }

    private void BackButton_Clicked(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => HandleNavigateBack();

    private void RootFrame_Navigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        DismissQuickAccessShelfFeedback();
        _accessKeyMode.InvalidateScope();

        // A real navigation always loads a fresh page that we do want to focus/select, so
        // clear any stale suppression left over from a prior compact expand. (If this
        // navigation itself expands compact mode, UpdateCompactModeForCurrentPage below
        // will re-arm the flag for the page that's about to load.)
        _suppressSelectOnNextLoad = false;

        // This listens to the root frame to ensure that we also track the content's page VM as well that we passed as a parameter.
        // This is currently used for both forward and backward navigation.
        // As when we go back that we restore ourselves to the proper state within our VM
        if (e.Parameter is AsyncNavigationRequest request)
        {
            if (request.NavigationToken.IsCancellationRequested && e.NavigationMode is not (Microsoft.UI.Xaml.Navigation.NavigationMode.Back or Microsoft.UI.Xaml.Navigation.NavigationMode.Forward))
            {
                return;
            }

            switch (request.TargetViewModel)
            {
                case PageViewModel pageViewModel:
                    ViewModel.CurrentPage = pageViewModel;
                    break;
                case ShellViewModel:
                    // This one is an exception, for now (LoadingPage is tied to ShellViewModel,
                    // but ShellViewModel is not PageViewModel.
                    ViewModel.CurrentPage = ViewModel.NullPage;
                    break;
                default:
                    ViewModel.CurrentPage = ViewModel.NullPage;
                    Logger.LogWarning($"Invalid navigation target: AsyncNavigationRequest.{nameof(AsyncNavigationRequest.TargetViewModel)} must be {nameof(PageViewModel)}");
                    break;
            }
        }
        else
        {
            Logger.LogWarning("Unrecognized target for shell navigation: " + e.Parameter);
        }

        ObservePageForCompactLayout(ViewModel.CurrentPage);
        UpdatePageLoadingProgress();
        _pageInteractions.AttachPage(ViewModel.CurrentPage);
        AttachInteractionTarget(e.Content as IPageInteractionTarget);

        if (e.Content is Page element)
        {
            _lastNavigatedPageRef = new WeakReference<Page>(element);
            element.Loaded += FocusAfterLoaded;
        }

        UpdateCompactModeForCurrentPage();
    }

    /// <summary>
    /// Updates the compact/expanded state after a navigation or page-content change. Nested
    /// pages stay expanded while they have visible content; a settled empty list collapses
    /// to the page's search row. On the root page, the search box still drives the state.
    /// Driving this from navigation (rather than only from search-text changes) makes
    /// alias-based navigation expand correctly — an alias clears the search box before
    /// navigating, so the search-text transition alone would otherwise collapse the page.
    /// Transient pages always show the expanded UI, ignoring the compact setting entirely.
    /// </summary>
    private void UpdateCompactModeForCurrentPage(bool isSearchUpdate = false)
    {
        var settings = App.Current.Services.GetRequiredService<ISettingsService>().Settings;

        // The ShellViewModel's IsNested flag is only updated on forward navigation and is
        // never cleared when navigating back to the root page. Gate it on the current
        // page's own root-ness so a stale IsNested can't keep the home page expanded after
        // returning to it (e.g. after following a 1-character alias and going back).
        var isRootPage = ViewModel.CurrentPage?.IsRootPage ?? false;
        var nested = ViewModel.IsNested && !isRootPage;
        var hasQuery = !string.IsNullOrEmpty(ViewModel.CurrentPage?.SearchTextBox);
        var hasPageContent = ViewModel.CurrentPage?.HasContent != false;
        var isPageLoading = ViewModel.CurrentPage?.IsLoading == true;
        var expanded = CompactModeLayout.ShouldExpand(
            settings.CompactMode,
            ViewModel.IsTransient,
            nested,
            hasQuery,
            hasPageContent,
            isPageLoading);

        // Show results on the first keystroke. When a query briefly goes empty
        // during replacement, keep the page and the card expanded together.
        if (CompactModeLayout.ShouldDebounceCollapse(isSearchUpdate, ExpandedMode, expanded, HostWindow?.IsVisibleToUser == true) &&
            AnimationsEnabled)
        {
            QueueCompactLayoutUpdate(isSearchUpdate: true);
            return;
        }

        HandleExpandCompactOnUiThread(expanded);
    }

    private void ObservePageForCompactLayout(PageViewModel page)
    {
        if (ReferenceEquals(_compactLayoutPage, page))
        {
            return;
        }

        if (_compactLayoutPage is not null)
        {
            _compactLayoutPage.PropertyChanged -= CompactLayoutPage_PropertyChanged;
        }

        CancelContentHeightUpdate();
        _compactLayoutPage = page;
        _compactLayoutPage.PropertyChanged += CompactLayoutPage_PropertyChanged;
    }

    private bool IsPageLoading => !_isDisposed && HostWindow?.IsVisibleToUser == true &&
        (_pendingContent is not null || ViewModel.CurrentPage.IsLoading);

    private void UpdatePageLoadingProgress()
    {
        _pageLoadingTimer.Stop();
        PageLoadingProgress.Visibility = Visibility.Collapsed;
        if (IsPageLoading)
        {
            _pageLoadingTimer.Start();
        }
    }

    private void PageLoadingTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (IsPageLoading)
        {
            PageLoadingProgress.Visibility = Visibility.Visible;
        }
    }

    private void CompactLayoutPage_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PageViewModel.IsLoading))
        {
            UpdatePageLoadingProgress();
            if (sender is ContentPageViewModel)
            {
                CancelContentHeightUpdate();
                InvalidateMeasure();
            }
        }

        var queryChanged = e.PropertyName is nameof(PageViewModel.SearchTextBox);
        var contentChanged = e.PropertyName is nameof(PageViewModel.HasContent)
            or nameof(PageViewModel.ErrorMessage)
            or nameof(PageViewModel.IsLoading);
        if (!CompactModeLayout.ShouldUpdateForPageChange(
                ViewModel.CurrentPage?.IsRootPage == true,
                queryChanged,
                contentChanged))
        {
            return;
        }

        if (queryChanged || ViewModel.CurrentPage?.IsRootPage == true)
        {
            UpdateCompactModeForCurrentPage(isSearchUpdate: queryChanged);
            return;
        }

        QueueCompactLayoutUpdate();
    }

    private void CancelCompactLayoutUpdate()
    {
        _compactLayoutTimer.Stop();
        _compactLayoutVersion++;
    }

    private void QueueCompactLayoutUpdate(bool isSearchUpdate = false)
    {
        var page = ViewModel.CurrentPage;
        var version = ++_compactLayoutVersion;
        _compactLayoutTimer.Debounce(
            () => _queue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                // Input can still be queued when the timer expires under load.
                // Let it run first and check the text even if filtering is delayed.
                if (_isDisposed || version != _compactLayoutVersion ||
                    !ReferenceEquals(page, ViewModel.CurrentPage) ||
                    (isSearchUpdate && SearchBox.HasSearchText))
                {
                    return;
                }

                UpdateCompactModeForCurrentPage();
            }),
            TimeSpan.FromMilliseconds(100));
    }

    private void FocusAfterLoaded(object sender, RoutedEventArgs e)
    {
        var page = (Page)sender;
        page.Loaded -= FocusAfterLoaded;

        // Only handle focus for the latest navigated page
        if (_lastNavigatedPageRef is null || !_lastNavigatedPageRef.TryGetTarget(out var last) || !ReferenceEquals(page, last))
        {
            return;
        }

        // Cancel any previous pending focus work
        _focusAfterLoadedCts?.Cancel();
        _focusAfterLoadedCts?.Dispose();
        _focusAfterLoadedCts = new CancellationTokenSource();
        var token = _focusAfterLoadedCts.Token;

        AnnounceNavigationToPage(page);

        var shouldSearchBoxBeVisible = ViewModel.CurrentPage?.HasSearchBox ?? false;

        if (shouldSearchBoxBeVisible || page is not ContentPage)
        {
            ViewModel.IsSearchBoxVisible = shouldSearchBoxBeVisible;

            if (HostWindow?.IsVisibleToUser != true)
            {
                return;
            }

            // This Loaded can fire late when expanding out of compact mode (the page was
            // collapsed and never laid out). In that case the user is mid-typing in the
            // already-focused search box, so don't steal focus / select-all their input.
            if (_suppressSelectOnNextLoad)
            {
                _suppressSelectOnNextLoad = false;
                return;
            }

            SearchBox.FocusActiveControl();
            SearchBox.SelectSearch();
        }
        else
        {
            _ = Task.Run(
                async () =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    try
                    {
                        if (HostWindow?.IsVisibleToUser != true)
                        {
                            return;
                        }

                        await page.DispatcherQueue.EnqueueAsync(
                            async () =>
                            {
                                // I hate this so much, but it can take a while for the page to be ready to accept focus;
                                // focusing page with MarkdownTextBlock takes up to 5 attempts (* 100ms delay between attempts)
                                for (var i = 0; i < 10; i++)
                                {
                                    token.ThrowIfCancellationRequested();

                                    if (HostWindow?.IsVisibleToUser != true)
                                    {
                                        break;
                                    }

                                    if (FocusManager.FindFirstFocusableElement(page) is FrameworkElement frameworkElement)
                                    {
                                        var set = frameworkElement.Focus(FocusState.Programmatic);
                                        if (set)
                                        {
                                            break;
                                        }
                                    }

                                    await Task.Delay(100, token);
                                }

                                token.ThrowIfCancellationRequested();

                                // Update the search box visibility based on the current page:
                                // - We do this here after navigation so the focus is not jumping around too much,
                                //   it messes with screen readers if we do it too early
                                // - Since this should hide the search box on content pages, it's not a problem if we
                                //   wait for the code above to finish trying to focus the content
                                ViewModel.IsSearchBoxVisible = ViewModel.CurrentPage?.HasSearchBox ?? false;
                            });
                    }
                    catch (OperationCanceledException)
                    {
                        // Swallow cancellation - another FocusAfterLoaded invocation superseded this one
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError("Error during FocusAfterLoaded async focus work", ex);
                    }
                },
                token);
        }
    }

    private void AnnounceNavigationToPage(Page page)
    {
        var pageTitle = page switch
        {
            ListPage listPage => listPage.ViewModel?.Title,
            ContentPage contentPage => contentPage.ViewModel?.Title,
            _ => null,
        };

        if (string.IsNullOrEmpty(pageTitle))
        {
            pageTitle = ResourceLoaderInstance.GetString("UntitledPageTitle");
        }

        var announcement = string.Format(CultureInfo.CurrentCulture, _pageNavigatedAnnouncement.Format, pageTitle);

        UIHelper.AnnounceActionForAccessibility(RootFrame, announcement, "CommandPalettePageNavigatedTo");
    }

    private void ShellPage_LosingFocus(UIElement sender, LosingFocusEventArgs args)
    {
        if (HostWindow?.IsVisibleToUser != true || args.NewFocusedElement is null)
        {
            return;
        }

        // Empty-space clicks can move focus to a window ancestor, outside both the search bar's and the shell's key-event routes.
        // Keep the current control focused, but allow focus to move to other controls, flyouts, and dialogs.
        // With a bit of luck this won't bite us later.
        for (var ancestor = VisualTreeHelper.GetParent(this); ancestor is not null; ancestor = VisualTreeHelper.GetParent(ancestor))
        {
            if (ReferenceEquals(args.NewFocusedElement, ancestor))
            {
                args.TryCancel();
                return;
            }
        }
    }

    private void QuickAccessShelfItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: QuickAccessShelfItem item })
        {
            InvokeQuickAccessShelfItem(item);
        }
    }

    private IReadOnlyList<ICommandBarElement> CreateSearchBoxContextMenuItems()
    {
        List<ICommandBarElement> items = [];
        var settings = _settingsService.Settings;
        if (settings.CompactMode && ViewModel.CurrentPage?.IsRootPage == true)
        {
            var shelfItem = new AppBarButton
            {
                Label = ResourceLoaderInstance.GetString(settings.ShowQuickAccessShelf
                    ? "SearchBoxContextMenu_HideShelf"
                    : "SearchBoxContextMenu_ShowShelf"),
                Icon = new FontIcon { Glyph = settings.ShowQuickAccessShelf ? Glyphs.Hide : Glyphs.SipRedock },
            };
            shelfItem.Click += ToggleQuickAccessShelf_Click;
            items.Add(shelfItem);
            items.Add(new AppBarSeparator());
        }

        var settingsItem = new AppBarButton
        {
            Label = ResourceLoaderInstance.GetString("SearchBoxContextMenu_Settings"),
            Icon = new FontIcon { Glyph = Glyphs.Settings },
            KeyboardAcceleratorTextOverride = ResourceLoaderInstance.GetString("SearchBoxContextMenu_Settings_Shortcut"),
        };
        settingsItem.Click += (_, _) => WeakReferenceMessenger.Default.Send<OpenSettingsMessage>(new());
        items.Add(settingsItem);

        var helpItem = new AppBarButton
        {
            Label = ResourceLoaderInstance.GetString("SearchBoxContextMenu_Help"),
            Icon = new FontIcon { Glyph = Glyphs.Help },
        };
        helpItem.Click += (_, _) => WeakReferenceMessenger.Default.Send(new LaunchUriMessage(new Uri("https://aka.ms/PowerToysOverview_CmdPal")));
        items.Add(helpItem);
        return items;
    }

    private void ToggleQuickAccessShelf_Click(object sender, RoutedEventArgs e)
    {
        DismissQuickAccessShelfFeedback();
        _settingsService.UpdateSettings(settings => settings with
        {
            ShowQuickAccessShelf = !settings.ShowQuickAccessShelf,
        });

        var settings = _settingsService.Settings;
        _pendingShelfEnabledFeedback = settings.ShowQuickAccessShelf;
        if (_pendingShelfEnabledFeedback)
        {
            // Apply the new configuration now; the settings event only queues its update.
            QuickAccessShelf.SetItemConfiguration(
                GetQuickAccessShelfRecentCommandsPlacement(settings),
                settings.QuickAccessShelfPinnedCommandLimit,
                settings.RecentCommandsDisplayLimit,
                forceRebuild: true);
        }
        else if (ExpandedMode)
        {
            WeakReferenceMessenger.Default.Send(new ShowToastMessage(
                ResourceLoaderInstance.GetString("SearchBoxContextMenu_ShelfHiddenToast")));
        }
    }

    private void QuickAccessShelf_RebuildCompleted(object? sender, bool succeeded)
    {
        if (!_pendingShelfEnabledFeedback)
        {
            return;
        }

        _pendingShelfEnabledFeedback = false;
        var settings = _settingsService.Settings;
        if (!succeeded || _isDisposed || HostWindow?.IsVisibleToUser != true ||
            !settings.CompactMode || !settings.ShowQuickAccessShelf || ViewModel.CurrentPage?.IsRootPage != true)
        {
            return;
        }

        if (!QuickAccessShelf.HasItems)
        {
            QuickAccessShelfEmptyTeachingTip.IsOpen = true;
        }
        else if (ExpandedMode)
        {
            WeakReferenceMessenger.Default.Send(new ShowToastMessage(
                ResourceLoaderInstance.GetString("SearchBoxContextMenu_ShelfEnabledToast")));
        }
    }

    private void QuickAccessShelfSettings_Click(object sender, object e)
    {
        DismissQuickAccessShelfFeedback();
        OpenSettings(new OpenSettingsMessage(SettingsLinkId: SettingsLinkIds.Appearance.QuickAccessShelf));
    }

    private void QuickAccessShelfHide_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.UpdateSettings(settings => settings with { ShowQuickAccessShelf = false });
    }

    private void QuickAccessShelfItem_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: QuickAccessShelfItem item } button)
        {
            // Match list-item selection: hydrate the command context in the background once the
            // user reaches an item, so the first shortcut/context request does not block the UI.
            _ = EnsureQuickAccessShelfContextAsync(button, item);
        }
    }

    private void QuickAccessShelfItem_AccessKeyInvoked(UIElement sender, AccessKeyInvokedEventArgs args)
    {
        var modifiers = KeyModifiers.GetCurrent();
        if (!QuickAccessShelfShortcuts.IsSelectionAccessKey(modifiers.Ctrl, modifiers.Shift, modifiers.Win))
        {
            // Leave plain Alt+# unhandled so the Button performs its normal access-key action.
            return;
        }

        // WinUI resolves Alt+Shift+# through this same native access key as Alt+#. Handle the
        // shifted form at the target so it only moves focus and cannot activate the Button.
        args.Handled = true;
        if (sender is Button button)
        {
            _ = button.Focus(FocusState.Keyboard);
        }
    }

    private async void QuickAccessShelfItem_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { Tag: QuickAccessShelfItem item } button)
        {
            return;
        }

        if (!e.TryGetPosition(button, out var position))
        {
            position = new Point(0, button.ActualHeight);
        }

        e.Handled = true;
        try
        {
            await OpenQuickAccessShelfContextMenuAsync(button, item, position);
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to open a quick access item context menu", ex);
        }
    }

    private void QuickAccessShelfItem_ContextCanceled(UIElement sender, RoutedEventArgs e)
    {
        ReleaseQuickAccessShelfContext();
    }

    private void QuickAccessShelfItem_DragStarting(UIElement sender, DragStartingEventArgs args)
    {
        try
        {
            if (sender is not Button { Tag: QuickAccessShelfItem item })
            {
                args.Cancel = true;
                return;
            }

            _draggedQuickAccessShelfItem = item;
            _quickAccessShelfDragToken = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            if (item.DataPackage is not null)
            {
                DataPackageTransfer.Copy(item.DataPackage, args.Data);
            }
            else
            {
                args.Data.RequestedOperation = DataPackageOperation.Move;
            }

            args.Data.Properties[QuickAccessShelfDragProperty] = _quickAccessShelfDragToken;
            args.Data.SetData(QuickAccessShelfDragProperty, _quickAccessShelfDragToken);
            args.AllowedOperations =
                args.Data.RequestedOperation |
                DataPackageOperation.Move |
                (item.DataPackage is null ? DataPackageOperation.None : DataPackageOperation.Copy);

            QuickAccessShelfRemoveDropTarget.BorderThickness = new Thickness(1);
            QuickAccessShelfRemoveDropTarget.Visibility = Visibility.Visible;
            QuickAccessShelfPinDropTarget.BorderThickness = new Thickness(1);
            QuickAccessShelfPinDropTarget.Visibility = item.CanPin && !QuickAccessShelf.VisibleItems.Any(visibleItem => visibleItem.IsPinned)
                ? Visibility.Visible
                : Visibility.Collapsed;

            _quickAccessShelfDragStarted = true;
            DragStateChanged?.Invoke(this, new PageDragStateChangedEventArgs(true));
        }
        catch (Exception ex)
        {
            args.Cancel = true;
            CompleteQuickAccessShelfDrag();
            Logger.LogError("Failed to start dragging a quick access item", ex);
        }
    }

    private void QuickAccessShelfItem_DropCompleted(UIElement sender, DropCompletedEventArgs args)
    {
        CompleteQuickAccessShelfDrag();
    }

    private void QuickAccessShelfItem_DragOver(object sender, DragEventArgs e)
    {
        if (sender is not Grid { Tag: QuickAccessShelfItem target } targetGrid ||
            !TryGetDraggedQuickAccessShelfItem(e, out var source) ||
            !target.IsPinned ||
            (!source.IsPinned && !source.CanPin) ||
            (source.ProviderId == target.ProviderId && source.CommandId == target.CommandId))
        {
            return;
        }

        var placeAfter = e.GetPosition(targetGrid).X >= targetGrid.ActualWidth / 2;
        SetQuickAccessShelfDropTarget(targetGrid, placeAfter);
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = _quickAccessShelfChangeOrderDragCaption;
        e.DragUIOverride.IsCaptionVisible = true;
        e.Handled = true;
    }

    private void QuickAccessShelfItem_DragLeave(object sender, DragEventArgs e)
    {
        if (ReferenceEquals(sender, _quickAccessShelfDropTarget))
        {
            SetQuickAccessShelfDropTarget(null, placeAfter: false);
        }
    }

    private void QuickAccessShelfItem_Drop(object sender, DragEventArgs e)
    {
        if (sender is not Grid { Tag: QuickAccessShelfItem target } targetGrid ||
            !TryGetDraggedQuickAccessShelfItem(e, out var source) ||
            !target.IsPinned ||
            (!source.IsPinned && !source.CanPin))
        {
            return;
        }

        var placeAfter = e.GetPosition(targetGrid).X >= targetGrid.ActualWidth / 2;
        if (QuickAccessShelf.TryPlacePinnedItem(source, target, placeAfter))
        {
            e.AcceptedOperation = DataPackageOperation.Move;
        }

        SetQuickAccessShelfDropTarget(null, placeAfter: false);
        e.Handled = true;
    }

    private void QuickAccessShelfRemoveDropTarget_DragOver(object sender, DragEventArgs e)
    {
        if (!TryGetDraggedQuickAccessShelfItem(e, out _))
        {
            return;
        }

        QuickAccessShelfRemoveDropTarget.BorderThickness = new Thickness(2);
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = AutomationProperties.GetName(QuickAccessShelfRemoveDropTarget);
        e.DragUIOverride.IsCaptionVisible = true;
        e.Handled = true;
    }

    private void QuickAccessShelfPinDropTarget_DragOver(object sender, DragEventArgs e)
    {
        if (!TryGetDraggedQuickAccessShelfItem(e, out var item) || !item.CanPin)
        {
            return;
        }

        QuickAccessShelfPinDropTarget.BorderThickness = new Thickness(2);
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = AutomationProperties.GetName(QuickAccessShelfPinDropTarget);
        e.DragUIOverride.IsCaptionVisible = true;
        e.Handled = true;
    }

    private void QuickAccessShelfPinDropTarget_DragLeave(object sender, DragEventArgs e)
    {
        QuickAccessShelfPinDropTarget.BorderThickness = new Thickness(1);
    }

    private void QuickAccessShelfPinDropTarget_Drop(object sender, DragEventArgs e)
    {
        if (!TryGetDraggedQuickAccessShelfItem(e, out var item) || !item.CanPin)
        {
            return;
        }

        if (QuickAccessShelf.TryPinItem(item))
        {
            e.AcceptedOperation = DataPackageOperation.Move;
        }

        e.Handled = true;
    }

    private void QuickAccessShelfRemoveDropTarget_DragLeave(object sender, DragEventArgs e)
    {
        QuickAccessShelfRemoveDropTarget.BorderThickness = new Thickness(1);
    }

    private void QuickAccessShelfRemoveDropTarget_Drop(object sender, DragEventArgs e)
    {
        if (!TryGetDraggedQuickAccessShelfItem(e, out var item))
        {
            return;
        }

        if (QuickAccessShelf.TryRemoveItem(item))
        {
            e.AcceptedOperation = DataPackageOperation.Move;
        }

        e.Handled = true;
    }

    private bool TryGetDraggedQuickAccessShelfItem(DragEventArgs e, out QuickAccessShelfItem item)
    {
        item = null!;
        if (_draggedQuickAccessShelfItem is null ||
            _quickAccessShelfDragToken is null ||
            !e.DataView.Properties.TryGetValue(QuickAccessShelfDragProperty, out var token) ||
            token is not string tokenText ||
            !string.Equals(tokenText, _quickAccessShelfDragToken, StringComparison.Ordinal))
        {
            return false;
        }

        item = _draggedQuickAccessShelfItem;
        return true;
    }

    private void SetQuickAccessShelfDropTarget(Grid? target, bool placeAfter)
    {
        if (ReferenceEquals(_quickAccessShelfDropTarget, target) &&
            (_quickAccessShelfDropTarget is null || _quickAccessShelfDropAfter == placeAfter))
        {
            return;
        }

        if (_quickAccessShelfDropTarget is not null)
        {
            GetQuickAccessShelfDropIndicator(_quickAccessShelfDropTarget).Visibility = Visibility.Collapsed;
        }

        _quickAccessShelfDropTarget = target;
        _quickAccessShelfDropAfter = placeAfter;
        if (target is not null)
        {
            var indicator = GetQuickAccessShelfDropIndicator(target);
            indicator.HorizontalAlignment = placeAfter ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            indicator.Visibility = Visibility.Visible;
        }
    }

    private static Border GetQuickAccessShelfDropIndicator(Grid target)
    {
        return target.Children
            .OfType<Border>()
            .First(border => string.Equals(border.Tag as string, QuickAccessShelfDropIndicatorTag, StringComparison.Ordinal));
    }

    private void CompleteQuickAccessShelfDrag()
    {
        SetQuickAccessShelfDropTarget(null, placeAfter: false);
        QuickAccessShelfPinDropTarget.Visibility = Visibility.Collapsed;
        QuickAccessShelfPinDropTarget.BorderThickness = new Thickness(1);
        QuickAccessShelfRemoveDropTarget.Visibility = Visibility.Collapsed;
        QuickAccessShelfRemoveDropTarget.BorderThickness = new Thickness(1);
        _draggedQuickAccessShelfItem = null;
        _quickAccessShelfDragToken = null;

        if (_quickAccessShelfDragStarted)
        {
            _quickAccessShelfDragStarted = false;
            DragStateChanged?.Invoke(this, new PageDragStateChangedEventArgs(false));
        }
    }

    private void InvokeQuickAccessShelfItem(QuickAccessShelfItem item)
    {
        WeakReferenceMessenger.Default.Send(item.GetPerformCommandMessage(ViewModel.CurrentPage));
    }

    private async Task HandleQuickAccessShelfItemKeyAsync(Button anchor, QuickAccessShelfItem item, KeyChord chord)
    {
        try
        {
            var context = await EnsureQuickAccessShelfContextAsync(anchor, item);
            if (!IsCurrentQuickAccessShelfContext(anchor, item) || context is null)
            {
                return;
            }

            QuickAccessShelfItemActions.TryHandleKey(
                context,
                chord,
                message => WeakReferenceMessenger.Default.Send(message),
                submenu => ShowQuickAccessShelfContextMenu(anchor, item, position: null, submenu));
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to handle a quick access item shortcut", ex);
        }
    }

    private async Task OpenQuickAccessShelfContextMenuAsync(Button anchor, QuickAccessShelfItem item, Point? position)
    {
        var context = await EnsureQuickAccessShelfContextAsync(anchor, item);
        if (!IsCurrentQuickAccessShelfContext(anchor, item) || context?.CanOpenContextMenu != true)
        {
            return;
        }

        ShowQuickAccessShelfContextMenu(anchor, item, position);
    }

    private void ShowQuickAccessShelfContextMenu(
        Button anchor,
        QuickAccessShelfItem item,
        Point? position,
        CommandContextItemViewModel? initialSubmenu = null)
    {
        _quickAccessShelfMenuHost.ShowAfterKeyEvent(() =>
        {
            if (!IsCurrentQuickAccessShelfContext(anchor, item) ||
                _quickAccessShelfContextViewModel is not { CanOpenContextMenu: true } context)
            {
                return null;
            }

            return new ContextMenuRequest(context)
            {
                Anchor = new ContextMenuAnchor(anchor, position, FlyoutPlacementMode.BottomEdgeAlignedLeft, ContextMenuFilterLocation.Top),
                InitialSubmenu = initialSubmenu,
            };
        });
    }

    void IContextMenuOwner.ShowContextMenu(ContextMenuRequest request) => _itemActions.ShowContextMenu(request);

    void IContextMenuOwner.ShowContextMenuAfterKeyEvent(ICommandBarContext context, CommandContextItemViewModel? initialSubmenu) =>
        _itemActions.ShowContextMenuAfterKeyEvent(context, initialSubmenu);

    void IContextMenuOwner.CloseContextMenu()
    {
        _itemActions.CloseContextMenu();
        ReleaseQuickAccessShelfContext();
    }

    private Task<ListItemViewModel?> EnsureQuickAccessShelfContextAsync(Button anchor, QuickAccessShelfItem item)
    {
        if (HostWindow?.IsVisibleToUser != true ||
            !IsQuickAccessShelfVisible ||
            !QuickAccessShelf.VisibleItems.Any(candidate => ReferenceEquals(candidate, item)) ||
            ViewModel.CurrentPage is not ListViewModel { IsMainPage: true } pageContext)
        {
            return Task.FromResult<ListItemViewModel?>(null);
        }

        _quickAccessShelfContextAnchor = anchor;
        if (ReferenceEquals(_quickAccessShelfContextItem, item) &&
            ReferenceEquals(_quickAccessShelfContextPage, pageContext))
        {
            if (_quickAccessShelfContextViewModel is not null)
            {
                return Task.FromResult<ListItemViewModel?>(_quickAccessShelfContextViewModel);
            }

            if (_quickAccessShelfContextTask is not null)
            {
                return _quickAccessShelfContextTask;
            }
        }

        ReleaseQuickAccessShelfContext();
        _quickAccessShelfContextItem = item;
        _quickAccessShelfContextAnchor = anchor;
        _quickAccessShelfContextPage = pageContext;
        var contextVersion = _quickAccessShelfContextVersion;
        var contextItem = item.GetContextMenuItem();

        var buildTask = Task.Run(() => BuildQuickAccessShelfContext(contextItem, pageContext));
        var completionTask = buildTask.ContinueWith(
            task => CompleteQuickAccessShelfContext(contextVersion, item, pageContext, task.Result),
            CancellationToken.None,
            TaskContinuationOptions.None,
            _mainTaskScheduler);
        _quickAccessShelfContextTask = completionTask;
        return completionTask;
    }

    private ListItemViewModel? BuildQuickAccessShelfContext(InProcObject<IListItem> item, IPageContext pageContext)
    {
        ListItemViewModel? context = null;
        try
        {
            context = new ListItemViewModel(item.Safe, new WeakReference<IPageContext>(pageContext), _contextMenuFactory);
            if (context.SafeFastInit() && context.SafeInitializeProperties() && context.SafeSlowInit())
            {
                return context;
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to build a quick access item command context", ex);
        }

        context?.SafeCleanup();
        return null;
    }

    private ListItemViewModel? CompleteQuickAccessShelfContext(
        long contextVersion,
        QuickAccessShelfItem item,
        ListViewModel pageContext,
        ListItemViewModel? context)
    {
        var isCurrent = !_isDisposed &&
            HostWindow?.IsVisibleToUser == true &&
            contextVersion == _quickAccessShelfContextVersion &&
            ReferenceEquals(_quickAccessShelfContextItem, item) &&
            ReferenceEquals(_quickAccessShelfContextPage, pageContext) &&
            ReferenceEquals(ViewModel.CurrentPage, pageContext) &&
            IsQuickAccessShelfVisible &&
            QuickAccessShelf.VisibleItems.Any(candidate => ReferenceEquals(candidate, item));
        if (!isCurrent)
        {
            if (contextVersion == _quickAccessShelfContextVersion && ReferenceEquals(_quickAccessShelfContextItem, item))
            {
                ReleaseQuickAccessShelfContext();
            }

            CleanupQuickAccessShelfContext(context);
            return null;
        }

        _quickAccessShelfContextTask = null;
        if (context is null)
        {
            return null;
        }

        _quickAccessShelfContextViewModel = context;
        return context;
    }

    private bool IsCurrentQuickAccessShelfContext(Button anchor, QuickAccessShelfItem item) =>
        !_isDisposed &&
        IsLoaded &&
        HostWindow?.IsVisibleToUser == true &&
        !IsContentDialogActive &&
        IsQuickAccessShelfVisible &&
        ReferenceEquals(_quickAccessShelfContextAnchor, anchor) &&
        ReferenceEquals(_quickAccessShelfContextItem, item) &&
        ReferenceEquals(_quickAccessShelfContextPage, ViewModel.CurrentPage) &&
        ViewModel.CurrentPage is ListViewModel { IsMainPage: true } &&
        ReferenceEquals(anchor.Tag, item) &&
        QuickAccessShelf.VisibleItems.Any(candidate => ReferenceEquals(candidate, item));

    private void ReleaseQuickAccessShelfContext()
    {
        _quickAccessShelfMenuHost.Close();
        _quickAccessShelfContextVersion++;
        var context = _quickAccessShelfContextViewModel;
        _quickAccessShelfContextItem = null;
        _quickAccessShelfContextViewModel = null;
        _quickAccessShelfContextTask = null;
        _quickAccessShelfContextAnchor = null;
        _quickAccessShelfContextPage = null;

        QuickAccessShelfContextMenuFlyout.ViewModel.Close();
        CleanupQuickAccessShelfContext(context);
    }

    private static void CleanupQuickAccessShelfContext(ListItemViewModel? context)
    {
        if (context is not null)
        {
            // Cleanup can release extension objects and must not run on the UI thread.
            _ = Task.Run(context.SafeCleanup);
        }
    }

    private bool TryHandleQuickAccessShelfItemKeyDown(KeyRoutedEventArgs e, KeyModifiers modifiers)
    {
        if (!IsQuickAccessShelfVisible ||
            FindQuickAccessShelfButton(e.OriginalSource as DependencyObject) is not Button { Tag: QuickAccessShelfItem item } anchor)
        {
            return false;
        }

        var chord = KeyChordHelpers.FromModifiers(modifiers.Ctrl, modifiers.Alt, modifiers.Shift, modifiers.Win, e.Key, 0);
        if (QuickAccessShelfItemActions.ShouldHandleKey(chord))
        {
            // Claim the chord while its extension context initializes off the UI thread.
            e.Handled = true;
            _ = HandleQuickAccessShelfItemKeyAsync(anchor, item, chord);
        }

        // Leave native button keys unhandled without routing them to the main list's selection.
        return true;
    }

    private bool TryHandleQuickAccessShelfAccessKey(KeyChord chord)
    {
        if (!IsQuickAccessShelfVisible)
        {
            return false;
        }

        var key = (VirtualKey)chord.Vkey;
        switch (QuickAccessShelfShortcuts.ResolveSelectionShortcut(
            chord,
            QuickAccessShelf.VisibleItemCount,
            _accessKeyMode.IsActive))
        {
            case QuickAccessShelfShortcuts.SelectionShortcutTarget.Visible:
                var item = QuickAccessShelf.VisibleItems[QuickAccessShelfShortcuts.GetTopRowShortcutIndex(key)];
                if (chord.Modifiers.HasFlag(VirtualKeyModifiers.Shift))
                {
                    var button = QuickAccessShelfItemsHost.FindDescendants()
                        .OfType<Button>()
                        .FirstOrDefault(candidate => ReferenceEquals(candidate.Tag, item));
                    if (button is null)
                    {
                        return true;
                    }

                    _ = button.Focus(FocusState.Keyboard);
                }
                else
                {
                    InvokeQuickAccessShelfItem(item);
                }

                return true;
            case QuickAccessShelfShortcuts.SelectionShortcutTarget.Unavailable:
                return true;
            default:
                return false;
        }
    }

    private bool TryHandleListPageNumberedShortcut(KeyChord chord)
    {
        var plainAltAction = _settingsService.Settings.ListItemAltNumberBehavior == AltNumberShortcutBehavior.Select
            ? NumberedItemShortcuts.ShortcutAction.Select
            : NumberedItemShortcuts.ShortcutAction.Invoke;
        var shortcut = NumberedItemShortcuts.Resolve(
            chord,
            plainAltAction,
            _accessKeyMode.IsActive);

        if (shortcut is null ||
            !ItemActionsAllowed ||
            RootFrame.Content is not ListPage listPage)
        {
            return false;
        }

        listPage.HandleNumberedShortcut(shortcut.Value);
        return true;
    }

    internal void ApplyPaletteText(ThemeSnapshot theme)
    {
        PaletteText.Apply(theme.PaletteTextColors, theme.SemanticColors, TopBarGrid, ContentGrid, MainCommandBar, DetailsContent);
        FiltersDropDown.ApplyTheme(theme.FilterButton, theme.FilterPopup);
    }

    internal bool TryHandleAccessKey(KeyChord chord)
    {
        if (!_canHandleAccessKeys ||
            NumberedItemShortcuts.GetTopRowShortcutIndex((VirtualKey)chord.Vkey) < 0)
        {
            return false;
        }

        return IsQuickAccessShelfVisible
            ? TryHandleQuickAccessShelfAccessKey(chord)
            : TryHandleListPageNumberedShortcut(chord);
    }

    private void FocusManager_GotFocus(object? sender, FocusManagerGotFocusEventArgs e)
    {
        if (XamlRoot is { } xamlRoot &&
            e.NewFocusedElement is FrameworkElement element &&
            ReferenceEquals(element.XamlRoot, xamlRoot))
        {
            _canHandleAccessKeys = IsFocusWithinShell(element);
        }
    }

    private void FocusManager_LosingFocus(object? sender, LosingFocusEventArgs e)
    {
        if (e.NewFocusedElement is null &&
            XamlRoot is { } xamlRoot &&
            e.OldFocusedElement is FrameworkElement oldElement &&
            ReferenceEquals(oldElement.XamlRoot, xamlRoot))
        {
            _canHandleAccessKeys = true;
        }
    }

    private bool IsFocusWithinShell(FrameworkElement element) =>
        ReferenceEquals(element, this) ||
        ReferenceEquals(element.FindAscendant<ShellPage>(), this);

    private void QuickAccessShelfItemsHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        QuickAccessShelf.UpdateVisibleCapacity(e.NewSize.Width, QuickAccessShelfButtonWidth, QuickAccessShelfSpacing);
    }

    private void UpdateQuickAccessShelfCapacity()
    {
        QuickAccessShelf.UpdateVisibleCapacity(QuickAccessShelfItemsHost.ActualWidth, QuickAccessShelfButtonWidth, QuickAccessShelfSpacing);
    }

    private void QuickAccessOverflowFlyout_Opening(object sender, object e)
    {
        RebuildQuickAccessOverflowMenu();
    }

    private void RebuildQuickAccessOverflowMenu()
    {
        QuickAccessOverflowFlyout.Items.Clear();

        foreach (var item in QuickAccessShelf.OverflowItems)
        {
            if (item.StartsNewSection && QuickAccessOverflowFlyout.Items.Count > 0)
            {
                QuickAccessOverflowFlyout.Items.Add(new MenuFlyoutSeparator());
            }

            var iconBox = new IconBox
            {
                Width = 16,
                Height = 16,
                SourceKey = item.Icon,
            };
            iconBox.SourceRequested += IconProvider.SourceRequested16;

            var menuItem = new MenuFlyoutItem
            {
                Text = item.Title,
                Tag = item,
                Icon = new ContentIcon { Content = iconBox },
            };
            menuItem.Click += QuickAccessOverflowItem_Click;
            QuickAccessOverflowFlyout.Items.Add(menuItem);
        }
    }

    private void UpdateQuickAccessShelfOverflowButton()
    {
        QuickAccessOverflowButton.Margin = QuickAccessShelf.HasOverflow && QuickAccessShelf.VisibleItemCount > 0
            ? new Thickness(QuickAccessShelfSpacing, 0, 0, 0)
            : default;
    }

    private void QuickAccessOverflowItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: QuickAccessShelfItem snapshotItem })
        {
            return;
        }

        // The flyout is a stable snapshot while open. If commands refresh in the background,
        // invoke the current view model for the same command rather than the stale snapshot.
        foreach (var currentItem in QuickAccessShelf.Items)
        {
            if (currentItem.ProviderId == snapshotItem.ProviderId &&
                currentItem.CommandId == snapshotItem.CommandId)
            {
                InvokeQuickAccessShelfItem(currentItem);
                return;
            }
        }
    }

    private static void ShellPage_OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var shellPage = (ShellPage)sender;
        if (shellPage.IsContentDialogActive)
        {
            return;
        }

        var modifiers = KeyModifiers.GetCurrent();

        switch (e.Key)
        {
            case VirtualKey.Escape when shellPage.CancelPendingContent():
                e.Handled = true;
                break;
            case VirtualKey.Left when modifiers.OnlyAlt: // Alt+Left arrow
                ((ShellPage)sender).HandleNavigateBack();
                e.Handled = true;
                break;
            case VirtualKey.Home when modifiers.OnlyAlt: // Alt+Home
                ((ShellPage)sender).ViewModel.GoHome(withAnimation: false);
                e.Handled = true;
                break;
            case (VirtualKey)188 when modifiers.OnlyCtrl: // Ctrl+,
                WeakReferenceMessenger.Default.Send<OpenSettingsMessage>(new());
                e.Handled = true;
                break;
            case VirtualKey.F when modifiers.OnlyAlt: // Alt+F: toggle filter focus
                // Alt+F access key in FilterDropDown will actually handle this instead, and I want it set to show the cue,
                // but I also want to support Alt+F when the access key mode is not active, so I will handle it here as well.
                shellPage.ToggleFilterFocus();
                e.Handled = true;
                break;
            case VirtualKey.Down when modifiers.None:
                // Preserve native shelf-button input while allowing Down to expand from the search box.
                if (FindQuickAccessShelfButton(e.OriginalSource as DependencyObject) is null &&
                    shellPage.TryExpandCollapsedCompact())
                {
                    e.Handled = true;
                }

                break;
            case VirtualKey.Down when modifiers.OnlyAlt:
                if (shellPage.TryExpandCollapsedCompact())
                {
                    e.Handled = true;
                }
                else
                {
                    // Outside collapsed compact mode, Alt+Down remains available to requested
                    // command keybindings just like every other unreserved chord.
                    goto default;
                }

                break;
            case VirtualKey.Tab when modifiers.None:
                // When the shelf is present, Tab must be allowed to enter its icon buttons.
                // Without a shelf, retain compact mode's existing Tab-to-expand behavior.
                if (!shellPage.IsQuickAccessShelfVisible && shellPage.TryExpandCollapsedCompact())
                {
                    e.Handled = true;
                }

                break;
            default:
                {
                    var chord = KeyChordHelpers.FromModifiers(
                        ctrl: modifiers.Ctrl,
                        alt: modifiers.Alt,
                        shift: modifiers.Shift,
                        win: modifiers.Win,
                        vkey: e.Key);
                    if (shellPage.TryHandleAccessKey(chord))
                    {
                        e.Handled = true;
                        break;
                    }

                    if (shellPage.TryHandleQuickAccessShelfItemKeyDown(e, modifiers))
                    {
                        break;
                    }

                    if (!shellPage.ItemActionsAllowed)
                    {
                        break;
                    }

                    e.Handled = shellPage._pageInteractions.TryCommandKeybinding(
                        modifiers.Ctrl, modifiers.Alt, modifiers.Shift, modifiers.Win, e.Key);
                    if (!e.Handled)
                    {
                        e.Handled = shellPage._itemActions.TryHandleShortcut(chord);
                    }

                    break;
                }
        }
    }

    private void ShellPage_OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (IsContentDialogActive)
        {
            return;
        }

        var modifiers = KeyModifiers.GetCurrent();
        var chord = KeyChordHelpers.FromModifiers(modifiers.Ctrl, modifiers.Alt, modifiers.Shift, modifiers.Win, e.Key, 0);
        if (FindQuickAccessShelfButton(e.OriginalSource as DependencyObject) is null &&
            (TryHandleItemAction(e) || _itemActions.TryHandleKey(chord)))
        {
            e.Handled = true;
            return;
        }

        if (e.Key == VirtualKey.Escape)
        {
            HandleNavigateBack();
            e.Handled = true;
        }
    }

    private bool TryHandleItemAction(KeyRoutedEventArgs e)
    {
        if (!ItemActionsAllowed || IsContentDialogActive || _pageInteractions.CurrentTarget is null)
        {
            return false;
        }

        var mods = KeyModifiers.GetCurrent();
        switch (e.Key)
        {
            // Ctrl+Enter
            case VirtualKey.Enter when mods.OnlyCtrl:
                _pageInteractions.ActivateSecondary();
                break;

            // Enter
            case VirtualKey.Enter when mods.None:
                _pageInteractions.ActivatePrimary();
                break;

            // Ctrl+K
            case VirtualKey.K when mods.OnlyCtrl:
                _pageInteractions.OpenContextMenu();
                break;
            default:
                return false;
        }

        e.Handled = true;
        return true;
    }

    private ContextMenuAnchor GetDefaultContextMenuAnchor()
    {
        return new(
            ContentGrid,
            new Point(ContentGrid.ActualWidth, ContentGrid.ActualHeight),
            FlyoutPlacementMode.TopEdgeAlignedRight,
            ContextMenuFilterLocation.Bottom);
    }

    private void ShellPage_OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        try
        {
            var ptr = e.Pointer;
            var ptrPt = e.GetCurrentPoint(this);
            if (ptr.PointerDeviceType == PointerDeviceType.Mouse)
            {
                if (ptrPt.Properties.IsXButton1Pressed)
                {
                    HandleNavigateBack();
                    return;
                }
            }

            var isPrimaryPointerPressed = ptr.PointerDeviceType == PointerDeviceType.Mouse
                ? ptrPt.Properties.IsLeftButtonPressed
                : ptrPt.IsInContact;
            if (IsQuickAccessShelfVisible &&
                isPrimaryPointerPressed &&
                FindQuickAccessShelfButton(e.OriginalSource as DependencyObject) is Button dragSource)
            {
                _quickAccessShelfPendingDragSource = dragSource;
                _quickAccessShelfPendingDragPointerId = ptr.PointerId;
                _quickAccessShelfPendingDragStart = ptrPt.Position;
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("Error handling mouse button press event", ex);
        }
    }

    private void ShellPage_OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_quickAccessShelfStartDragPending ||
            _quickAccessShelfPendingDragSource is not Button dragSource ||
            _quickAccessShelfPendingDragPointerId != e.Pointer.PointerId)
        {
            return;
        }

        var pointerPoint = e.GetCurrentPoint(this);
        var isPrimaryPointerPressed = e.Pointer.PointerDeviceType == PointerDeviceType.Mouse
            ? pointerPoint.Properties.IsLeftButtonPressed
            : pointerPoint.IsInContact;
        if (!isPrimaryPointerPressed)
        {
            ClearQuickAccessShelfPendingDrag();
            return;
        }

        var dragDistanceX = Math.Abs(pointerPoint.Position.X - _quickAccessShelfPendingDragStart.X);
        var dragDistanceY = Math.Abs(pointerPoint.Position.Y - _quickAccessShelfPendingDragStart.Y);
        if (dragDistanceX < QuickAccessShelfDragThreshold && dragDistanceY < QuickAccessShelfDragThreshold)
        {
            return;
        }

        var dragPointerPoint = e.GetCurrentPoint(dragSource);
        ClearQuickAccessShelfPendingDrag();
        _quickAccessShelfStartDragPending = true;
        e.Handled = true;
        _ = StartQuickAccessShelfDragAsync(dragSource, dragPointerPoint);
    }

    private void ShellPage_OnPointerReleased(object sender, PointerRoutedEventArgs e) => ClearQuickAccessShelfPendingDrag(e.Pointer.PointerId);

    private void ShellPage_OnPointerCanceled(object sender, PointerRoutedEventArgs e) => ClearQuickAccessShelfPendingDrag(e.Pointer.PointerId);

    private void ShellPage_OnPointerCaptureLost(object sender, PointerRoutedEventArgs e) => ClearQuickAccessShelfPendingDrag(e.Pointer.PointerId);

    private async Task StartQuickAccessShelfDragAsync(Button dragSource, PointerPoint pointerPoint)
    {
        try
        {
            await dragSource.StartDragAsync(pointerPoint);
        }
        catch (Exception ex)
        {
            CompleteQuickAccessShelfDrag();
            Logger.LogError("Failed to initiate dragging a quick access item", ex);
        }
        finally
        {
            _quickAccessShelfStartDragPending = false;
            ClearQuickAccessShelfPendingDrag();
        }
    }

    private static Button? FindQuickAccessShelfButton(DependencyObject? source)
    {
        for (var current = source; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is Button { Tag: QuickAccessShelfItem } button)
            {
                return button;
            }
        }

        return null;
    }

    private void ClearQuickAccessShelfPendingDrag(uint pointerId)
    {
        if (_quickAccessShelfPendingDragPointerId == pointerId)
        {
            ClearQuickAccessShelfPendingDrag();
        }
    }

    private void ClearQuickAccessShelfPendingDrag()
    {
        _quickAccessShelfPendingDragSource = null;
        _quickAccessShelfPendingDragPointerId = null;
    }

    public void Receive(ExpandCompactModeMessage message)
    {
        // The layout may already reflect this search update.
        if (ExpandedMode == message.Expanded)
        {
            return;
        }

        // Re-evaluate from the current authoritative page state rather than applying the
        // message's snapshot directly. The message can race with navigation: following a
        // 1-character alias clears the home search (sending a "collapse") right as we
        // navigate to a nested page that must stay expanded. Recomputing here keeps the
        // final state consistent regardless of message/navigation ordering.
        this.DispatcherQueue.TryEnqueue(() => UpdateCompactModeForCurrentPage(isSearchUpdate: true));
    }

    private static RecentCommandsPlacement GetQuickAccessShelfRecentCommandsPlacement(SettingsModel settings)
    {
        return settings.ShowQuickAccessShelf
            ? settings.RecentCommandsOnQuickAccessShelf
            : RecentCommandsPlacement.Hidden;
    }

    private void OnSettingsChanged(ISettingsService sender, SettingsModel args)
    {
        // Comparing and updating the search and compact-layout settings on the UI thread keeps the
        // state single-threaded regardless of which thread raises the event.
        var compactMode = args.CompactMode;
        var quickAccessShelfEnabled = args.ShowQuickAccessShelf;
        var recentCommandsPlacement = GetQuickAccessShelfRecentCommandsPlacement(args);
        var pinnedCommandLimit = args.QuickAccessShelfPinnedCommandLimit;
        var recentCommandLimit = args.RecentCommandsDisplayLimit;
        this.DispatcherQueue.TryEnqueue(() =>
        {
            SearchBox.MultilineSearchInput = args.MultilineSearchInput;
            QuickAccessShelf.SetItemConfiguration(
                recentCommandsPlacement,
                pinnedCommandLimit,
                recentCommandLimit);

            var compactModeChanged = compactMode != _compactMode;
            var quickAccessShelfChanged = quickAccessShelfEnabled != _quickAccessShelfEnabled;
            if (!compactModeChanged && !quickAccessShelfChanged)
            {
                return;
            }

            _compactMode = compactMode;
            _quickAccessShelfEnabled = quickAccessShelfEnabled;

            if (compactModeChanged)
            {
                UpdateCompactModeForCurrentPage();
            }
            else
            {
                NotifyQuickAccessShelfVisibilityChanged();
            }
        });
    }

    private void QuickAccessShelf_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(QuickAccessShelfViewModel.HasItems):
                NotifyQuickAccessShelfVisibilityChanged();
                break;
            case nameof(QuickAccessShelfViewModel.ItemCount):
                UpdateQuickAccessShelfCapacity();
                break;
            case nameof(QuickAccessShelfViewModel.HasOverflow):
            case nameof(QuickAccessShelfViewModel.VisibleItemCount):
                UpdateQuickAccessShelfOverflowButton();
                break;
        }
    }

    private void QuickAccessShelfVisibleItems_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_quickAccessShelfContextVisibilityCheckPending || _isDisposed)
        {
            return;
        }

        _quickAccessShelfContextVisibilityCheckPending = true;
        if (!_queue.TryEnqueue(
            () =>
            {
                _quickAccessShelfContextVisibilityCheckPending = false;
                if (_quickAccessShelfContextItem is QuickAccessShelfItem contextItem &&
                    (!QuickAccessShelf.VisibleItems.Any(item => ReferenceEquals(item, contextItem)) ||
                     !ReferenceEquals(_quickAccessShelfContextAnchor?.Tag, contextItem)))
                {
                    ReleaseQuickAccessShelfContext();
                }
            }))
        {
            _quickAccessShelfContextVisibilityCheckPending = false;
        }
    }

    private void NotifyQuickAccessShelfVisibilityChanged()
    {
        if (!_compactMode || !_quickAccessShelfEnabled ||
            ViewModel.CurrentPage?.IsRootPage != true || QuickAccessShelf.HasItems)
        {
            QuickAccessShelfEmptyTeachingTip.IsOpen = false;
        }

        if (!IsQuickAccessShelfVisible)
        {
            ReleaseQuickAccessShelfContext();
        }

        PropertyChanged?.Invoke(this, new(nameof(IsQuickAccessShelfVisible)));
    }

    private void HandleExpandCompactOnUiThread(bool expanded)
    {
        CancelCompactLayoutUpdate();
        var settings = App.Current.Services.GetRequiredService<ISettingsService>().Settings;
        var newExpanded = settings.CompactMode ? expanded : true;

        // Going from collapsed to expanded realizes the (previously collapsed) content
        // page for the first time, which fires its deferred Loaded event. Suppress the
        // resulting focus/select so we don't select-all the character the user just typed.
        if (!this.ExpandedMode && newExpanded)
        {
            _suppressSelectOnNextLoad = true;
        }

        this.ExpandedMode = newExpanded;
        var resetHeight = (!_compactMode || !newExpanded || _compactLayoutPage is not ContentPageViewModel) &&
            _contentHeight.Reset();
        if (resetHeight)
        {
            InvalidateMeasure();
        }

        PropertyChanged?.Invoke(this, new(nameof(ExpandedMode)));
        NotifyQuickAccessShelfVisibilityChanged();

        // Resize before XAML can lay out the newly hidden results at their
        // collapsed height. The host needs the previous height to animate from.
        CompactLayoutChanged?.Invoke(newExpanded, resetHeight);
    }

    /// <summary>
    /// Expands a collapsed compact palette on demand (via Down/Alt+Down/Tab) so the user can browse the
    /// top-level items. Returns <see langword="false"/> and does nothing unless compact mode is
    /// on and the palette is currently collapsed, letting the caller keep the key's normal
    /// meaning (list navigation / focus traversal) in every other case.
    /// </summary>
    private bool TryExpandCollapsedCompact()
    {
        // A browse key during the grace period keeps the home page expanded.
        if (ViewModel.CurrentPage?.IsRootPage == true)
        {
            CancelCompactLayoutUpdate();
        }

        if (!_compactMode || ExpandedMode)
        {
            return false;
        }

        HandleExpandCompactOnUiThread(true);
        return true;
    }

    /// <summary>
    /// Forces the shell into its compact (collapsed) layout and flushes layout so the host can
    /// read the resulting card height. Only has an effect when compact mode is enabled.
    /// </summary>
    public void EnsureCompactLayout()
    {
        var settings = App.Current.Services.GetRequiredService<ISettingsService>().Settings;
        if (!settings.CompactMode)
        {
            return;
        }

        this.ExpandedMode = false;
        CancelContentHeightUpdate();
        _contentHeight.Reset();
        PropertyChanged?.Invoke(this, new(nameof(ExpandedMode)));
        NotifyQuickAccessShelfVisibilityChanged();
        this.UpdateLayout();
    }

    /// <summary>
    /// Gets the vertical center of the collapsed search row in shell coordinates. The compact
    /// host uses this rather than the entire card height so enabling the shelf does not move the
    /// search box away from the user's configured screen position.
    /// </summary>
    public double GetCompactSearchRowCenterY()
    {
        TopBarSurface.UpdateLayout();
        return TopBarSurface.ActualHeight / 2.0;
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _debounceTimer.Stop();
        _detailsFade.Stop();
        _pageFade.Stop();
        CancelPendingContent();
        _contentWaitTimer.Tick -= ContentWaitTimer_Tick;
        CancelContentHeightUpdate();
        _contentHeightTimer.Tick -= ContentHeightTimer_Tick;
        _pageLoadingTimer.Stop();
        _pageLoadingTimer.Tick -= PageLoadingTimer_Tick;
        CancelCompactLayoutUpdate();
        _itemActions.Dispose();
        _externalCommandLinks.Dispose();
        _dialogHost.Dispose();
        DismissQuickAccessShelfFeedback();
        SearchBox.SearchTextChanging -= SearchBox_SearchTextChanging;
        if (_quickAccessShelfDragStarted)
        {
            CompleteQuickAccessShelfDrag();
        }

        WeakReferenceMessenger.Default.UnregisterAll(this);
        FocusManager.GotFocus -= FocusManager_GotFocus;
        FocusManager.LosingFocus -= FocusManager_LosingFocus;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        ViewModel.PageNavigationRequested -= ViewModel_PageNavigationRequested;
        ViewModel.GoHomeRequested -= ViewModel_GoHomeRequested;
        ViewModel.GoBackRequested -= ViewModel_GoBackRequested;
        if (_compactLayoutPage is not null)
        {
            _compactLayoutPage.PropertyChanged -= CompactLayoutPage_PropertyChanged;
            _compactLayoutPage = null;
        }

        SearchBox.BackRequested -= SearchBox_BackRequested;
        SearchBox.NavigationRequested -= SearchBox_NavigationRequested;
        FiltersDropDown.FocusSearchRequested -= FiltersDropDown_FocusSearchRequested;
        _pageInteractions.DetailsChanged -= PageInteractions_DetailsChanged;
        _pageInteractions.FocusSearchRequested -= PageInteractions_FocusSearchRequested;
        _pageInteractions.DragStateChanged -= PageInteractions_DragStateChanged;
        AttachInteractionTarget(null);
        _pageInteractions.Dispose();
        QuickAccessShelf.VisibleItems.CollectionChanged -= QuickAccessShelfVisibleItems_CollectionChanged;
        QuickAccessShelf.PropertyChanged -= QuickAccessShelf_PropertyChanged;
        QuickAccessShelf.RebuildCompleted -= QuickAccessShelf_RebuildCompleted;
        ReleaseQuickAccessShelfContext();
        QuickAccessShelf.Dispose();

        if (_hostWindow is not null)
        {
            _hostWindow.IsVisibleToUserChanged -= HostWindow_IsVisibleToUserChanged;
            _hostWindow = null;
        }

        _focusAfterLoadedCts?.Cancel();
        _focusAfterLoadedCts?.Dispose();
        _focusAfterLoadedCts = null;

        var dockWindowManager = _dockWindowManager;
        _dockWindowManager = null;
        dockWindowManager?.Dispose();

        GC.SuppressFinalize(this);
    }
}
