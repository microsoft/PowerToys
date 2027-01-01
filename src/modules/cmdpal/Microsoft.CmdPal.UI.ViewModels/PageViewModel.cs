// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CommandPalette.Extensions;

namespace Microsoft.CmdPal.UI.ViewModels;

public partial class PageViewModel : ExtensionObjectViewModel, IPageContext
{
    public event EventHandler<PageCommandBarContextChangedEventArgs>? CommandBarContextChanged;

    public event EventHandler<PageDetailsChangedEventArgs>? DetailsChanged;

    public event EventHandler<PageSearchSuggestionChangedEventArgs>? SearchSuggestionChanged;

    public event EventHandler? FocusSearchRequested;

    public event EventHandler<ParameterFocusRequestedEventArgs>? ParameterFocusRequested;

    private static readonly PropertyChangingEventArgs SearchTextBoxChangingEventArgs = new(nameof(SearchTextBox));
    private static readonly PropertyChangedEventArgs SearchTextBoxChangedEventArgs = new(nameof(SearchTextBox));
    private static readonly PropertyChangedEventArgs ShowSuggestionChangedEventArgs = new(nameof(ShowSuggestion));

    public TaskScheduler Scheduler { get; private set; }

    private readonly ExtensionObject<IPage> _pageModel;

    public bool IsLoading => ModelIsLoading || (!IsInitialized);

    public virtual bool HasContent => true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    public virtual partial bool IsInitialized { get; protected set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; protected set; } = string.Empty;

    /// <summary>
    /// Explicitly: is this page, the VM for the root page. This is used
    /// slightly differently than being "nested". When we open CmdPal as a
    /// transient window, we want that page to not have a back button, but that
    /// page is _not_ the root page.
    ///
    /// Later in ListViewModel, we will have logic that checks if it is the root
    /// page, and modify how selection is handled when the list changes.
    /// </summary>
    [ObservableProperty]
    public partial bool IsRootPage { get; set; } = true;

    /// <summary>
    /// This is used to determine whether to show the back button on this page.
    /// When a nested page is opened for the transient "dock flyout" window,
    /// then we don't want to show the back button.
    /// </summary>
    [ObservableProperty]
    public partial bool HasBackButton { get; set; } = true;

    private string _searchTextBox = string.Empty;

    // This is set from the SearchBar.
    public string SearchTextBox
    {
        get => _searchTextBox;
        set
        {
            if (StringComparer.Ordinal.Equals(_searchTextBox, value))
            {
                return;
            }

            OnPropertyChanging(SearchTextBoxChangingEventArgs);
            _searchTextBox = value;
            OnSearchTextBoxUpdated(value);
            OnPropertyChanged(SearchTextBoxChangedEventArgs);
            OnPropertyChanged(ShowSuggestionChangedEventArgs);
        }
    }

    [ObservableProperty]
    public virtual partial string PlaceholderText { get; private set; } = "Type here to search...";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSuggestion))]
    public virtual partial string TextToSuggest { get; protected set; } = string.Empty;

    public bool ShowSuggestion => !string.IsNullOrEmpty(TextToSuggest) && TextToSuggest != SearchTextBox;

    [ObservableProperty]
    public partial AppExtensionHost ExtensionHost { get; private set; }

    public bool HasStatusMessage => MostRecentStatusMessage is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    public partial StatusMessageViewModel? MostRecentStatusMessage { get; private set; } = null;

    public ObservableCollection<StatusMessageViewModel> StatusMessages => ExtensionHost.StatusMessages;

    // These are properties that are "observable" from the extension object
    // itself, in the sense that they get raised by PropChanged events from the
    // extension. However, we don't want to actually make them
    // [ObservableProperty]s, because PropChanged comes in off the UI thread,
    // and ObservableProperty is not smart enough to raise the PropertyChanged
    // on the UI thread.
    public string Name { get; protected set; } = string.Empty;

    public string Title { get => string.IsNullOrEmpty(field) ? Name : field; protected set; } = string.Empty;

    public string Id { get; protected set; } = string.Empty;

    // This property maps to `IPage.IsLoading`, but we want to expose our own
    // `IsLoading` property as a combo of this value and `IsInitialized`
    public bool ModelIsLoading { get; protected set; } = true;

    public bool HasSearchBox { get; protected set; } = true;

    public bool HasFilters { get; protected set; }

    public IconInfoViewModel Icon { get; protected set; }

    public ICommandProviderContext ProviderContext { get; protected set; }

    public DockCommandRoute? DockRoute { get; internal set; }

    private IDisposable? _fallbackSnapshotLease;

    public PageViewModel(IPage? model, TaskScheduler scheduler, AppExtensionHost extensionHost, ICommandProviderContext providerContext)
        : base(scheduler)
    {
        InitializeSelfAsPageContext();
        _pageModel = new(model);
        Scheduler = scheduler;
        ExtensionHost = extensionHost;
        ProviderContext = providerContext;
        Icon = new(null);

        ExtensionHost.StatusMessages.CollectionChanged += StatusMessages_CollectionChanged;
        UpdateHasStatusMessage();
    }

    internal void AttachFallbackContext(FallbackQueryContext? fallbackContext, IDisposable? snapshotLease)
    {
        InheritFallbackContext(fallbackContext);
        _fallbackSnapshotLease = snapshotLease;
    }

    private void StatusMessages_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => UpdateHasStatusMessage();

    private void UpdateHasStatusMessage()
    {
        if (ExtensionHost.StatusMessages.Count > 0)
        {
            var last = ExtensionHost.StatusMessages.Last();
            MostRecentStatusMessage = last;
        }
        else
        {
            MostRecentStatusMessage = null;
        }
    }

    //// Run on background thread from ListPage.xaml.cs
    [RelayCommand]
    internal Task<bool> InitializeAsync()
    {
        using var operation = TryBeginPageOperation();
        if (operation is null)
        {
            return Task.FromResult(false);
        }

        // TODO: We may want a SemaphoreSlim lock here.

        // TODO: We may want to investigate using some sort of AsyncEnumerable or populating these as they come into the UI layer
        //       Though we have to think about threading here and circling back to the UI thread with a TaskScheduler.
        try
        {
            InitializeProperties();
        }
        catch (Exception ex)
        {
            ShowException(ex, _pageModel?.Unsafe?.Name);
            return Task.FromResult(false);
        }

        // Probe on the worker, after page-specific subscriptions are in place.
        var presentation = CreatePresentation();

        // Notify we're done back on the UI Thread.
        DoOnUiThread(
            () =>
            {
                if (IsDiscarded)
                {
                    return;
                }

                IsInitialized = true;
                AttachPresentation(presentation);

                // TODO: Do we want an event/signal here that the Page Views can listen to? (i.e. ListPage setting the selected index to 0, however, in async world the user may have already started navigating around page...)
            });
        return Task.FromResult(true);
    }

    internal virtual PagePresentation? CreatePresentation()
    {
        return PagePresentation.TryCreate(_pageModel.Unsafe);
    }

    public override void InitializeProperties()
    {
        using var operation = TryBeginPageOperation();
        if (operation is null)
        {
            return;
        }

        var page = _pageModel.Unsafe;
        if (page is null)
        {
            return; // throw?
        }

        Id = page.Id;
        Name = page.Name;
        ModelIsLoading = page.IsLoading;
        Title = page.Title;
        Icon = new(page.Icon);
        Icon.InitializeProperties();

        HasSearchBox = (page is IListPage) || (page is IParametersPage);

        // Let the UI know about our initial properties too.
        UpdateProperty(nameof(Name));
        UpdateProperty(nameof(Title));
        UpdateProperty(nameof(ModelIsLoading));
        UpdateProperty(nameof(IsLoading));
        UpdateProperty(nameof(Icon));
        UpdateProperty(nameof(HasSearchBox));

        page.PropChanged += Model_PropChanged;
    }

    private void Model_PropChanged(object sender, IPropChangedEventArgs args)
    {
        using var operation = TryBeginPageOperation();
        if (operation is null)
        {
            return;
        }

        try
        {
            var propName = args.PropertyName;
            FetchProperty(propName);
        }
        catch (Exception ex)
        {
            ShowException(ex, _pageModel?.Unsafe?.Name);
        }
    }

    /// <summary>Sets initial search text through the UI-thread notification path.</summary>
    protected void SetInitialSearchTextBox(string value)
    {
        if (StringComparer.Ordinal.Equals(_searchTextBox, value))
        {
            return;
        }

        _searchTextBox = value;
        UpdateProperty(nameof(SearchTextBox), nameof(ShowSuggestion));
    }

    protected virtual void OnSearchTextBoxUpdated(string searchTextBox)
    {
        // The base page has no notion of data, so we do nothing here...
        // subclasses should override.
    }

    protected internal void SetCommandBarContext(ICommandBarContext? context) =>
        CommandBarContextChanged?.Invoke(this, new(context));

    protected internal void SetDetails(DetailsViewModel? details) =>
        DetailsChanged?.Invoke(this, new(details));

    protected internal void SetSearchSuggestion(string suggestion) =>
        SearchSuggestionChanged?.Invoke(this, new(suggestion));

    protected internal void RequestSearchFocus() =>
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);

    protected internal void RequestParameterFocus(ParameterValueRunViewModel parameter) =>
        ParameterFocusRequested?.Invoke(this, new(parameter));

    internal virtual bool OwnsCommandSource(PageViewModel source) => ReferenceEquals(this, source);

    protected virtual void FetchProperty(string propertyName)
    {
        var model = this._pageModel.Unsafe;
        if (model is null)
        {
            return; // throw?
        }

        var updateProperty = true;
        switch (propertyName)
        {
            case nameof(Name):
                this.Name = model.Name ?? string.Empty;
                UpdateProperty(nameof(Title));
                break;
            case nameof(Title):
                this.Title = model.Title ?? string.Empty;
                break;
            case nameof(IsLoading):
                this.ModelIsLoading = model.IsLoading;
                UpdateProperty(nameof(ModelIsLoading));
                break;
            case nameof(Icon):
                var incomingIcon = model.Icon;

                this.Icon = new(incomingIcon);
                this.Icon.InitializeProperties();
                break;
            default:
                updateProperty = false;
                break;
        }

        // GH #38829: If we always UpdateProperty here, then there's a possible
        // race condition, where we raise the PropertyChanged(SearchText)
        // before the subclass actually retrieves the new SearchText from the
        // model. In that race situation, if the UI thread handles the
        // PropertyChanged before ListViewModel fetches the SearchText, it'll
        // think that the old search text is the _new_ value.
        if (updateProperty)
        {
            UpdateProperty(propertyName);
        }
    }

    public new void ShowException(Exception ex, string? extensionHint = null)
    {
        // Set the extensionHint to the Page Title (if we have one, and one not provided).
        // extensionHint ??= _pageModel?.Unsafe?.Title;
        extensionHint ??= ExtensionHost.GetExtensionDisplayName() ?? Title;
        ShowErrorMessage(DiagnosticsHelper.BuildExceptionMessage(ex, extensionHint));
    }

    protected void ShowErrorMessage(string message)
    {
        DoOnUiThread(
            () =>
            {
                if (!IsDiscarded)
                {
                    ErrorMessage += message;
                }
            });
    }

    public override string ToString() => $"{Title} ViewModel";

    protected override void UnsafeCleanup()
    {
        SetPresented(false);
        base.UnsafeCleanup();

        ExtensionHost.StatusMessages.CollectionChanged -= StatusMessages_CollectionChanged;
        Interlocked.Exchange(ref _fallbackSnapshotLease, null)?.Dispose();

        var model = _pageModel.Unsafe;
        if (model is not null)
        {
            model.PropChanged -= Model_PropChanged;
        }
    }
}

public interface IPageContext
{
    void ShowException(Exception ex, string? extensionHint = null);

    TaskScheduler Scheduler { get; }

    ICommandProviderContext ProviderContext { get; }
}

public interface IPageViewModelFactoryService
{
    /// <summary>
    /// Creates a new instance of the page view model for the given page type.
    /// </summary>
    /// <param name="page">The page for which to create the view model.</param>
    /// <param name="nested">Indicates whether the page is not the top-level page.</param>
    /// <param name="host">The command palette host that will host the page (for status messages)</param>
    /// <returns>A new instance of the page view model.</returns>
    PageViewModel? TryCreatePageViewModel(
        IPage page,
        bool nested,
        AppExtensionHost host,
        ICommandProviderContext providerContext,
        FallbackQueryContext? fallbackContext = null);
}
