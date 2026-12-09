// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Microsoft.PowerToys.TextExpander.Editor.Views
{
    /// <summary>
    /// Reusable add/edit snippet dialog encapsulating trigger validation, variable highlighting, live preview,
    /// prompt/clipboard token flyouts, date format guide, near-miss hints, and unsaved-change confirmation.
    /// </summary>
    public sealed partial class SnippetEditDialog : ContentDialog, INotifyPropertyChanged
    {
        // A preview line's height, a bubble's included.
        private const double PreviewLineHeight = 22;

        private readonly TextExpanderViewModel _viewModel;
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
        private volatile bool _isOpen;
        private bool _isTriggerInvalid;
        private double _dialogRoom = double.NaN;
        private PromptEdit _promptEdit;
        private (int Start, int End, string Token)? _clipboardEdit;
        private bool _showingClipboardChoices;
        private bool _variableMenuBuilt;
        private bool _dateFormatGuideBuilt;
        private bool _clipboardChoicesBuilt;
        private DateTime _dateGuideChipMinute;
        private bool _closeWindowOnDiscard;
        private TextExpanderNearMiss _nearMiss;
        private string _nearMissAnnounced;
        private Microsoft.UI.Dispatching.DispatcherQueueTimer _nearMissTimer;
        private RoutedEventHandler _pendingKeepEditingLoaded;

        // Whether Windows clipboard history is on, read as the dialog or the Clipboard panel opens and when Windows says it changed.
        private (bool On, bool TurnedOffByPolicy) _clipboardHistory = (true, false);

        public SnippetEditDialog(TextExpanderViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
            InitializeComponent();

            // An InfoBar announces itself as it opens only if it already has an automation peer, which nothing
            // makes for a collapsed one, so it gets its peer now.
            FrameworkElementAutomationPeer.CreatePeerForElement(SnippetProblemBar);

            // Narrator reads the privacy warning under the Replacement box along with the box's own help.
            AutomationProperties.SetHelpText(ReplacementBox, $"{AutomationProperties.GetHelpText(ReplacementBox)} {SensitiveInfoWarning.Text}".Trim());

            _replacementEditor = new TextExpanderReplacementEditor(ReplacementBox, GetVariableColors);
            _replacementEditor.TextChanged += (_, _) =>
            {
                string replacement = _replacementEditor.Text;
                UpdateReplacementUI(replacement);
                ValidateTrigger(replacement);
                UpdateDateFormatGuide();
            };
            _replacementEditor.PromptEditRequested += ReplacementEditor_PromptEditRequested;
            _replacementEditor.ClipboardEditRequested += ReplacementEditor_ClipboardEditRequested;

            // The guide follows the caret into and out of {{date:…}} variables, and what it shows follows the typing.
            _replacementEditor.SelectionChanged += (_, _) => UpdateDateFormatGuide();

            // The discard prompt gets the inset an InfoBar gives its own message.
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
                        TextExpanderPage.Announce(SnippetProblemBar, value, "textExpanderSnippetProblem");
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

        /// <summary>
        /// Opens the dialog to create (<paramref name="id"/> null) or edit a snippet. Returns the saved snippet's ID
        /// when saved, or null when cancelled. Caller must hold the page's exclusive dialog guard.
        /// </summary>
        internal async Task<int?> ShowEditAsync(XamlRoot xamlRoot, int? id, string trigger, string replacement)
        {
            _editingId = id;
            _editingRevision = _viewModel.SnippetRevision;
            _isOpen = true;
            _originalSnippet = new TextExpanderSnippetViewModel(id ?? -1, trigger ?? string.Empty, replacement ?? string.Empty);
            _allowDialogClose = false;
            _closeWindowOnDiscard = false;
            ShowDiscardWarning = false;
            DetachPendingDiscardFocus();
            _lastEditedField = TriggerBox;
            CancelTokenEdits();
            _replacementEditor.SetText(replacement ?? string.Empty);
            TriggerBox.Text = trigger ?? string.Empty;

            XamlRoot = xamlRoot;
            Title = ResourceLoaderInstance.ResourceLoader.GetString(id.HasValue ? "TextExpander_SnippetDialog_EditTitle" : "TextExpander_SnippetDialog_NewTitle");
            FitToWindow();
            SnippetDialogScroller.ChangeView(null, 0, null, disableAnimation: true);
            _clipboardHistory = TextExpanderClipboardHistory.Read();
            string currentReplacement = _replacementEditor.Text;
            UpdateReplacementUI(currentReplacement);
            ValidateTrigger(currentReplacement);

            ContentDialogResult result;
            _savedSnippetId = null;

            ActualThemeChanged += Dialog_ActualThemeChanged;
            _uiSettings.ColorValuesChanged += UISettings_ColorValuesChanged;
            global::Windows.ApplicationModel.DataTransfer.Clipboard.HistoryEnabledChanged += ClipboardHistory_EnabledChanged;
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;
            if (xamlRoot != null)
            {
                xamlRoot.Changed += XamlRoot_Changed;
            }

            try
            {
                result = await ShowAsync();
            }
            finally
            {
                _isOpen = false;
                _editingId = null;
                ActualThemeChanged -= Dialog_ActualThemeChanged;
                _uiSettings.ColorValuesChanged -= UISettings_ColorValuesChanged;
                global::Windows.ApplicationModel.DataTransfer.Clipboard.HistoryEnabledChanged -= ClipboardHistory_EnabledChanged;
                _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
                if (xamlRoot != null)
                {
                    xamlRoot.Changed -= XamlRoot_Changed;
                }

                DetachPendingDiscardFocus();
                CancelTokenEdits();
                _nearMissTimer?.Stop();
                _nearMissAnnounced = null;

                // Lets go of the texts kept for undo.
                _replacementEditor.ClearHistory();
            }

            return result == ContentDialogResult.Primary ? _savedSnippetId : null;
        }

        /// <summary>
        /// Called as the user closes the window. With an edited snippet open, asks "Discard your changes?" as Cancel
        /// and Esc do, and returns true to keep the window open; Discard then closes it.
        /// </summary>
        internal bool AskToDiscardBeforeClosing()
        {
            _closeWindowOnDiscard = _isOpen && AskToDiscardChanges();
            return _closeWindowOnDiscard;
        }

        internal void OnHostUnloaded()
        {
            DetachPendingDiscardFocus();
            _nearMissTimer?.Stop();
            CancelTokenEdits();
        }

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

        private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!_isOpen)
            {
                return;
            }

            if (e.PropertyName is nameof(TextExpanderViewModel.CaseSensitive) or nameof(TextExpanderViewModel.RequireWordBoundary))
            {
                ValidateTrigger();
            }
            else if (e.PropertyName == nameof(TextExpanderViewModel.SnippetRevision) && _editingRevision != _viewModel.SnippetRevision)
            {
                CancelTokenEdits();
                ValidateTrigger();
            }
        }

        /// <summary>
        /// Builds the Insert variable menu on first open; its samples are refreshed each time it opens.
        /// </summary>
        private void EnsureVariableMenuBuilt()
        {
            if (_variableMenuBuilt)
            {
                return;
            }

            _variableMenuBuilt = true;
            foreach (TextExpanderVariable variable in _viewModel.Variables)
            {
                if (variable.IsCustomDate)
                {
                    VariableFlyout.Items.Add(BuildDateFormatMenu(variable));
                    continue;
                }

                if (variable.IsClipboard)
                {
                    VariableFlyout.Items.Add(BuildClipboardMenu(variable));
                    continue;
                }

                var item = new MenuFlyoutItem { Tag = variable.Token };
                if (variable.IsPrompt)
                {
                    item.Click += ConfigurePromptVariable_Click;
                    string help = ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_Variable_Prompt_Help");
                    AutomationProperties.SetName(item, variable.Name);
                    AutomationProperties.SetHelpText(item, help);
                    ToolTipService.SetToolTip(item, help);
                }
                else
                {
                    item.Click += InsertVariable_Click;
                }

                VariableFlyout.Items.Add(item);
                _variableItems.Add((item, variable));
            }

            VariableFlyout.Opening += (_, _) => RefreshVariableMenu(DateTime.Now);
        }

        /// <summary>
        /// Builds Custom date format's submenu: ready-made formats, each shown as it comes out now,
        /// with its code in its tooltip and name; then Custom format…, which inserts one to edit
        /// with the date format guide.
        /// </summary>
        private MenuFlyoutSubItem BuildDateFormatMenu(TextExpanderVariable custom)
        {
            var menu = new MenuFlyoutSubItem { Text = custom.Name };
            foreach (string format in TextExpanderDateGuide.Presets)
            {
                string token = TextExpanderDateGuide.Token(format);
                var item = new MenuFlyoutItem { Tag = token };
                ToolTipService.SetToolTip(item, token);
                item.Click += InsertDatePreset_Click;
                menu.Items.Add(item);
                _datePresetItems.Add((item, format));
            }

            menu.Items.Add(new MenuFlyoutSeparator());
            var customFormat = new MenuFlyoutItem
            {
                Text = ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_DateFormats_Custom"),
                Tag = custom.Token,
            };
            customFormat.Click += InsertVariable_Click;
            menu.Items.Add(customFormat);
            return menu;
        }

        /// <summary>
        /// Builds Clipboard's submenu, in plain words: under "What's on your clipboard now", All of it, or Only part of it,
        /// whose submenu has each part; under "Clipboard history", Pick a copy when it runs. Each inserts its variable at the
        /// caret; clicking it in Replacement changes it.
        /// </summary>
        private MenuFlyoutSubItem BuildClipboardMenu(TextExpanderVariable clipboard)
        {
            Func<string, string> resource = ResourceLoaderInstance.ResourceLoader.GetString;
            var menu = new MenuFlyoutSubItem { Text = clipboard.Name };
            menu.Items.Add(new MenuFlyoutItem { Text = resource("TextExpander_Variable_ClipboardNow"), Style = (Style)Resources["MenuHeadingItemStyle"] });

            var all = new MenuFlyoutItem { Text = resource("TextExpander_Variable_ClipboardAll"), Tag = default(ClipboardVariable).ToToken() };
            AutomationProperties.SetName(all, resource("TextExpander_Variable_ClipboardAll_Name"));
            all.Click += InsertVariable_Click;
            menu.Items.Add(all);

            var part = new MenuFlyoutSubItem { Text = resource("TextExpander_Variable_ClipboardPart") };
            AutomationProperties.SetName(part, resource("TextExpander_Variable_ClipboardPart_Name"));
            foreach (ClipboardPart kind in TextExpanderClipboardText.Parts)
            {
                // Pointing at a kind says what it needs, with examples the rules find, numbers written the region's way.
                string hint = TextExpanderClipboardText.Hint(kind, CultureInfo.CurrentCulture, resource);
                var item = new MenuFlyoutItem { Text = resource("TextExpander_ClipboardPart_" + kind), Tag = new ClipboardVariable(Part: kind).ToToken() };
                AutomationProperties.SetHelpText(item, hint);
                ToolTipService.SetToolTip(item, hint);
                item.Click += InsertVariable_Click;
                part.Items.Add(item);
            }

            menu.Items.Add(part);

            menu.Items.Add(new MenuFlyoutItem { Text = resource("TextExpander_Variable_ClipboardHistory"), Style = (Style)Resources["MenuHeadingItemStyle"] });
            var pick = new MenuFlyoutItem { Text = resource("TextExpander_Variable_ClipboardPickCopy"), Tag = new ClipboardVariable(PickCopy: true).ToToken() };
            string help = resource("TextExpander_Variable_ClipboardPickCopy_Help");
            AutomationProperties.SetName(pick, resource("TextExpander_Variable_ClipboardPickCopy_Name"));
            AutomationProperties.SetHelpText(pick, help);
            ToolTipService.SetToolTip(pick, help);
            pick.Click += InsertVariable_Click;
            menu.Items.Add(pick);
            return menu;
        }

        private void RefreshVariableMenu(DateTime now)
        {
            foreach ((MenuFlyoutItem item, TextExpanderVariable variable) in _variableItems)
            {
                item.Text = _viewModel.VariableMenuText(variable, now);
            }

            Func<string, string> resource = ResourceLoaderInstance.ResourceLoader.GetString;
            foreach ((MenuFlyoutItem item, string format) in _datePresetItems)
            {
                string example = TextExpanderDateGuide.Example(format, now);
                item.Text = example;
                AutomationProperties.SetName(item, TextExpanderDateGuide.PresetName(format, example, resource));
            }

            UpdateCursorVariableMenu(_replacementEditor.Text);
        }

        private void UpdateCursorVariableMenu(string replacement)
        {
            foreach ((MenuFlyoutItem item, TextExpanderVariable variable) in _variableItems)
            {
                if (variable.Token != Variables.CursorMarker)
                {
                    continue;
                }

                bool available = TextExpanderTokenText.CanInsertVariable(replacement, variable.Token);
                item.IsEnabled = available;
                item.Style = available ? null : (Style)Resources["UnavailableCursorItemStyle"];
                AutomationProperties.SetName(item, variable.Name);
                AutomationProperties.SetHelpText(item, available ? string.Empty : ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_Variable_Cursor_OnlyOne/Text"));
            }
        }

        /// <summary>
        /// Fills the date format guide with its codes on first use, a row each for years, months, days and
        /// times. Each chip shows its code and what it gives, and puts its code in at the caret.
        /// </summary>
        private void EnsureDateFormatGuideBuilt()
        {
            if (_dateFormatGuideBuilt)
            {
                return;
            }

            _dateFormatGuideBuilt = true;
            foreach (IReadOnlyList<(string Code, string MeaningKey, string ExampleKey)> row in TextExpanderDateGuide.Rows)
            {
                var line = new CommunityToolkit.WinUI.Controls.WrapPanel { HorizontalSpacing = 4, VerticalSpacing = 4 };
                foreach ((string Code, string MeaningKey, string ExampleKey) code in row)
                {
                    var example = new TextBlock { Style = (Style)Resources["TextExpanderDateExampleStyle"] };
                    var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                    content.Children.Add(new TextBlock { Style = (Style)Resources["TextExpanderDateCodeStyle"], Text = code.Code });
                    content.Children.Add(example);
                    var chip = new Button { Content = content, Padding = new Thickness(6, 2, 6, 3), Tag = code.Code };
                    ToolTipService.SetToolTip(chip, ResourceLoaderInstance.ResourceLoader.GetString(code.MeaningKey));
                    chip.Click += DateCode_Click;
                    line.Children.Add(chip);
                    _dateCodeChips.Add((chip, example, code));
                }

                DateFormatCodes.Children.Add(line);
            }
        }

        /// <summary>
        /// Shows the date format guide while the caret is in a {{date:…}} variable using .NET formatting,
        /// with each code's example and what the format shows, as of now. Hidden for strftime and elsewhere.
        /// </summary>
        private void UpdateDateFormatGuide()
        {
            string text = _replacementEditor.Text;
            if (!text.Contains("{{date:", StringComparison.Ordinal))
            {
                DateFormatGuide.Visibility = Visibility.Collapsed;
                return;
            }

            (int start, int end) = _replacementEditor.Selection;
            if (TextExpanderDateGuide.TokenAround(text, start, end) is not { } token
                || token.Format.Contains('%', StringComparison.Ordinal))
            {
                DateFormatGuide.Visibility = Visibility.Collapsed;
                return;
            }

            EnsureDateFormatGuideBuilt();
            DateTime now = DateTime.Now;
            DateTime currentMinute = new(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
            Func<string, string> resource = ResourceLoaderInstance.ResourceLoader.GetString;
            if (DateFormatGuide.Visibility != Visibility.Visible || currentMinute != _dateGuideChipMinute)
            {
                _dateGuideChipMinute = currentMinute;
                foreach ((Button chip, TextBlock example, (string Code, string MeaningKey, string ExampleKey) code) in _dateCodeChips)
                {
                    string formatted = TextExpanderDateGuide.Example(code.Code, now);
                    example.Text = TextExpanderDateGuide.CodeExample(code, formatted, resource);
                    AutomationProperties.SetName(chip, TextExpanderDateGuide.CodeName(code, formatted, resource));
                }
            }

            DateFormatShowsAs.Text = TextExpanderDateGuide.ShowsAs(token.Format, now, resource);
            DateFormatShowsAs.Visibility = DateFormatShowsAs.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            DateFormatGuide.Visibility = Visibility.Visible;
        }

        private void DateCode_Click(object sender, RoutedEventArgs e)
        {
            // Back to the box afterwards, to go on typing the format.
            if (sender is Button { Tag: string code } && _replacementEditor.InsertDateCode(code))
            {
                FocusAfterLayout(ReplacementBox);
            }
        }

        private void InsertDatePreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuFlyoutItem { Tag: string token })
            {
                return;
            }

            // A ready-made format is finished, so the caret goes after it rather than selecting it.
            _replacementEditor.InsertVariable(token, selectEditablePart: false);
            FocusAfterLayout(ReplacementBox);
        }

        private void InsertVariableButton_Click(object sender, RoutedEventArgs e)
        {
            EnsureVariableMenuBuilt();
            FlyoutBase.ShowAttachedFlyout(InsertVariableButton);
        }

        private void InsertVariable_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuFlyoutItem item || item.Tag is not string token)
            {
                return;
            }

            // Insert at the caret rather than appending, so a variable can go in the middle of a
            // sentence -- which is where most of them belong.
            _replacementEditor.InsertVariable(token);

            // Once the menu has closed, which hands focus back to its button.
            FocusAfterLayout(ReplacementBox);
        }

        private void ConfigurePromptVariable_Click(object sender, RoutedEventArgs e)
        {
            if (_promptEdit != null || _clipboardEdit != null)
            {
                return;
            }

            (int selectionStart, int selectionEnd) = _replacementEditor.Selection;
            (int start, int end) = TextExpanderTokenText.InsertionRange(_replacementEditor.Text, selectionStart, selectionEnd);
            BeginPromptEdit(new PromptEdit(start, end, originalToken: null, originalQuestion: string.Empty, originalRequireAnswer: true));
        }

        /// <summary>Fills the Clipboard panel's lists on first use: which copy, and what to insert from it.</summary>
        private void EnsureClipboardChoicesBuilt()
        {
            if (_clipboardChoicesBuilt)
            {
                return;
            }

            _clipboardChoicesBuilt = true;
            Func<string, string> resource = ResourceLoaderInstance.ResourceLoader.GetString;
            ClipboardCopyBox.Items.Add(new ComboBoxItem { Content = resource("TextExpander_ClipboardFlyout_CopyNow"), Tag = false });
            ClipboardCopyBox.Items.Add(new ComboBoxItem { Content = resource("TextExpander_ClipboardFlyout_CopyPick"), Tag = true });
            ClipboardPartBox.Items.Add(new ComboBoxItem { Content = resource("TextExpander_ClipboardFlyout_PartAll"), Tag = ClipboardPart.All });
            foreach (ClipboardPart part in TextExpanderClipboardText.Parts)
            {
                ClipboardPartBox.Items.Add(new ComboBoxItem { Content = resource("TextExpander_ClipboardFlyout_Part_" + part), Tag = part });
            }
        }

        private void ReplacementEditor_ClipboardEditRequested(object sender, TextExpanderPromptEditRequestedEventArgs e)
        {
            if (_promptEdit != null
                || _clipboardEdit != null
                || !ClipboardVariable.TryParse(e.Token, out ClipboardVariable variable))
            {
                return;
            }

            EnsureClipboardChoicesBuilt();
            _clipboardEdit = (e.Start, e.End, e.Token);
            _clipboardHistory = TextExpanderClipboardHistory.Read();
            ShowClipboardChoices(variable);
            if (!TryShowFlyoutAtRange(ClipboardFlyout, e.Start, e.End))
            {
                CancelClipboardEdit();
            }
        }

        /// <summary>Sets the Clipboard panel's lists to <paramref name="variable"/>, and what it shows to match.</summary>
        private void ShowClipboardChoices(ClipboardVariable variable)
        {
            _showingClipboardChoices = true;
            try
            {
                ClipboardCopyBox.SelectedIndex = variable.PickCopy ? 1 : 0;
                foreach (ComboBoxItem item in ClipboardPartBox.Items)
                {
                    if (item.Tag is ClipboardPart part && part == variable.Part)
                    {
                        ClipboardPartBox.SelectedItem = item;
                    }
                }
            }
            finally
            {
                _showingClipboardChoices = false;
            }

            UpdateClipboardDraft();
        }

        /// <summary>Gets the clipboard variable the panel's lists make.</summary>
        private ClipboardVariable ReadClipboardChoices()
        {
            bool pickCopy = (ClipboardCopyBox.SelectedItem as ComboBoxItem)?.Tag is true;
            ClipboardPart part = (ClipboardPartBox.SelectedItem as ComboBoxItem)?.Tag is ClipboardPart chosen ? chosen : ClipboardPart.All;
            return new ClipboardVariable(pickCopy, part);
        }

        /// <summary>Shows only the choices that apply, and how the variable will show in the preview.</summary>
        private void UpdateClipboardDraft()
        {
            ClipboardVariable variable = ReadClipboardChoices();
            bool part = variable.Part != ClipboardPart.All;
            ClipboardNoMatch.Visibility = part ? Visibility.Visible : Visibility.Collapsed;
            ClipboardExamples.Visibility = part ? Visibility.Visible : Visibility.Collapsed;
            if (part)
            {
                ShowClipboardExamples(variable.Part);
            }

            ClipboardShowsAs.Segments = new[] { new TextExpanderPreviewSegment(SnippetTokenKind.Clipboard, string.Empty, variable) };

            string historyNote = variable.PickCopy ? TextExpanderClipboardHistory.Note(_clipboardHistory.On, _clipboardHistory.TurnedOffByPolicy, ResourceLoaderInstance.ResourceLoader.GetString) : null;
            ClipboardHistoryOffText.Text = historyNote ?? string.Empty;
            ClipboardHistorySettingsButton.Visibility = _clipboardHistory.TurnedOffByPolicy ? Visibility.Collapsed : Visibility.Visible;
            ClipboardHistoryOffNote.Visibility = historyNote == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ClipboardChoice_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!_showingClipboardChoices)
            {
                UpdateClipboardDraft();
            }
        }

        /// <summary>
        /// Shows what counts as <paramref name="part"/> and what doesn't, by the same rules as a snippet, with numbers written
        /// the region's way: a check or a cross, the example, and for one that doesn't count, why.
        /// </summary>
        private void ShowClipboardExamples(ClipboardPart part)
        {
            Func<string, string> resource = ResourceLoaderInstance.ResourceLoader.GetString;
            ClipboardCountsHeading.Text = TextExpanderClipboardText.CountsHeading(part, resource);
            ClipboardCountsList.Children.Clear();
            ClipboardDoesntCountList.Children.Clear();
            foreach (ClipboardPartExample example in ClipboardPartExamples.For(part, CultureInfo.CurrentCulture))
            {
                Panel list = example.Counts ? ClipboardCountsList : ClipboardDoesntCountList;
                var row = new Grid { ColumnSpacing = 6 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(new FontIcon
                {
                    Glyph = example.Counts ? "\uE73E" : "\uE711",
                    Style = (Style)Resources[example.Counts ? "ClipboardExampleCountsGlyphStyle" : "ClipboardExampleDoesntCountGlyphStyle"],
                });

                var text = new TextBlock { Style = (Style)Resources["ClipboardExampleTextStyle"] };
                text.Inlines.Add(new Run { Text = example.Text });
                if (TextExpanderClipboardText.Why(example, resource) is { } why)
                {
                    text.Inlines.Add(new Run { Text = "  " + why, Foreground = SensitiveInfoWarning.Foreground });
                }

                AutomationProperties.SetName(text, TextExpanderClipboardText.Spoken(example, resource));
                AutomationProperties.SetAutomationId(text, (example.Counts ? "TextExpander_ClipboardExample_Counts_" : "TextExpander_ClipboardExample_DoesntCount_") + list.Children.Count.ToString(CultureInfo.InvariantCulture));
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                list.Children.Add(row);
            }
        }

        private void ClipboardFlyout_Opened(object sender, object e) => ClipboardPartBox.Focus(FocusState.Programmatic);

        private void ClipboardFlyout_Closed(object sender, object e)
        {
            // Closing without Update, by Cancel, Esc or a click outside, leaves the snippet as it was.
            _clipboardEdit = null;
            FocusAfterLayout(ReplacementBox);
        }

        private void ClipboardFlyoutContent_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == global::Windows.System.VirtualKey.Escape)
            {
                e.Handled = true;
                ClipboardFlyout.Hide();
            }
            else if (e.Key == global::Windows.System.VirtualKey.Enter && e.OriginalSource is not (ButtonBase or ComboBox or ComboBoxItem))
            {
                // A button or link gets its own Enter, and a list opens with it.
                e.Handled = true;
                CommitClipboardEdit();
            }
        }

        private void ClipboardUpdate_Click(object sender, RoutedEventArgs e) => CommitClipboardEdit();

        private void ClipboardCancel_Click(object sender, RoutedEventArgs e) => ClipboardFlyout.Hide();

        /// <summary>Puts the variable the panel makes in place of the one it was opened on, as one undo step.</summary>
        private void CommitClipboardEdit()
        {
            if (_clipboardEdit is { } edit)
            {
                _replacementEditor.ReplaceVariable(edit.Start, edit.End, edit.Token, ReadClipboardChoices().ToToken());
            }

            ClipboardFlyout.Hide();
        }

        private void ReplacementEditor_PromptEditRequested(object sender, TextExpanderPromptEditRequestedEventArgs e)
        {
            if (_promptEdit != null
                || _clipboardEdit != null
                || !TextExpanderPromptToken.TryParse(e.Token, out string question, out bool requireAnswer))
            {
                return;
            }

            BeginPromptEdit(new PromptEdit(e.Start, e.End, e.Token, question, requireAnswer));
        }

        private void BeginPromptEdit(PromptEdit edit)
        {
            _promptEdit = edit;
            PromptQuestionBox.Text = edit.OriginalQuestion;
            PromptRequired.IsOn = edit.OriginalRequireAnswer;
            PromptAddButton.Content = ResourceLoaderInstance.ResourceLoader.GetString(edit.IsNew ? "TextExpander_PromptFlyout_Add" : "TextExpander_PromptFlyout_Update");
            ClearPromptValidation();

            bool queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!ReferenceEquals(_promptEdit, edit))
                {
                    return;
                }

                if (!TryShowFlyoutAtRange(PromptFlyout, edit.Start, edit.End))
                {
                    CancelPromptEdit();
                }
            });
            if (!queued)
            {
                CancelPromptEdit();
            }
        }

        /// <summary>Shows a token editor flyout against the token or insertion range, constrained to the window.</summary>
        private bool TryShowFlyoutAtRange(Flyout flyout, int start, int end)
        {
            if (!IsLoaded || !_isOpen || XamlRoot == null)
            {
                return false;
            }

            try
            {
                flyout.XamlRoot = XamlRoot;
                Rect box = BoundsOf(ReplacementBox);
                if (_replacementEditor.BoundsForRange(start, end) is Rect anchor)
                {
                    flyout.ShowAt(ReplacementBox, new FlyoutShowOptions
                    {
                        Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
                        Position = new Point(Math.Max(0, anchor.X - box.X), Math.Max(0, anchor.Bottom - box.Y)),
                        ShowMode = FlyoutShowMode.Standard,
                    });
                }
                else
                {
                    flyout.ShowAt(ReplacementBox);
                }

                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or COMException or InvalidOperationException)
            {
                return false;
            }
        }

        private void PromptFlyout_Opened(object sender, object e) => FocusPromptQuestion(selectAll: true);

        private void PromptQuestionBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_promptEdit == null)
            {
                return;
            }

            // An error shows only once adding is refused (Add, Enter or a click outside); then it follows the typing.
            if (PromptQuestionError.Visibility == Visibility.Visible)
            {
                TextExpanderPromptValidationError error = TextExpanderPromptToken.Validate(PromptQuestionBox.Text);
                if (error == TextExpanderPromptValidationError.None)
                {
                    ClearPromptValidation();
                }
                else
                {
                    ShowPromptValidation(error, refocus: false);
                }
            }
        }

        private void PromptFlyoutContent_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == global::Windows.System.VirtualKey.Escape)
            {
                e.Handled = true;
                CancelPromptEdit();
            }
            else if (e.Key == global::Windows.System.VirtualKey.Enter && e.OriginalSource is not Button)
            {
                // A button gets its own Enter, so Enter on Cancel cancels, as its name says.
                e.Handled = true;
                TryCommitPromptEdit(hideFlyout: true);
            }
        }

        private void PromptAdd_Click(object sender, RoutedEventArgs e) => TryCommitPromptEdit(hideFlyout: true);

        private void PromptCancel_Click(object sender, RoutedEventArgs e) => CancelPromptEdit();

        private void PromptFlyout_Closing(FlyoutBase sender, FlyoutBaseClosingEventArgs args)
        {
            if (_promptEdit == null)
            {
                return;
            }

            if (!TryCommitPromptEdit(hideFlyout: false))
            {
                args.Cancel = true;
            }
        }

        private void PromptFlyout_Closed(object sender, object e)
        {
            if (_promptEdit != null)
            {
                CancelPromptEdit(hideFlyout: false);
            }

            FocusAfterLayout(ReplacementBox);
        }

        private bool TryCommitPromptEdit(bool hideFlyout)
        {
            if (_promptEdit is not { } edit)
            {
                return true;
            }

            string question = PromptQuestionBox.Text;
            bool requireAnswer = PromptRequired.IsOn;
            if (!TextExpanderPromptToken.TryBuild(question, requireAnswer, out string token, out TextExpanderPromptValidationError error))
            {
                ShowPromptValidation(error, refocus: true);
                return false;
            }

            if (edit.IsNew)
            {
                _replacementEditor.InsertVariableAt(token, edit.Start, edit.End, selectEditablePart: false);
            }
            else if (!string.Equals(question, edit.OriginalQuestion, StringComparison.Ordinal) || requireAnswer != edit.OriginalRequireAnswer)
            {
                _replacementEditor.ReplaceVariable(edit.Start, edit.End, edit.OriginalToken, token);
            }

            _promptEdit = null;
            ClearPromptValidation();
            if (hideFlyout && PromptFlyout.IsOpen)
            {
                PromptFlyout.Hide();
            }

            return true;
        }

        private void CancelTokenEdits()
        {
            CancelPromptEdit();
            CancelClipboardEdit();
        }

        private void CancelClipboardEdit()
        {
            if (_clipboardEdit == null)
            {
                return;
            }

            _clipboardEdit = null;
            if (ClipboardFlyout.IsOpen)
            {
                ClipboardFlyout.Hide();
            }
        }

        private void CancelPromptEdit(bool hideFlyout = true)
        {
            if (_promptEdit == null)
            {
                return;
            }

            _promptEdit = null;
            ClearPromptValidation();
            if (hideFlyout && PromptFlyout.IsOpen)
            {
                PromptFlyout.Hide();
            }
        }

        private void ShowPromptValidation(TextExpanderPromptValidationError error, bool refocus)
        {
            string key = error == TextExpanderPromptValidationError.InvalidQuestion
                ? "TextExpander_PromptFlyout_InvalidQuestion"
                : "TextExpander_PromptFlyout_QuestionRequired";
            string message = ResourceLoaderInstance.ResourceLoader.GetString(key);
            bool changed = PromptQuestionError.Visibility != Visibility.Visible
                || !string.Equals(PromptQuestionError.Text, message, StringComparison.Ordinal);
            PromptQuestionError.Text = message;
            PromptQuestionError.Visibility = Visibility.Visible;
            if (changed)
            {
                TextExpanderPage.Announce(PromptQuestionError, PromptQuestionError.Text, "textExpanderPromptQuestionError");
            }

            if (refocus)
            {
                FocusPromptQuestion(selectAll: false);
            }
        }

        private void ClearPromptValidation()
        {
            PromptQuestionError.Text = string.Empty;
            PromptQuestionError.Visibility = Visibility.Collapsed;
        }

        private void FocusPromptQuestion(bool selectAll)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!_isOpen || _promptEdit == null || !PromptFlyout.IsOpen)
                {
                    return;
                }

                PromptQuestionBox.Focus(FocusState.Programmatic);
                if (selectAll)
                {
                    PromptQuestionBox.SelectAll();
                }
            });
        }

        private void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            if (!TryCommitPromptEdit(hideFlyout: true))
            {
                args.Cancel = true;
                return;
            }

            ValidateTrigger();
            if (!IsSnippetValid)
            {
                args.Cancel = true;
                return;
            }

            string error = _viewModel.SaveSnippet(_editingId, TriggerBox.Text, _replacementEditor.ReadCommittedText(), out int savedId);
            if (error != null)
            {
                args.Cancel = true;
                ValidateTrigger();
                if (IsSnippetValid)
                {
                    SnippetProblem = error;
                }

                return;
            }

            _savedSnippetId = savedId;
            _allowDialogClose = true;
        }

        private void Dialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
            => args.Cancel = AskToDiscardChanges();

        /// <summary>Shows "Discard your changes?", with Keep editing focused, if the snippet has unsaved changes; returns whether it did.</summary>
        private bool AskToDiscardChanges()
        {
            // A close means discard any pending flyout edit, not light-dismiss-commit it.
            CancelTokenEdits();
            if (_allowDialogClose || !_originalSnippet.HasChanges(TriggerBox.Text, _replacementEditor.ReadCommittedText()))
            {
                return false;
            }

            ShowDiscardWarning = true;
            FocusWhenShown(KeepEditingButton, DiscardWarning, () => TextExpanderPage.Announce(DiscardWarning, DiscardWarning.Title, "textExpanderDiscardWarning"));
            return true;
        }

        private void KeepEditing_Click(object sender, RoutedEventArgs e)
        {
            ShowDiscardWarning = false;
            _closeWindowOnDiscard = false;
            DetachPendingDiscardFocus();

            // Back to whichever field the user was working in.
            (_lastEditedField ?? TriggerBox).Focus(FocusState.Programmatic);
        }

        private void SnippetField_GotFocus(object sender, RoutedEventArgs e) => _lastEditedField = (Control)sender;

        private void DiscardChanges_Click(object sender, RoutedEventArgs e)
        {
            _allowDialogClose = true;
            Hide();
            if (_closeWindowOnDiscard)
            {
                // The window was being closed and waited for this answer.
                App.EditorWindow?.Close();
            }
        }

        private void SnippetField_Changed(object sender, TextChangedEventArgs e) => ValidateTrigger();

        private void UpdateReplacementUI(string replacement)
        {
            UpdateCursorVariableMenu(replacement);
            ShowPreview(replacement);
            ShowNearMiss(replacement);
            ShowHistoryNote(replacement);
        }

        private void ValidateTrigger(string replacement = null)
        {
            string trigger = TriggerBox.Text ?? string.Empty;

            // Only an existing snippet's ID can name a different entry after a reload. A new one is checked
            // against the reloaded file below, so its Save stays available.
            if (_isOpen && _editingId.HasValue && _editingRevision != _viewModel.SnippetRevision)
            {
                SnippetProblem = ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_EditorFileChanged");
                IsSnippetValid = false;
                IsTriggerInvalid = false;
                return;
            }

            // Quiet while the dialog is still empty, but once there's text a missing trigger
            // says why Save is off.
            (string problem, bool isTriggerProblem) = _viewModel.ValidateSnippetDetail(_editingId, trigger);
            bool quietEmpty = trigger.Length == 0 && (replacement ?? _replacementEditor.Text).Length == 0;
            SnippetProblem = quietEmpty ? null : problem;
            IsSnippetValid = problem == null;
            IsTriggerInvalid = HasSnippetProblem && isTriggerProblem;
        }

        /// <summary>
        /// Shows eight preview lines at most, and once the dialog is too short for its content, only the whole lines that
        /// fit, one at least, so its edge never cuts a line in half. The rest of the content doesn't depend on the preview.
        /// </summary>
        private void SnippetDialogLayout_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // A dialog that scrolls is as tall as the window lets it be, so its viewport is the room there is.
            if (SnippetDialogScroller.ScrollableHeight > 0)
            {
                _dialogRoom = SnippetDialogScroller.ViewportHeight;
            }

            double rest = SnippetDialogContent.ActualHeight - SnippetPreviewText.ActualHeight;
            SnippetPreviewText.MaxLines = double.IsNaN(_dialogRoom) ? 8 : Math.Clamp((int)((_dialogRoom - rest) / PreviewLineHeight), 1, 8);
        }

        private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args) => FitToWindow();

        /// <summary>Sizes the dialog's content as Keyboard Manager's, 760 wide, or as wide as the window leaves room for.</summary>
        private void FitToWindow()
        {
            if (XamlRoot != null)
            {
                SnippetDialogContent.Width = TextExpanderSnippetDialogSize.ContentWidth(XamlRoot.Size.Width);
            }

            // A new window size or a new dialog: the preview tries eight lines again.
            _dialogRoom = double.NaN;
            SnippetPreviewText.MaxLines = 8;
        }

        /// <summary>
        /// Shows what the snippet types, with a bubble for each value that is only known when it
        /// runs: the clipboard, an answer, or a date or time (shown as it is now).
        /// </summary>
        private void ShowPreview(string replacement)
        {
            IReadOnlyList<TextExpanderPreviewSegment> segments = TextExpanderSnippetPreview.Build(replacement, DateTime.Now);
            SnippetPreviewText.Segments = segments;
            PreviewHint.Visibility = TextExpanderSnippetPreview.HasBubbles(segments) ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// Shows the first text in the replacement that looks like a variable but is typed as written, such as {{Date}}, with
        /// a button to use the variable it likely means. Screen readers hear it once the typing pauses, not at every key.
        /// </summary>
        private void ShowNearMiss(string replacement)
        {
            IReadOnlyList<TextExpanderNearMiss> misses = TextExpanderNearMiss.Find(replacement);
            _nearMiss = misses.Count > 0 ? misses[0] : null;
            if (_nearMiss is not { } miss)
            {
                NearMissNote.Visibility = Visibility.Collapsed;
                NearMissText.Text = string.Empty;
                _nearMissAnnounced = null;
                _nearMissTimer?.Stop();
                return;
            }

            var resources = ResourceLoaderInstance.ResourceLoader;
            NearMissText.Text = miss.Suggestion == null
                ? string.Format(CultureInfo.CurrentCulture, resources.GetString("TextExpander_NearMissUnknown"), miss.Written)
                : string.Format(CultureInfo.CurrentCulture, resources.GetString("TextExpander_NearMiss"), miss.Written, miss.Suggestion);
            NearMissUseButton.Content = miss.Suggestion == null ? null : string.Format(CultureInfo.CurrentCulture, resources.GetString("TextExpander_NearMiss_Use"), miss.Suggestion);
            NearMissUseButton.Visibility = miss.Suggestion == null ? Visibility.Collapsed : Visibility.Visible;
            NearMissNote.Visibility = Visibility.Visible;

            if (_isOpen && !string.Equals(NearMissText.Text, _nearMissAnnounced, StringComparison.Ordinal))
            {
                _nearMissTimer ??= CreateNearMissTimer();
                _nearMissTimer.Stop();
                _nearMissTimer.Start();
            }
        }

        private Microsoft.UI.Dispatching.DispatcherQueueTimer CreateNearMissTimer()
        {
            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                string text = NearMissText.Text;
                if (_isOpen && _nearMiss != null && !string.Equals(text, _nearMissAnnounced, StringComparison.Ordinal))
                {
                    // A hint, so it doesn't cut off what's being read.
                    _nearMissAnnounced = text;
                    TextExpanderPage.Announce(NearMissText, text, "textExpanderNearMiss", AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent);
                }
            };
            return timer;
        }

        /// <summary>Uses the variable the text likely means, as one undo step, selected.</summary>
        private void NearMissUse_Click(object sender, RoutedEventArgs e)
        {
            if (_nearMiss is not { Suggestion: { } suggestion } miss || !_replacementEditor.ReplaceVariable(miss.Start, miss.End, miss.Written, suggestion))
            {
                return;
            }

            // The button stays for the next one; with none left, the box shows the variable, selected.
            if (_nearMiss?.Suggestion == null)
            {
                ReplacementBox.Focus(FocusState.Programmatic);
            }
        }

        /// <summary>
        /// Says, under the Replacement box, that a copy picked from clipboard history inserts nothing while history is off,
        /// with a link to turn it on unless a policy turned it off. Screen readers hear it as it appears.
        /// </summary>
        private void ShowHistoryNote(string replacement)
        {
            string note = TextExpanderClipboardText.PicksFromHistory(replacement)
                ? TextExpanderClipboardHistory.Note(_clipboardHistory.On, _clipboardHistory.TurnedOffByPolicy, ResourceLoaderInstance.ResourceLoader.GetString)
                : null;
            bool wasShown = HistoryOffNote.Visibility == Visibility.Visible;
            HistoryOffText.Text = note ?? string.Empty;
            HistoryOffSettingsButton.Visibility = _clipboardHistory.TurnedOffByPolicy ? Visibility.Collapsed : Visibility.Visible;
            HistoryOffNote.Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
            if (note != null && !wasShown && _isOpen)
            {
                TextExpanderPage.Announce(HistoryOffText, note, "textExpanderHistoryOff", AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent);
            }
        }

        /// <summary>Windows says clipboard history was turned on or off, maybe from the link here: the notes follow.</summary>
        private void ClipboardHistory_EnabledChanged(object sender, object e)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_isOpen)
                {
                    return;
                }

                _clipboardHistory = TextExpanderClipboardHistory.Read();
                ShowHistoryNote(_replacementEditor.Text);
                if (_clipboardEdit != null)
                {
                    UpdateClipboardDraft();
                }
            });
        }

        private void OpenClipboardHistorySettings_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(TextExpanderClipboardHistory.SettingsUri) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                ManagedCommon.Logger.LogWarning($"Could not open the clipboard page of Windows Settings: {ex.Message}");
            }
        }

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

        private void Dialog_ActualThemeChanged(FrameworkElement sender, object args)
        {
            if (_clipboardEdit != null)
            {
                UpdateClipboardDraft();
            }
        }

        /// <summary>
        /// Recolors the replacement box when Windows' colors change, which includes turning high
        /// contrast on or off. Raised off the UI thread.
        /// </summary>
        private void UISettings_ColorValuesChanged(UISettings sender, object args)
        {
            if (_isOpen)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_isOpen)
                    {
                        _replacementEditor.Recolor();
                    }
                });
            }
        }

        private void FocusAfterLayout(Control control)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_isOpen && !ShowDiscardWarning && control.IsLoaded)
                {
                    control.Focus(FocusState.Programmatic);
                }
            });
        }

        private void DetachPendingDiscardFocus()
        {
            if (_pendingKeepEditingLoaded != null)
            {
                KeepEditingButton.Loaded -= _pendingKeepEditingLoaded;
                _pendingKeepEditingLoaded = null;
            }
        }

        /// <summary>
        /// Focuses a control that is only now being shown. Inside a collapsed InfoBar it does not
        /// exist until the InfoBar's template is applied, so wait for it to load.
        /// <paramref name="bringIntoView"/>, if given, is scrolled into view instead of the
        /// control, and <paramref name="shown"/> runs once the control has focus.
        /// </summary>
        private void FocusWhenShown(Control control, FrameworkElement bringIntoView = null, Action shown = null)
        {
            DetachPendingDiscardFocus();

            void Focus()
            {
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (!_isOpen || !ShowDiscardWarning || !control.IsLoaded)
                    {
                        return;
                    }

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

            RoutedEventHandler onLoaded = null;
            onLoaded = (_, _) =>
            {
                control.Loaded -= onLoaded;
                if (ReferenceEquals(_pendingKeepEditingLoaded, onLoaded))
                {
                    _pendingKeepEditingLoaded = null;
                }

                Focus();
            };

            _pendingKeepEditingLoaded = onLoaded;
            control.Loaded += onLoaded;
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

        private sealed class PromptEdit
        {
            public PromptEdit(int start, int end, string originalToken, string originalQuestion, bool originalRequireAnswer)
            {
                Start = start;
                End = end;
                OriginalToken = originalToken;
                OriginalQuestion = originalQuestion;
                OriginalRequireAnswer = originalRequireAnswer;
            }

            public int Start { get; }

            public int End { get; }

            public string OriginalToken { get; }

            public string OriginalQuestion { get; }

            public bool OriginalRequireAnswer { get; }

            public bool IsNew => OriginalToken is null;
        }
    }
}
