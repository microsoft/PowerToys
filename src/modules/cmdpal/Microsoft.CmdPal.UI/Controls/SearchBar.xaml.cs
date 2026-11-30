// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using Microsoft.CmdPal.Common;
using Microsoft.CmdPal.Common.Messages;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.Messages;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Commands;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.Views;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using VirtualKey = Windows.System.VirtualKey;

namespace Microsoft.CmdPal.UI.Controls;

public sealed partial class SearchBar : UserControl, INotifyPropertyChanged, ICurrentPageAware
{
    private readonly DispatcherQueue _queue = DispatcherQueue.GetForCurrentThread();

    /// <summary>
    /// Gets the <see cref="DispatcherQueueTimer"/> that we create to track keyboard input and throttle/debounce before we make queries.
    /// </summary>
    private readonly DispatcherQueueTimer _debounceTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly AppBarSeparator _menuSeparator = new();
    private bool _isBackspaceHeld;

    // Inline text suggestions
    // In 0.4-0.5 we would replace the text of the search box with the TextToSuggest
    // This was really cool for navigating paths in run and pretty much nowhere else.
    // We'll have to try another approach, but for now, the code is still testable.
    // You can test this by setting the CMDPAL_ENABLE_SUGGESTION_SELECTION env var to 1
    private bool _inSuggestion;

    private bool InSuggestion => _inSuggestion && IsTextToSuggestEnabled;

    private string? _lastText;

    private string? _deletedSuggestion;

    // 0.6+ suggestions
    private string? _textToSuggest;

    private bool _tokenSearchEnabled;
    private int _pageVersion;

    private IReadOnlyList<ICommandBarElement> _additionalContextMenuItems = [];

    private SettingsModel Settings => App.Current.Services.GetRequiredService<ISettingsService>().Settings;

    public PageViewModel? CurrentPageViewModel
    {
        get => (PageViewModel?)GetValue(CurrentPageViewModelProperty);
        set => SetValue(CurrentPageViewModelProperty, value);
    }

    // Using a DependencyProperty as the backing store for CurrentPageViewModel.  This enables animation, styling, binding, etc...
    public static readonly DependencyProperty CurrentPageViewModelProperty =
        DependencyProperty.Register(nameof(CurrentPageViewModel), typeof(PageViewModel), typeof(SearchBar), new PropertyMetadata(null, OnCurrentPageViewModelChanged));

    // Called on each opening so the host can build commands from its current state.
    public Func<IReadOnlyList<ICommandBarElement>>? AdditionalContextMenuItemsFactory { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? ActiveFocusTargetChanged;

    public event EventHandler<SearchBarBackRequestedEventArgs>? BackRequested;

    public event EventHandler<SearchBarNavigationRequestedEventArgs>? NavigationRequested;

    public event EventHandler? SearchTextChanging;

    private static void OnCurrentPageViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        //// TODO: If the Debounce timer hasn't fired, we may want to store the current Filter in the OldValue/prior VM, but we don't want that to go actually do work...
        var @this = (SearchBar)d;

        if (@this is not null)
        {
            @this._pageVersion++;
            @this._tokenSearchEnabled = false;
            if (e.OldValue is PageViewModel old)
            {
                old.PropertyChanged -= @this.Page_PropertyChanged;
                old.SearchSuggestionChanged -= @this.Page_SearchSuggestionChanged;
                old.ParameterFocusRequested -= @this.Page_ParameterFocusRequested;
                old.FocusSearchRequested -= @this.Page_FocusSearchRequested;
            }
        }

        if (@this is not null
            && e.NewValue is PageViewModel page)
        {
            // TODO: In some cases we probably want commands to clear a filter
            // somewhere in the process, so we need to figure out when that is.
            @this.FilterBox.Text = page.SearchTextBox;
            @this.FilterBox.Select(@this.FilterBox.Text.Length, 0);

            page.PropertyChanged += @this.Page_PropertyChanged;
            page.SearchSuggestionChanged += @this.Page_SearchSuggestionChanged;
            page.ParameterFocusRequested += @this.Page_ParameterFocusRequested;
            page.FocusSearchRequested += @this.Page_FocusSearchRequested;

            if (page is ListViewModel listViewModel)
            {
                @this._tokenSearchEnabled = listViewModel.IsTokenSearch;
            }

            @this.ApplySuggestion(page, page.TextToSuggest, @this._pageVersion);
        }

        @this?.PropertyChanged?.Invoke(@this, new(nameof(PageType)));
        @this?.PropertyChanged?.Invoke(@this, new(nameof(Parameters)));

        // Let the shell decide if it's safe to restore focus after the
        // SwitchPresenter swaps to a different top-bar input.
        @this?.ActiveFocusTargetChanged?.Invoke(@this, EventArgs.Empty);
    }

    public string PageType => CurrentPageViewModel switch
    {
        ListViewModel => "List",
        ContentPageViewModel => "Content",
        ParametersPageViewModel => "Parameters",
        _ => string.Empty,
    };

    public ObservableCollection<ParameterRunViewModel> Parameters { get; } = new();

    public bool MultilineSearchInput
    {
        get => FilterBox.TextWrapping == TextWrapping.Wrap;
        set
        {
            FilterBox.TextWrapping = value ? TextWrapping.Wrap : TextWrapping.NoWrap;
            ScrollViewer.SetHorizontalScrollMode(FilterBox, value ? ScrollMode.Disabled : ScrollMode.Auto);
        }
    }

    public SearchBar()
    {
        this.InitializeComponent();
    }

    public void ClearSearch()
    {
        // TODO GH #239 switch back when using the new MD text block
        // _ = _queue.EnqueueAsync(() =>
        _queue.TryEnqueue(new(() =>
        {
            this.FilterBox.Text = string.Empty;

            if (CurrentPageViewModel is not null)
            {
                CurrentPageViewModel.SearchTextBox = string.Empty;
            }
        }));
    }

    public void SelectSearch()
    {
        // TODO GH #239 switch back when using the new MD text block
        // _ = _queue.EnqueueAsync(() =>
        _queue.TryEnqueue(new(() =>
        {
            this.FilterBox.SelectAll();
        }));
    }

    private void ClearSearchButton_Click(object sender, RoutedEventArgs e)
    {
        ClearSearch();
        FilterBox.Focus(FocusState.Programmatic);
    }

    private void FilterBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        if (KeyModifiers.GetCurrent().Ctrl && e.Key == VirtualKey.I)
        {
            // Today you learned that Ctrl+I in a TextBox will insert a tab
            // We don't want that, so we'll suppress it, this way it can be used for other purposes
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape)
        {
            switch (Settings.EscapeKeyBehaviorSetting)
            {
                case EscapeKeyBehavior.AlwaysGoBack:
                    RequestBack();
                    break;

                case EscapeKeyBehavior.AlwaysDismiss:
                    BackRequested?.Invoke(this, new(SearchBarBackRequestKind.Dismiss));
                    break;

                case EscapeKeyBehavior.AlwaysHide:
                    BackRequested?.Invoke(this, new(SearchBarBackRequestKind.Hide));
                    break;

                case EscapeKeyBehavior.ClearSearchFirstThenGoBack:
                default:
                    if (string.IsNullOrEmpty(FilterBox.Text))
                    {
                        RequestBack();
                    }
                    else
                    {
                        // Clear the search box
                        FilterBox.Text = string.Empty;
                    }

                    break;
            }

            e.Handled = true;
        }
    }

    private void FilterBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        if (e.Key == VirtualKey.Back)
        {
            if (string.IsNullOrEmpty(FilterBox.Text))
            {
                if (!_isBackspaceHeld)
                {
                    // Navigate back on single backspace when empty
                    RequestBack(fromBackspace: true);
                }

                e.Handled = true;
            }
            else
            {
                // Mark backspace as held to handle continuous deletion
                _isBackspaceHeld = true;

                // Try to handle token deletion
                if (_tokenSearchEnabled &&
                    FilterBox.SelectionLength == 0)
                {
                    // Tokens are delimited by zero-width space characters
                    // (ZWSP, U+200B).
                    //
                    // What we're gonna do here is check if the character we're
                    // about to backspace is the _second_ ZWSP in a pair
                    var lastCaretPosition = FilterBox.SelectionStart;
                    var text = FilterBox.Text;

                    // Look at the character before the caret. Is it a zwsp?
                    if (lastCaretPosition > 0 &&
                        text[lastCaretPosition - 1] == '\u200B')
                    {
                        // make sure that this is a pair. So, we'd need to see an odd number of zwsp's before this one.
                        var zwspCount = 0;
                        var previousZwspIndex = -1;
                        for (var i = 0; i < lastCaretPosition - 1; i++)
                        {
                            if (text[i] == '\u200B')
                            {
                                zwspCount++;
                                previousZwspIndex = i;
                            }
                        }

                        if (zwspCount % 2 == 1 && previousZwspIndex != -1)
                        {
                            // We have a pair! Select the whole token for deletion
                            FilterBox.Select(previousZwspIndex, lastCaretPosition - previousZwspIndex);
                            e.Handled = true;
                        }
                    }
                }
            }
        }
        else if (e.Key == VirtualKey.Right)
        {
            // Only unmodified Right accepts suggestions.
            if (!KeyModifiers.GetCurrent().None)
            {
                return;
            }

            // Check if the "replace search text with suggestion" feature from 0.4-0.5 is enabled.
            // If it isn't, then only use the suggestion when the caret is at the end of the input.
            if (!IsTextToSuggestEnabled)
            {
                if (!string.IsNullOrEmpty(_textToSuggest) &&
                    FilterBox.SelectionStart == FilterBox.Text.Length)
                {
                    FilterBox.Text = _textToSuggest;
                    FilterBox.Select(_textToSuggest.Length, 0);
                    e.Handled = true;
                    return;
                }
            }

            // Here, we're using the "replace search text with suggestion" feature.
            if (InSuggestion)
            {
                _inSuggestion = false;
                _lastText = null;
                DoFilterBoxUpdate();
            }
        }

        if (!e.Handled && TryHandleListNavigation(e.Key))
        {
            e.Handled = true;
        }

        if (InSuggestion)
        {
            if (
                 e.Key == VirtualKey.Back ||
                 e.Key == VirtualKey.Delete
                 )
            {
                _deletedSuggestion = FilterBox.Text;

                FilterBox.Text = _lastText ?? string.Empty;
                FilterBox.Select(FilterBox.Text.Length, 0);

                // Logger.LogInfo("deleting suggestion");
                _inSuggestion = false;
                _lastText = null;

                e.Handled = true;
                return;
            }

            var ignoreLeave =

                e.Key == VirtualKey.Up ||
                e.Key == VirtualKey.Down ||
                e.Key == VirtualKey.Left ||
                e.Key == VirtualKey.Right ||

                e.Key == VirtualKey.RightMenu ||
                e.Key == VirtualKey.LeftMenu ||
                e.Key == VirtualKey.Menu ||
                e.Key == VirtualKey.Shift ||
                e.Key == VirtualKey.RightShift ||
                e.Key == VirtualKey.LeftShift ||
                e.Key == VirtualKey.RightControl ||
                e.Key == VirtualKey.LeftControl ||
                e.Key == VirtualKey.Control;
            if (ignoreLeave)
            {
                return;
            }

            // Logger.LogInfo("leaving suggestion");
            _inSuggestion = false;
            _lastText = null;
        }
    }

    private bool TryHandleListNavigation(VirtualKey key)
    {
        var listViewModel = CurrentPageViewModel switch
        {
            ListViewModel listPage => listPage,
            ParametersPageViewModel parametersPage => parametersPage.ActiveListViewModel,
            _ => null,
        };

        switch (key)
        {
            case VirtualKey.Up when IsNoneModifierDown():
                RequestNavigation(SearchBarNavigationDirection.Previous);
                return true;

            case VirtualKey.Down when IsNoneModifierDown():
                RequestNavigation(SearchBarNavigationDirection.Next);
                return true;

            case VirtualKey.Left when listViewModel is { IsGridView: true } && IsNoneModifierDown():
                RequestNavigation(SearchBarNavigationDirection.Left);
                return true;

            case VirtualKey.Right when listViewModel is { IsGridView: true } && IsNoneModifierDown():
                RequestNavigation(SearchBarNavigationDirection.Right);
                return true;

            case VirtualKey.PageUp when IsNoneModifierDown():
                RequestNavigation(SearchBarNavigationDirection.PageUp);
                return true;

            case VirtualKey.PageDown when IsNoneModifierDown():
                RequestNavigation(SearchBarNavigationDirection.PageDown);
                return true;

            default:
                return false;
        }

        static bool IsNoneModifierDown() => KeyModifiers.GetCurrent().None;
    }

    // TextCommandBarFlyout rebuilds its commands on every open, so re-append ours each time.
    private void FilterBoxContextFlyout_Opening(object sender, object e)
    {
        if (sender is not TextCommandBarFlyout flyout)
        {
            return;
        }

        // Remove the previous host items first in case the flyout retained them.
        _ = flyout.SecondaryCommands.Remove(_menuSeparator);
        foreach (var item in _additionalContextMenuItems)
        {
            _ = flyout.SecondaryCommands.Remove(item);
        }

        _additionalContextMenuItems = AdditionalContextMenuItemsFactory?.Invoke() ?? [];
        if (_additionalContextMenuItems.Count == 0)
        {
            return;
        }

        if (flyout.SecondaryCommands.Count > 0)
        {
            flyout.SecondaryCommands.Add(_menuSeparator);
        }

        foreach (var item in _additionalContextMenuItems)
        {
            flyout.SecondaryCommands.Add(item);
        }
    }

    private void FilterBox_PreviewKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Back)
        {
            // Reset the backspace state on key release
            _isBackspaceHeld = false;
        }
    }

    private void FilterBox_TextChanging(TextBox sender, TextBoxTextChangingEventArgs args)
    {
        SearchTextChanging?.Invoke(this, EventArgs.Empty);
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // Logger.LogInfo($"FilterBox_TextChanged: {FilterBox.Text}");
        if (InSuggestion)
        {
            // Logger.LogInfo($"-- skipping, in suggestion --");
            return;
        }

        // TODO: We could encapsulate this in a Behavior if we wanted to bind to the Filter property.
        var hasCustomDebounce = (CurrentPageViewModel as ListViewModel)?.HasCustomDebounceLogic == true;
        if (hasCustomDebounce)
        {
            // Good, the page handles debouncing on its own
            DoFilterBoxUpdate();
        }
        else
        {
            _debounceTimer.Debounce(
                DoFilterBoxUpdate,
                //// Couldn't find a good recommendation/resource for value here. PT uses 50ms as default, so that is a reasonable default
                //// This seems like a useful testing site for typing times: https://keyboardtester.info/keyboard-latency-test/
                //// i.e. if another keyboard press comes in within 50ms of the last, we'll wait before we fire off the request
                interval: TimeSpan.FromMilliseconds(50),
                //// If we're not already waiting, and this is blanking out or the first character type, we'll start filtering immediately
                //// instead to appear more responsive and either clear the filter to get back home faster or at least chop to the first starting letter.
                immediate: FilterBox.Text.Length <= 1);
        }
    }

    private void DoFilterBoxUpdate()
    {
        if (InSuggestion)
        {
            // Logger.LogInfo($"--- skipping ---");
            return;
        }

        // Actually plumb Filtering to the view model
        if (CurrentPageViewModel is not null)
        {
            CurrentPageViewModel.SearchTextBox = FilterBox.Text;

            // Telemetry: Track search query count for session metrics (only non-empty queries)
            if (!string.IsNullOrWhiteSpace(FilterBox.Text))
            {
                WeakReferenceMessenger.Default.Send<SearchQueryMessage>(new());
            }
        }
    }

    // Used to handle the case when a ListPage's `SearchText` may have changed
    private void Page_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        var property = e.PropertyName;

        if (CurrentPageViewModel is ListViewModel list)
        {
            if (property == nameof(ListViewModel.SearchText))
            {
                // Only if the text actually changed...
                // (sometimes this triggers on a round-trip of the SearchText)
                if (FilterBox.Text != list.SearchText)
                {
                    // ... Update our displayed text, and...
                    FilterBox.Text = list.SearchText;

                    // ... Move the cursor to the end of the input
                    FilterBox.Select(FilterBox.Text.Length, 0);
                }
            }
            else if (property == nameof(ListViewModel.InitialSearchText))
            {
                // GH #38712:
                // The ListPage will notify us of the `InitialSearchText` when
                // we first load the view model. We can use that as an
                // opportunity to immediately select the search text. That lets
                // the user start typing a new search without manually
                // selecting the old one.
                SelectSearch();
            }
        }
        else if (CurrentPageViewModel is ParametersPageViewModel parametersPage)
        {
            if (property == nameof(ParametersPageViewModel.Items))
            {
                CoreLogger.LogDebug($"handling parameter items changed, {parametersPage.Items.Count} parameters");
                this.DispatcherQueue.TryEnqueue(UpdateParameters);
            }
        }
    }

    private void UpdateParameters()
    {
        var newParams = GetParameters();
        ListHelpers.InPlaceUpdateList(Parameters, newParams);
    }

    private List<ParameterRunViewModel> GetParameters()
    {
        var res = CurrentPageViewModel is ParametersPageViewModel page ? page.Items : null;
        CoreLogger.LogDebug($"retrieving parameters, {res?.Count ?? 0} parameters");
        return res ?? new();
    }

    public void HandleGoHome()
    {
        if (!Settings.KeepPreviousQuery)
        {
            ClearSearch();
        }
    }

    /// <summary>
    /// Moves focus to the inner search text box using <see cref="FocusState.Keyboard"/>, which
    /// (unlike a programmatic <c>Focus</c> on the control) lets the screen reader announce the
    /// box and its placeholder. Used for summon and post-navigation focus alike so both paths
    /// are announced consistently.
    /// </summary>
    /// <param name="onFocused">Called after the queued focus succeeds.</param>
    internal void FocusActiveControl(Action? onFocused = null)
    {
        this.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (FindHost()?.CanFocusSearchBar == true &&
                FocusManager.FindFirstFocusableElement(this) is DependencyObject focusable)
            {
                var operation = FocusManager.TryFocusAsync(focusable, FocusState.Keyboard);
                operation.Wait();
                if (operation.GetResults().Succeeded)
                {
                    onFocused?.Invoke();
                }
            }
        });
    }

    private ISearchBarHost? FindHost()
    {
        var current = VisualTreeHelper.GetParent(this);
        while (current is not null)
        {
            if (current is ISearchBarHost host)
            {
                return host;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private void Page_SearchSuggestionChanged(object? sender, PageSearchSuggestionChangedEventArgs e)
    {
        if (sender is PageViewModel page && ReferenceEquals(page, CurrentPageViewModel))
        {
            ApplySuggestion(page, e.Suggestion, _pageVersion);
        }
    }

    private void ApplySuggestion(PageViewModel source, string suggestion, int pageVersion)
    {
        if (pageVersion != _pageVersion || !ReferenceEquals(source, CurrentPageViewModel))
        {
            return;
        }

        if (!IsTextToSuggestEnabled)
        {
            _textToSuggest = suggestion;
            return;
        }

        _queue.TryEnqueue(new(() =>
        {
            if (pageVersion != _pageVersion || !ReferenceEquals(source, CurrentPageViewModel))
            {
                return;
            }

            var clearSuggestion = string.IsNullOrEmpty(suggestion);

            if (clearSuggestion && _inSuggestion)
            {
                // Logger.LogInfo($"Cleared suggestion \"{_lastText}\" to {suggestion}");
                _inSuggestion = false;
                FilterBox.Text = _lastText ?? string.Empty;
                _lastText = null;
                return;
            }

            if (clearSuggestion)
            {
                _deletedSuggestion = null;
                return;
            }

            if (suggestion == _deletedSuggestion)
            {
                return;
            }
            else
            {
                _deletedSuggestion = null;
            }

            var currentText = _lastText ?? FilterBox.Text;

            _lastText = currentText;

            // if (_inSuggestion)
            // {
            //     Logger.LogInfo($"Suggestion from \"{_lastText}\" to {suggestion}");
            // }
            // else
            // {
            //     Logger.LogInfo($"Entering suggestion from \"{_lastText}\" to {suggestion}");
            // }
            _inSuggestion = true;

            var matchedChars = 0;
            var suggestionStartsWithQuote = suggestion.Length > 0 && suggestion[0] == '"';
            var currentStartsWithQuote = currentText.Length > 0 && currentText[0] == '"';
            var skipCheckingFirst = suggestionStartsWithQuote && !currentStartsWithQuote;
            for (int i = skipCheckingFirst ? 1 : 0, j = 0;
                 i < suggestion.Length && j < currentText.Length;
                 i++, j++)
            {
                if (string.Equals(
                    suggestion[i].ToString(),
                    currentText[j].ToString(),
                    StringComparison.OrdinalIgnoreCase))
                {
                    matchedChars++;
                }
                else
                {
                    break;
                }
            }

            var first = skipCheckingFirst ? "\"" : string.Empty;
            var second = currentText.AsSpan(0, matchedChars);
            var third = suggestion.AsSpan(matchedChars + (skipCheckingFirst ? 1 : 0));

            var newText = string.Concat(
                first,
                second,
                third);

            FilterBox.Text = newText;

            var wrappedInQuotes = suggestionStartsWithQuote && suggestion.Last() == '"';
            if (wrappedInQuotes)
            {
                FilterBox.Select(
                    (skipCheckingFirst ? 1 : 0) + matchedChars,
                    Math.Max(0, suggestion.Length - matchedChars - 1 + (skipCheckingFirst ? -1 : 0)));
            }
            else
            {
                FilterBox.Select(matchedChars, suggestion.Length - matchedChars);
            }
        }));
    }

    private static bool IsTextToSuggestEnabled => _textToSuggestEnabled.Value;

    private static Lazy<bool> _textToSuggestEnabled = new(() => QueryTextToSuggestEnabled());

    private static bool QueryTextToSuggestEnabled()
    {
        var env = System.Environment.GetEnvironmentVariable("CMDPAL_ENABLE_SUGGESTION_SELECTION");
        return !string.IsNullOrEmpty(env) &&
           (env == "1" || env.Equals("true", System.StringComparison.OrdinalIgnoreCase));
    }

    private void StringParameter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox textBox && textBox.DataContext is StringParameterRunViewModel stringParam)
        {
            stringParam.SetTextFromUi(textBox.Text);
        }
    }

    private void StringParameter_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (sender is not TextBox textBox ||
            textBox.DataContext is not StringParameterRunViewModel stringParam ||
            CurrentPageViewModel is not ParametersPageViewModel parametersPage)
        {
            return;
        }

        switch (StringParameterEnterRouting.GetAction(e.Key, textBox.AcceptsReturn, parametersPage.ShowCommand))
        {
            case StringParameterEnterAction.Submit:
                parametersPage.TrySubmit();
                e.Handled = true;
                break;
            case StringParameterEnterAction.FocusNext:
                parametersPage.FocusNextParameter(stringParam);
                e.Handled = true;
                break;
        }
    }

    private void ListParameter_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox textBox &&
            textBox.DataContext is CommandParameterRunViewModel listParam &&
            CurrentPageViewModel is ParametersPageViewModel parametersPage)
        {
            parametersPage.SetActiveListParameter(listParam);
        }
    }

    private void ListParameter_LostFocus(object sender, RoutedEventArgs e)
    {
        // Don't clear the active list while editing — the user may have clicked
        // a list item in the ParametersPage, which steals focus from the textbox.
        // The active list will be cleared when the extension updates the value
        // (via ItemPropertyChanged) or when the user presses Escape.
        if (sender is TextBox { DataContext: CommandParameterRunViewModel { IsEditing: true } })
        {
            return;
        }

        if (CurrentPageViewModel is ParametersPageViewModel parametersPage)
        {
            parametersPage.SetActiveListParameter(null);
        }
    }

    private void ListParameter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox textBox &&
            textBox.DataContext is CommandParameterRunViewModel listParam)
        {
            listParam.SearchBoxText = textBox.Text;
        }
    }

    private void ListParameter_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled ||
            sender is not TextBox textBox ||
            CurrentPageViewModel is not ParametersPageViewModel parametersPage)
        {
            return;
        }

        if (e.Key == VirtualKey.Escape)
        {
            // If the param already has a value (user was re-picking), cancel
            // editing and switch back to the button.
            if (textBox.DataContext is CommandParameterRunViewModel listParam &&
                !listParam.NeedsValue)
            {
                listParam.CancelEditing();
                parametersPage.SetActiveListParameter(null);
                e.Handled = true;
            }
        }
        else if (e.Key == VirtualKey.Tab)
        {
            // Tab away from a list parameter: dismiss the list panel so it
            // doesn't linger when the user keyboard-navigates to a different
            // control. Don't mark e.Handled — let the default Tab behavior
            // move focus to the next/previous control.
            if (textBox.DataContext is CommandParameterRunViewModel listParam)
            {
                if (!listParam.NeedsValue)
                {
                    listParam.CancelEditing();
                }

                parametersPage.SetActiveListParameter(null);
            }
        }
        else if (TryHandleListNavigation(e.Key))
        {
            e.Handled = true;
        }
    }

    private void ListParameterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button &&
            button.DataContext is CommandParameterRunViewModel listParam &&
            CurrentPageViewModel is ParametersPageViewModel parametersPage)
        {
            // Enter editing mode — switch from button to textbox and show the list.
            // The TextBox's Loaded handler will focus it once it materializes.
            listParam.BeginEditing();
            parametersPage.SetActiveListParameter(listParam);
        }
    }

    private void ListParameter_Loaded(object sender, RoutedEventArgs e)
    {
        // When the SwitchPresenter swaps in the TextBox (either on first
        // show or re-entering editing mode), focus it directly.
        if (sender is TextBox textBox &&
            textBox.DataContext is CommandParameterRunViewModel { IsEditing: true })
        {
            textBox.Focus(FocusState.Keyboard);
        }
    }

    private void FocusParameter(ParameterRunViewModel? parameter)
    {
        if (parameter != null)
        {
            var container = ParametersBar.ContainerFromItem(parameter);
            if (container is FrameworkElement element)
            {
                element.Focus(FocusState.Keyboard);
            }
        }
    }

    private void Page_ParameterFocusRequested(object? sender, ParameterFocusRequestedEventArgs e)
    {
        if (ReferenceEquals(sender, CurrentPageViewModel))
        {
            FocusParameter(e.Parameter);
        }
    }

    private void Page_FocusSearchRequested(object? sender, EventArgs e)
    {
        if (ReferenceEquals(sender, CurrentPageViewModel))
        {
            FocusActiveControl();
        }
    }

    private void RequestBack(bool fromBackspace = false)
    {
        BackRequested?.Invoke(this, new(SearchBarBackRequestKind.GoBack, fromBackspace));
    }

    private void RequestNavigation(SearchBarNavigationDirection direction)
    {
        NavigationRequested?.Invoke(this, new(direction));
    }
}
