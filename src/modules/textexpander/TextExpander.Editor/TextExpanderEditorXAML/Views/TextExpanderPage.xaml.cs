// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Principal;
using System.Threading.Tasks;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Microsoft.PowerToys.TextExpander.Editor.Views
{
    public sealed partial class TextExpanderPage : Page, INotifyPropertyChanged
    {
        // A preview line's height, a bubble's included.
        private const double PreviewLineHeight = 22;

        private const string SnippetsFileExtension = ".json";

        private readonly TextExpanderReplacementEditor _replacementEditor;
        private readonly AccessibilitySettings _accessibilitySettings = new();
        private readonly UISettings _uiSettings = new();
        private readonly List<(MenuFlyoutItem Item, TextExpanderVariable Variable)> _variableItems = new();
        private readonly List<(MenuFlyoutItem Item, string Format)> _datePresetItems = new();
        private readonly List<(Button Chip, TextBlock Example, (string Code, string MeaningKey, string ExampleKey) Code)> _dateCodeChips = new();
        private int? _editingId;
        private int? _savedSnippetId;
        private string _snippetProblem;
        private bool _isSnippetValid;
        private Control _lastEditedField;
        private TextExpanderSnippetViewModel _originalSnippet;
        private bool _allowDialogClose;
        private bool _showDiscardWarning;
        private int _editingRevision;
        private bool _isDialogOrPickerOpen;
        private bool _isSnippetDialogOpen;
        private bool _isTriggerInvalid;
        private XamlRoot _xamlRoot;
        private double _dialogRoom = double.NaN;
        private TextExpanderPromptEditSession _promptEditSession;
        private PromptFlyoutCloseIntent _promptFlyoutCloseIntent;
        private (int Start, int End, string Token)? _clipboardEdit;
        private bool _showingClipboardChoices;
        private MenuFlyout _rowMenu;
        private bool _closeWindowOnDiscard;
        private TextExpanderNearMiss _nearMiss;
        private string _nearMissAnnounced;
        private DispatcherQueueTimer _nearMissTimer;

        // Whether Windows clipboard history is on, read as the dialog or the Clipboard panel opens and when Windows says it changed.
        private (bool On, bool TurnedOffByPolicy) _clipboardHistory = (true, false);

        private enum PromptFlyoutCloseIntent
        {
            None,
            Commit,
            Cancel,
        }

        public TextExpanderPage()
        {
            var settingsUtils = new TextExpanderSettingsUtils();
            using var identity = WindowsIdentity.GetCurrent();
            bool isElevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            ViewModel = new TextExpanderViewModel(settingsUtils, isElevated);
            DataContext = ViewModel;
            this.InitializeComponent();

            // An InfoBar announces itself as it opens only if it already has an automation peer, which nothing
            // makes for a collapsed one, so these get theirs now.
            FrameworkElementAutomationPeer.CreatePeerForElement(SnippetErrorBar);
            FrameworkElementAutomationPeer.CreatePeerForElement(SnippetProblemBar);
            FrameworkElementAutomationPeer.CreatePeerForElement(SnippetStatus);

            // Narrator reads the privacy warning under the Replacement box along with the box's own help.
            AutomationProperties.SetHelpText(ReplacementBox, $"{AutomationProperties.GetHelpText(ReplacementBox)} {SensitiveInfoWarning.Text}".Trim());
            BuildVariableMenu();
            BuildDateFormatGuide();

            // The title bar shows the window's icon, copied beside this app as PowerToys.TextExpander.ico.
            AppTitleBar.Title = ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_EditorTitle");
            string icon = Path.Combine(AppContext.BaseDirectory, "PowerToys.TextExpander.ico");
            if (File.Exists(icon))
            {
                AppTitleBar.IconSource = new ImageIconSource { ImageSource = new BitmapImage(new Uri(icon)) };
            }

            _replacementEditor = new TextExpanderReplacementEditor(ReplacementBox, GetVariableColors, () => _isSnippetDialogOpen ? _originalSnippet : null);
            _replacementEditor.TextChanged += (_, _) =>
            {
                if (_promptEditSession != null
                    && !string.Equals(_replacementEditor.Text, _promptEditSession.OriginalText, StringComparison.Ordinal))
                {
                    CancelPromptEdit();
                }

                Validate();
            };
            _replacementEditor.PromptEditRequested += ReplacementEditor_PromptEditRequested;
            _replacementEditor.ClipboardEditRequested += ReplacementEditor_ClipboardEditRequested;
            BuildClipboardChoices();

            // The guide follows the caret into and out of {{date:…}} variables, and what it shows follows the typing.
            _replacementEditor.TextChanged += (_, _) => UpdateDateFormatGuide();
            _replacementEditor.SelectionChanged += (_, _) => UpdateDateFormatGuide();

            var dispatcher = DispatcherQueue.GetForCurrentThread();

            // While shown, the list picks up the starter snippets the engine writes when it first starts.
            // Events are subscribed only while the page is loaded so Windows doesn't keep a closed page alive.
            Loaded += (_, _) =>
            {
                ViewModel.Dispatch = action => dispatcher.TryEnqueue(() => action());
                ViewModel.WatchSettings();
                _uiSettings.ColorValuesChanged += UISettings_ColorValuesChanged;
                global::Windows.ApplicationModel.DataTransfer.Clipboard.HistoryEnabledChanged += ClipboardHistory_EnabledChanged;
                if (_xamlRoot != null)
                {
                    _xamlRoot.Changed -= XamlRoot_Changed;
                }

                _xamlRoot = XamlRoot;
                if (_xamlRoot != null)
                {
                    _xamlRoot.Changed += XamlRoot_Changed;
                }
            };
            Unloaded += (_, _) =>
            {
                ViewModel.Dispose();
                _uiSettings.ColorValuesChanged -= UISettings_ColorValuesChanged;
                global::Windows.ApplicationModel.DataTransfer.Clipboard.HistoryEnabledChanged -= ClipboardHistory_EnabledChanged;
                if (_xamlRoot != null)
                {
                    _xamlRoot.Changed -= XamlRoot_Changed;
                    _xamlRoot = null;
                }

                _rowMenu?.Hide();
                _rowMenu = null;
                _nearMissTimer?.Stop();
                _nearMissTimer = null;
                CancelPromptEdit();
                CancelClipboardEdit();
            };
            SnippetDialog.Opened += (_, _) => _replacementEditor.Recolor();
            ShowSyncAdvice();
            ViewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TextExpanderViewModel.SyncSteps))
                {
                    ShowSyncAdvice();
                }

                if (e.PropertyName == nameof(TextExpanderViewModel.SnippetRevision))
                {
                    // A reload makes new rows, so an open More options menu would act on a row that's gone, or on
                    // another one once the list reuses its element.
                    _rowMenu?.Hide();
                }

                if ((e.PropertyName is nameof(TextExpanderViewModel.CaseSensitive) or nameof(TextExpanderViewModel.RequireWordBoundary))
                    && _isSnippetDialogOpen)
                {
                    Validate();
                }
                else if (e.PropertyName == nameof(TextExpanderViewModel.SnippetRevision)
                         && _isSnippetDialogOpen
                         && _editingRevision != ViewModel.SnippetRevision)
                {
                    CancelPromptEdit();
                    CancelClipboardEdit();
                    Validate();
                }
            };

            // The editor's discard prompt gets the inset an InfoBar gives its own message.
            InsetLikeAnInfoBarMessage(DiscardWarningButtons);
        }

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>Gets the reason the snippet cannot be saved, or null.</summary>
        public string SnippetProblem
        {
            get => _snippetProblem;
            private set
            {
                bool wasShown = HasSnippetProblem;
                if (Set(ref _snippetProblem, value))
                {
                    OnPropertyChanged(nameof(HasSnippetProblem));

                    // The bar announces itself as it opens, but not a different problem while it's open.
                    if (wasShown && HasSnippetProblem)
                    {
                        Announce(SnippetProblemBar, value, "textExpanderSnippetProblem");
                    }
                }
            }
        }

        public bool HasSnippetProblem => !string.IsNullOrEmpty(_snippetProblem);

        /// <summary>Gets a value indicating whether Save is allowed.</summary>
        public bool IsSnippetValid
        {
            get => _isSnippetValid;
            private set => Set(ref _isSnippetValid, value);
        }

        public bool ShowDiscardWarning
        {
            get => _showDiscardWarning;
            private set => Set(ref _showDiscardWarning, value);
        }

        /// <summary>Gets a value indicating whether the trigger is what keeps the snippet from saving, which turns its box red.</summary>
        public bool IsTriggerInvalid
        {
            get => _isTriggerInvalid;
            private set => Set(ref _isTriggerInvalid, value);
        }

        private TextExpanderViewModel ViewModel { get; set; }

        /// <summary>
        /// Insets custom InfoBar content the way the template insets its own message (InfoBarPanelMargin on the
        /// right, InfoBarPanelVerticalOrientationPadding below), which custom content doesn't get.
        /// </summary>
        private static void InsetLikeAnInfoBarMessage(FrameworkElement content)
            => content.Margin = new Thickness(0, 0, ThemeThickness("InfoBarPanelMargin").Right, ThemeThickness("InfoBarPanelVerticalOrientationPadding").Bottom);

        private static Thickness ThemeThickness(string key)
            => Application.Current.Resources.TryGetValue(key, out object value) && value is Thickness thickness ? thickness : default;

        private static Rect BoundsOf(FrameworkElement element)
            => element.TransformToVisual(null).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

        private static Button MoreOptionsButton(ListViewItem row)
            => (row.ContentTemplateRoot as FrameworkElement)?.FindName("MoreOptionsButton") as Button;

        /// <summary>
        /// Gets the snippet an item in a row's menu stands for. A menu isn't in the list's tree, so each item carries
        /// its row's snippet in Tag="{x:Bind}", which stays current as the list reuses its rows.
        /// </summary>
        private static TextExpanderSnippetViewModel GetSnippetFromSender(object sender)
            => (sender as FrameworkElement)?.Tag as TextExpanderSnippetViewModel;

        private static void Announce(
            UIElement element,
            string text,
            string activityId,
            AutomationNotificationKind kind = AutomationNotificationKind.ActionCompleted,
            AutomationNotificationProcessing processing = AutomationNotificationProcessing.ImportantMostRecent)
        {
            var peer = FrameworkElementAutomationPeer.FromElement(element)
                ?? FrameworkElementAutomationPeer.CreatePeerForElement(element);
            peer?.RaiseNotificationEvent(kind, processing, text, activityId);
        }

        private async void AddSnippet_Click(object sender, RoutedEventArgs e)
        {
            if (_isDialogOrPickerOpen || !ViewModel.CanEditSnippets)
            {
                return;
            }

            await ShowSnippetDialogAsync(null, string.Empty, string.Empty);
        }

        private async void StarterSnippet_Click(object sender, RoutedEventArgs e)
        {
            if (_isDialogOrPickerOpen || !ViewModel.CanEditSnippets)
            {
                return;
            }

            var resources = ResourceLoaderInstance.ResourceLoader;
            if (sender is not FrameworkElement { Tag: string trigger })
            {
                return;
            }

            string replacement = trigger switch
            {
                "!mysig" => resources.GetString("TextExpander_StarterSignature_Text"),
                "!myemail" => "you@example.com",
                "!isodate" => "{{isodate}}",
                _ => throw new ArgumentException("Unknown starter snippet.", nameof(sender)),
            };

            await ShowSnippetDialogAsync(null, trigger, replacement);
        }

        private void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.SearchText = string.Empty;
            SnippetSearchBox.Focus(FocusState.Programmatic);
        }

        /// <summary>Ctrl+F goes to the search in the title bar, as in Keyboard Manager, unless a dialog or picker is open.</summary>
        private void SearchShortcut_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (!_isDialogOrPickerOpen)
            {
                SnippetSearchBox.Focus(FocusState.Keyboard);
                SnippetSearchBox.SelectAll();
                args.Handled = true;
            }
        }

        private async void SnippetList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (_isDialogOrPickerOpen)
            {
                return;
            }

            await EditSnippetAsync(e.ClickedItem as TextExpanderSnippetViewModel);
        }

        private async void EditSnippet_Click(object sender, RoutedEventArgs e)
            => await EditSnippetAsync(GetSnippetFromSender(sender));

        private async Task EditSnippetAsync(TextExpanderSnippetViewModel row)
        {
            if (_isDialogOrPickerOpen || !ViewModel.CanEditSnippets)
            {
                return;
            }

            TextExpanderSnippetViewModel snippet = await GetListedSnippetAsync(row);
            if (snippet != null)
            {
                await ShowSnippetDialogAsync(snippet.Id, snippet.Trigger, snippet.Replacement);
            }
        }

        private async void DuplicateSnippet_Click(object sender, RoutedEventArgs e)
            => await DuplicateSnippetAsync(GetSnippetFromSender(sender));

        private async Task DuplicateSnippetAsync(TextExpanderSnippetViewModel row)
        {
            if (_isDialogOrPickerOpen || !ViewModel.CanEditSnippets)
            {
                return;
            }

            TextExpanderSnippetViewModel snippet = await GetListedSnippetAsync(row);
            if (snippet == null)
            {
                return;
            }

            // The copy opens in the editor with a suggested trigger; nothing is written until Save.
            await ShowSnippetDialogAsync(null, ViewModel.SuggestDuplicateTrigger(snippet.Id) ?? string.Empty, snippet.Replacement);
        }

        private async void DeleteSnippet_Click(object sender, RoutedEventArgs e)
            => await DeleteSnippetAsync(GetSnippetFromSender(sender));

        private async Task DeleteSnippetAsync(TextExpanderSnippetViewModel row)
        {
            if (_isDialogOrPickerOpen || !ViewModel.CanEditSnippets)
            {
                return;
            }

            await RunExclusiveDialogAsync(async () =>
            {
                string problem = ViewModel.ValidateRow(row);
                if (problem != null)
                {
                    await ShowErrorCoreAsync(problem);
                    return;
                }

                TextExpanderSnippetViewModel snippet = row;
                var resourceLoader = ResourceLoaderInstance.ResourceLoader;

                // Confirm, because there is no undo and the file is the only copy.
                var confirm = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = resourceLoader.GetString("TextExpander_DeleteSnippetDialog_Title"),
                    Content = string.Format(
                        CultureInfo.CurrentCulture,
                        resourceLoader.GetString("TextExpander_DeleteSnippetDialog_Content"),
                        snippet.Trigger),
                    PrimaryButtonText = resourceLoader.GetString("TextExpander_DeleteSnippetDialog_PrimaryButtonText"),
                    CloseButtonText = resourceLoader.GetString("TextExpander_DeleteSnippetDialog_CloseButtonText"),
                    DefaultButton = ContentDialogButton.Close,
                };

                if (await confirm.ShowAsync() != ContentDialogResult.Primary)
                {
                    return;
                }

                // Its place in the list, for the row the focus goes to once it's gone.
                int place = ViewModel.FilteredSnippets.IndexOf(snippet);

                // Refused if the list reloaded while this asked, since the row may name another snippet now.
                string error = ViewModel.DeleteSnippet(snippet);
                if (error != null)
                {
                    await ShowErrorCoreAsync(error);
                }
                else
                {
                    AnnounceSnippetChange("TextExpander_SnippetDeleted");
                    FocusRowWhenShown(() =>
                    {
                        // The next row, or the one before when it was last.
                        var rows = ViewModel.FilteredSnippets;
                        return rows.Count == 0 ? null : rows[Math.Clamp(place, 0, rows.Count - 1)];
                    });
                }
            });
        }

        /// <summary>Delete deletes the snippet whose row has the focus, after asking, as its menu's Delete does.</summary>
        private async void DeleteShortcut_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (_isDialogOrPickerOpen || FocusedRow() is not { } row)
            {
                return;
            }

            args.Handled = true;
            await DeleteSnippetAsync(row.Snippet);
        }

        /// <summary>Ctrl+D duplicates the snippet whose row has the focus, as its menu's Duplicate does.</summary>
        private async void DuplicateShortcut_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (_isDialogOrPickerOpen || FocusedRow() is not { } row)
            {
                return;
            }

            args.Handled = true;
            await DuplicateSnippetAsync(row.Snippet);
        }

        /// <summary>
        /// Opens a row's More options menu as its context menu: from the keyboard (Shift+F10 or the Menu key) under the
        /// button, as a click there opens it, and where the row was right-clicked or held. A row isn't a tab stop's way into
        /// its button, so this is the keyboard's way to Duplicate and Delete.
        /// </summary>
        private void SnippetList_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
        {
            if (_isDialogOrPickerOpen || args.Handled || RowOf(args.OriginalSource as DependencyObject) is not { } row || MoreOptionsButton(row.Container) is not { Flyout: FlyoutBase menu } button)
            {
                return;
            }

            args.Handled = true;
            if (args.TryGetPosition(row.Container, out Point point))
            {
                menu.ShowAt(row.Container, new FlyoutShowOptions { Position = point });
            }
            else
            {
                menu.ShowAt(button);
            }
        }

        /// <summary>Gets the row with the focus and its snippet, or null when the focus isn't on a row or in one.</summary>
        private (ListViewItem Container, TextExpanderSnippetViewModel Snippet)? FocusedRow()
            => XamlRoot == null ? null : RowOf(FocusManager.GetFocusedElement(XamlRoot) as DependencyObject);

        /// <summary>Gets the row <paramref name="element"/> is, or is in, and its snippet; null if it's in no row of the list.</summary>
        private (ListViewItem Container, TextExpanderSnippetViewModel Snippet)? RowOf(DependencyObject element)
        {
            for (DependencyObject current = element; current != null && current != SnippetList; current = VisualTreeHelper.GetParent(current))
            {
                if (current is ListViewItem container)
                {
                    return SnippetList.ItemFromContainer(container) is TextExpanderSnippetViewModel snippet ? (container, snippet) : null;
                }
            }

            return null;
        }

        /// <summary>
        /// Puts the focus on the row <paramref name="pick"/> gives once the list shows it, scrolled into view, or on New snippet
        /// when it gives none. After a dialog the focus went back to the row it left, which the list may have reused for another
        /// snippet, or for none: a row with no name and no size, that screen readers say nothing about.
        /// </summary>
        private void FocusRowWhenShown(Func<TextExpanderSnippetViewModel> pick)
        {
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                TextExpanderSnippetViewModel snippet = pick();
                if (snippet == null)
                {
                    AddSnippetButton.Focus(FocusState.Keyboard);
                    return;
                }

                SnippetList.ScrollIntoView(snippet);
                SnippetList.UpdateLayout();
                if (SnippetList.ContainerFromItem(snippet) is ListViewItem row)
                {
                    row.Focus(FocusState.Keyboard);
                }
            });
        }

        /// <summary>
        /// Gets <paramref name="snippet"/>, or null after saying why its row can't be used: a row from before a reload
        /// may have a different snippet's ID now.
        /// </summary>
        private async Task<TextExpanderSnippetViewModel> GetListedSnippetAsync(TextExpanderSnippetViewModel snippet)
        {
            string problem = ViewModel.ValidateRow(snippet);
            if (problem == null)
            {
                return snippet;
            }

            await ShowErrorAsync(problem);
            return null;
        }

        /// <summary>Keeps the More options menu that is opening, which a reload then hides.</summary>
        private void RowMenu_Opening(object sender, object e) => _rowMenu = (MenuFlyout)sender;

        private void RowMenu_Closed(object sender, object e)
        {
            if (ReferenceEquals(_rowMenu, sender))
            {
                _rowMenu = null;
            }
        }

        private void AnnounceSnippetChange(string resourceKey)
        {
            string message = ResourceLoaderInstance.ResourceLoader.GetString(resourceKey);
            if (ViewModel.HasSearchText)
            {
                message += " " + ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_SearchStillActive");
            }

            Announce(SnippetList, message, "textExpanderSnippetChanged");
        }

        private void SetSnippetStatus(string text, string activityId = null)
        {
            bool wasOpen = SnippetStatus.IsOpen;
            SnippetStatus.Message = text ?? string.Empty;
            SnippetStatus.IsOpen = SnippetStatus.Message.Length > 0;
            SnippetStatus.Visibility = SnippetStatus.IsOpen ? Visibility.Visible : Visibility.Collapsed;

            // The bar announces itself as it opens, but not a new message while it's open.
            if (wasOpen && SnippetStatus.IsOpen && !string.IsNullOrEmpty(activityId))
            {
                Announce(SnippetStatus, SnippetStatus.Message, activityId);
            }
        }

        private void SnippetStatus_Closed(InfoBar sender, InfoBarClosedEventArgs args) => sender.Visibility = Visibility.Collapsed;

        private void FocusAfterLayout(Control control)
        {
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => control.Focus(FocusState.Programmatic));
        }

        /// <summary>
        /// Focuses a control that is only now being shown. Inside a collapsed InfoBar it does not
        /// exist until the InfoBar's template is applied, so wait for it to load.
        /// <paramref name="bringIntoView"/>, if given, is scrolled into view instead of the
        /// control, and <paramref name="shown"/> runs once the control has focus.
        /// </summary>
        private void FocusWhenShown(Control control, FrameworkElement bringIntoView = null, Action shown = null)
        {
            void Focus()
            {
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    (bringIntoView ?? control).StartBringIntoView();
                    control.Focus(FocusState.Programmatic);
                    shown?.Invoke();
                });
            }

            if (control.IsLoaded)
            {
                Focus();
                return;
            }

            void OnLoaded(object sender, RoutedEventArgs e)
            {
                control.Loaded -= OnLoaded;
                Focus();
            }

            control.Loaded += OnLoaded;
        }

        private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args) => FitSnippetDialog();

        /// <summary>
        /// Gets the colors for variables in the replacement box: accent text on a faint accent
        /// tint, from the current theme. RichEdit draws opaque colors, so the tint is mixed here
        /// over the box's own background. None in high contrast, where the system colors apply.
        /// </summary>
        private (Color Text, Color Background)? GetVariableColors()
        {
            if (VariableColorProbe.BorderBrush is not SolidColorBrush accent
                || VariableColorProbe.Background is not SolidColorBrush box
                || VariableColorProbeBase.Background is not SolidColorBrush page)
            {
                return null;
            }

            return TextExpanderEditorColors.Variables(_accessibilitySettings.HighContrast, accent.Color, box.Color, page.Color);
        }

        /// <summary>
        /// Recolors the replacement box when Windows' colors change, which includes turning high
        /// contrast on or off. Raised off the UI thread.
        /// </summary>
        private void UISettings_ColorValuesChanged(UISettings sender, object args)
            => DispatcherQueue.TryEnqueue(() => _replacementEditor.Recolor());

        /// <summary>
        /// Serializes all ContentDialog and file picker flows on the UI thread so WinUI never throws 0x80000019
        /// when two dialogs compete for the same XamlRoot.
        /// </summary>
        private async Task RunExclusiveDialogAsync(Func<Task> action)
        {
            if (_isDialogOrPickerOpen || XamlRoot == null)
            {
                return;
            }

            _isDialogOrPickerOpen = true;
            try
            {
                await action();
            }
            finally
            {
                _isDialogOrPickerOpen = false;
            }
        }

        private Task ShowErrorAsync(
            string message,
            string titleResourceKey = "TextExpander_SaveSnippetsErrorDialog_Title")
            => RunExclusiveDialogAsync(() => ShowErrorCoreAsync(message, titleResourceKey));

        private async Task ShowErrorCoreAsync(
            string message,
            string titleResourceKey = "TextExpander_SaveSnippetsErrorDialog_Title")
        {
            if (XamlRoot == null)
            {
                return;
            }

            var resourceLoader = ResourceLoaderInstance.ResourceLoader;

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = resourceLoader.GetString(titleResourceKey),
                Content = message,
                CloseButtonText = resourceLoader.GetString("TextExpander_SaveSnippetsErrorDialog_CloseButtonText"),
            };

            await dialog.ShowAsync();
        }

        private bool Set<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (Equals(field, value))
            {
                return false;
            }

            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        private void OnPropertyChanged(string propertyName)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
