// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.ViewModels;
using Microsoft.PowerToys.TextExpander.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.Storage.Pickers;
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
        private Microsoft.UI.Dispatching.DispatcherQueueTimer _nearMissTimer;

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
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            bool isElevated = new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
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
            _replacementEditor.TextChanged += (_, _) => Validate();
            _replacementEditor.PromptEditRequested += ReplacementEditor_PromptEditRequested;
            _replacementEditor.ClipboardEditRequested += ReplacementEditor_ClipboardEditRequested;
            BuildClipboardChoices();

            // The guide follows the caret into and out of {{date:…}} variables, and what it shows follows the typing.
            _replacementEditor.TextChanged += (_, _) => UpdateDateFormatGuide();
            _replacementEditor.SelectionChanged += (_, _) => UpdateDateFormatGuide();

            var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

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

                CancelPromptEdit();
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

        /// <summary>
        /// Builds the Insert variable menu from the view model; its samples are refreshed each time it opens.
        /// </summary>
        private void BuildVariableMenu()
        {
            foreach (TextExpanderVariable variable in ViewModel.Variables)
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

            RefreshVariableMenu(DateTime.Now);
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
                item.Text = ViewModel.VariableMenuText(variable, now);
            }

            foreach ((MenuFlyoutItem item, string format) in _datePresetItems)
            {
                item.Text = TextExpanderDateGuide.Example(format, now);
                AutomationProperties.SetName(item, TextExpanderDateGuide.PresetName(format, now, ResourceLoaderInstance.ResourceLoader.GetString));
            }

            UpdateCursorVariableMenu(_replacementEditor?.Text ?? string.Empty);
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
        /// Fills the date format guide with its codes, a row each for years, months, days and
        /// times. Each chip shows its code and what it gives, and puts its code in at the caret.
        /// </summary>
        private void BuildDateFormatGuide()
        {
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
            (int start, int end) = _replacementEditor.Selection;
            if (TextExpanderDateGuide.TokenAround(_replacementEditor.Text, start, end) is not { } token
                || token.Format.Contains('%', StringComparison.Ordinal))
            {
                DateFormatGuide.Visibility = Visibility.Collapsed;
                return;
            }

            DateTime now = DateTime.Now;
            Func<string, string> resource = ResourceLoaderInstance.ResourceLoader.GetString;
            foreach ((Button chip, TextBlock example, (string Code, string MeaningKey, string ExampleKey) code) in _dateCodeChips)
            {
                example.Text = TextExpanderDateGuide.CodeExample(code, now, resource);
                AutomationProperties.SetName(chip, TextExpanderDateGuide.CodeName(code, now, resource));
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

        private void InsertVariableButton_Click(object sender, RoutedEventArgs e) => FlyoutBase.ShowAttachedFlyout(InsertVariableButton);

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
            if (_promptEditSession != null || _clipboardEdit != null)
            {
                return;
            }

            (int start, int end) = _replacementEditor.Selection;
            BeginPromptEdit(TextExpanderPromptEditSession.BeginNew(_replacementEditor.Text, start, end));
        }

        /// <summary>Fills the Clipboard panel's lists: which copy, and what to insert from it.</summary>
        private void BuildClipboardChoices()
        {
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
            string text = _replacementEditor.Text;
            if (_promptEditSession != null || _clipboardEdit != null || e.End > text.Length
                || !ClipboardVariable.TryParse(text[e.Start..e.End], out ClipboardVariable variable))
            {
                return;
            }

            _clipboardEdit = (e.Start, e.End, text[e.Start..e.End]);
            _clipboardHistory = TextExpanderClipboardHistory.Read();
            ShowClipboardChoices(variable);
            ClipboardFlyout.XamlRoot = XamlRoot;

            // Against the variable, as the question panel is against a question.
            Rect box = BoundsOf(ReplacementBox);
            if (_replacementEditor.BoundsForRange(e.Start, e.End) is Rect token)
            {
                ClipboardFlyout.ShowAt(ReplacementBox, new FlyoutShowOptions
                {
                    Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
                    Position = new Point(Math.Max(0, token.X - box.X), Math.Max(0, token.Bottom - box.Y)),
                    ShowMode = FlyoutShowMode.Standard,
                });
            }
            else
            {
                ClipboardFlyout.ShowAt(ReplacementBox);
            }
        }

        /// <summary>Sets the Clipboard panel's lists to <paramref name="variable"/>, and what it shows to match.</summary>
        private void ShowClipboardChoices(ClipboardVariable variable)
        {
            variable = variable.Normalized();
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
            return new ClipboardVariable(pickCopy, part).Normalized();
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

            ClipboardShowsAs.Segments = new[] { new TextExpanderPreviewSegment(TextExpanderPreviewSegmentKind.Clipboard, string.Empty, variable) };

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
                    text.Inlines.Add(new Run { Text = "  " + why, Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] });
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
            if (_promptEditSession == null
                && _clipboardEdit == null
                && TextExpanderPromptEditSession.TryBeginExisting(_replacementEditor.Text, e.Start, e.End, out TextExpanderPromptEditSession session))
            {
                BeginPromptEdit(session);
            }
        }

        private void BeginPromptEdit(TextExpanderPromptEditSession session)
        {
            _promptEditSession = session;
            _promptFlyoutCloseIntent = PromptFlyoutCloseIntent.None;
            PromptQuestionBox.Text = session.Question;
            PromptRequired.IsOn = session.RequireAnswer;
            PromptAddButton.Content = ResourceLoaderInstance.ResourceLoader.GetString(session.IsNew ? "TextExpander_PromptFlyout_Add" : "TextExpander_PromptFlyout_Update");
            ClearPromptValidation();

            PromptFlyout.XamlRoot = XamlRoot;
            bool queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!ReferenceEquals(_promptEditSession, session))
                {
                    return;
                }

                try
                {
                    ShowPromptFlyout(session);
                }
                catch (Exception ex) when (ex is ArgumentException or COMException or InvalidOperationException)
                {
                    CancelPromptEdit();
                }
            });
            if (!queued)
            {
                CancelPromptEdit();
            }
        }

        /// <summary>Shows the question flyout against the prompt token or insertion point, constrained to the window.</summary>
        private void ShowPromptFlyout(TextExpanderPromptEditSession session)
        {
            Rect box = BoundsOf(ReplacementBox);
            if (_replacementEditor.BoundsForRange(session.ReplaceStart, session.ReplaceEnd) is Rect anchor)
            {
                PromptFlyout.ShowAt(ReplacementBox, new FlyoutShowOptions
                {
                    Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
                    Position = new Point(Math.Max(0, anchor.X - box.X), Math.Max(0, anchor.Bottom - box.Y)),
                    ShowMode = FlyoutShowMode.Standard,
                });
            }
            else
            {
                PromptFlyout.ShowAt(ReplacementBox);
            }
        }

        private static Rect BoundsOf(FrameworkElement element)
            => element.TransformToVisual(null).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

        private void PromptFlyout_Opened(object sender, object e) => FocusPromptQuestion(selectAll: true);

        private void PromptQuestionBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_promptEditSession == null)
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
                TryCommitPromptEdit(TextExpanderPromptEditCloseReason.Enter, hideFlyout: true);
            }
        }

        private void PromptAdd_Click(object sender, RoutedEventArgs e) => TryCommitPromptEdit(TextExpanderPromptEditCloseReason.Enter, hideFlyout: true);

        private void PromptCancel_Click(object sender, RoutedEventArgs e) => CancelPromptEdit();

        private void PromptFlyout_Closing(FlyoutBase sender, FlyoutBaseClosingEventArgs args)
        {
            if (_promptFlyoutCloseIntent != PromptFlyoutCloseIntent.None || _promptEditSession == null)
            {
                return;
            }

            if (!TryCommitPromptEdit(TextExpanderPromptEditCloseReason.LightDismiss, hideFlyout: false))
            {
                args.Cancel = true;
            }
        }

        private void PromptFlyout_Closed(object sender, object e)
        {
            if (_promptEditSession != null)
            {
                CancelPromptEdit(hideFlyout: false);
            }

            _promptFlyoutCloseIntent = PromptFlyoutCloseIntent.None;
            FocusAfterLayout(ReplacementBox);
        }

        private bool TryCommitPromptEdit(TextExpanderPromptEditCloseReason reason, bool hideFlyout)
        {
            if (_promptEditSession == null)
            {
                return true;
            }

            TextExpanderPromptEditSession session = _promptEditSession;
            TextExpanderPromptEditDecision decision = session.Resolve(
                reason,
                PromptQuestionBox.Text,
                PromptRequired.IsOn);
            if (decision.Kind == TextExpanderPromptEditDecisionKind.KeepOpen)
            {
                ShowPromptValidation(decision.Error, refocus: true);
                return false;
            }

            if (session.IsNew)
            {
                _replacementEditor.InsertVariableAt(decision.Token, session.ReplaceStart, session.ReplaceEnd, selectEditablePart: false);
            }
            else if (!string.Equals(decision.Token, session.OriginalToken, StringComparison.Ordinal))
            {
                _replacementEditor.ReplaceVariable(session.ReplaceStart, session.ReplaceEnd, session.OriginalToken, decision.Token);
            }

            _promptEditSession = null;
            _promptFlyoutCloseIntent = PromptFlyoutCloseIntent.Commit;
            ClearPromptValidation();
            if (hideFlyout && PromptFlyout.IsOpen)
            {
                PromptFlyout.Hide();
            }

            return true;
        }

        private void CancelPromptEdit(bool hideFlyout = true)
        {
            if (_promptEditSession == null)
            {
                return;
            }

            _promptEditSession = null;
            _promptFlyoutCloseIntent = PromptFlyoutCloseIntent.Cancel;
            ClearPromptValidation();
            if (hideFlyout && PromptFlyout.IsOpen)
            {
                PromptFlyout.Hide();
            }
            else if (!PromptFlyout.IsOpen)
            {
                _promptFlyoutCloseIntent = PromptFlyoutCloseIntent.None;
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
                Announce(PromptQuestionError, "textExpanderPromptQuestionError");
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
                PromptQuestionBox.Focus(FocusState.Programmatic);
                if (selectAll)
                {
                    PromptQuestionBox.SelectAll();
                }
            });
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

        private void ReloadSnippets_Click(object sender, RoutedEventArgs e)
        {
            SnippetFolderFlyout.Hide();
            bool hadMessage = ViewModel.HasSnippetMessage;
            ViewModel.ReloadSnippets();
            if (ViewModel.IsWaitingForSnippetsFile)
            {
                SetSnippetStatus(
                    ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_SnippetFolder_WaitingForFile"),
                    "textExpanderSnippetFileWaiting");
            }
            else if (!ViewModel.HasSnippetError)
            {
                SetSnippetStatus(
                    ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_SnippetFolder_Reloaded"),
                    "textExpanderSnippetFileReloaded");
            }
            else if (hadMessage)
            {
                // The error bar announces itself only as it opens, and a failed Retry leaves it open.
                Announce(SnippetErrorBar, ViewModel.SnippetError, "textExpanderSnippetError");
            }
        }

        private async void OpenSnippetsFile_Click(object sender, RoutedEventArgs e)
        {
            SnippetFolderFlyout.Hide();
            if (_isDialogOrPickerOpen || !ViewModel.CanEditSnippets)
            {
                return;
            }

            await RunExclusiveDialogAsync(async () =>
            {
                string error = ViewModel.OpenSnippetsFile();
                if (error != null)
                {
                    await ShowErrorCoreAsync(error, "TextExpander_OpenSnippetsErrorDialog_Title");
                }
            });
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

        private static Button MoreOptionsButton(ListViewItem row)
        {
            if (row.ContentTemplateRoot is Panel panel)
            {
                foreach (UIElement child in panel.Children)
                {
                    if (child is Button button && AutomationProperties.GetAutomationId(button) == "Button_TextExpander_MoreOptions")
                    {
                        return button;
                    }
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
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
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
        /// Gets the snippet an item in a row's menu stands for. A menu isn't in the list's tree, so each item carries
        /// its row's snippet in Tag="{x:Bind}", which stays current as the list reuses its rows.
        /// </summary>
        private static TextExpanderSnippetViewModel GetSnippetFromSender(object sender)
            => (sender as FrameworkElement)?.Tag as TextExpanderSnippetViewModel;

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

        private async System.Threading.Tasks.Task ShowSnippetDialogAsync(int? id, string trigger, string replacement)
        {
            if (_isDialogOrPickerOpen || !ViewModel.CanEditSnippets)
            {
                return;
            }

            await RunExclusiveDialogAsync(async () =>
            {
                _editingId = id;
                _editingRevision = ViewModel.SnippetRevision;
                _isSnippetDialogOpen = true;
                _originalSnippet = new TextExpanderSnippetViewModel(id ?? -1, trigger ?? string.Empty, replacement ?? string.Empty);
                _allowDialogClose = false;
                _closeWindowOnDiscard = false;
                ShowDiscardWarning = false;
                _lastEditedField = TriggerBox;
                CancelPromptEdit();
                SetSnippetStatus(string.Empty);
                TriggerBox.Text = trigger ?? string.Empty;
                _replacementEditor.SetText(replacement ?? string.Empty);

                SnippetDialog.XamlRoot = XamlRoot;
                SnippetDialog.Title = ResourceLoaderInstance.ResourceLoader.GetString(id.HasValue ? "TextExpander_SnippetDialog_EditTitle" : "TextExpander_SnippetDialog_NewTitle");
                FitSnippetDialog();
                _clipboardHistory = TextExpanderClipboardHistory.Read();
                Validate();

                ContentDialogResult result;
                _savedSnippetId = null;
                try
                {
                    result = await SnippetDialog.ShowAsync();
                }
                finally
                {
                    _isSnippetDialogOpen = false;
                    _editingId = null;
                    CancelPromptEdit();
                    _nearMissTimer?.Stop();
                    _nearMissAnnounced = null;

                    // Lets go of the texts kept for undo.
                    _replacementEditor.ClearHistory();
                }

                if (result == ContentDialogResult.Primary)
                {
                    AnnounceSnippetChange("TextExpander_SnippetSaved");

                    // On the row of the snippet just saved: edited, added or duplicated.
                    if (_savedSnippetId is int saved)
                    {
                        FocusRowWhenShown(() =>
                        {
                            foreach (TextExpanderSnippetViewModel row in ViewModel.FilteredSnippets)
                            {
                                if (row.Id == saved)
                                {
                                    return row;
                                }
                            }

                            return null;
                        });
                    }
                }
            });
        }

        private void SnippetDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            if (!TryCommitPromptEdit(TextExpanderPromptEditCloseReason.Enter, hideFlyout: true))
            {
                args.Cancel = true;
                return;
            }

            Validate();
            if (!IsSnippetValid)
            {
                args.Cancel = true;
                return;
            }

            string error = ViewModel.SaveSnippet(_editingId, TriggerBox.Text, _replacementEditor.Text, out int savedId);
            if (error != null)
            {
                args.Cancel = true;
                Validate();
                if (IsSnippetValid)
                {
                    SnippetProblem = error;
                }

                return;
            }

            _savedSnippetId = savedId;
            _allowDialogClose = true;
        }

        private void SnippetDialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
            => args.Cancel = AskToDiscardChanges();

        /// <summary>
        /// Called as the user closes the window. With an edited snippet open, asks "Discard your changes?" as Cancel
        /// and Esc do, and returns true to keep the window open; Discard then closes it.
        /// </summary>
        internal bool AskToDiscardBeforeClosing()
        {
            _closeWindowOnDiscard = _isSnippetDialogOpen && AskToDiscardChanges();
            return _closeWindowOnDiscard;
        }

        /// <summary>Shows "Discard your changes?", with Keep editing focused, if the snippet has unsaved changes; returns whether it did.</summary>
        private bool AskToDiscardChanges()
        {
            // A close means discard the pending flyout edit, not light-dismiss-commit it.
            CancelPromptEdit();
            if (_allowDialogClose || !_originalSnippet.HasChanges(TriggerBox.Text, _replacementEditor.Text))
            {
                return false;
            }

            ShowDiscardWarning = true;
            FocusWhenShown(KeepEditingButton, DiscardWarning, () => Announce(DiscardWarning, DiscardWarning.Title, "textExpanderDiscardWarning"));
            return true;
        }

        private void KeepEditing_Click(object sender, RoutedEventArgs e)
        {
            ShowDiscardWarning = false;
            _closeWindowOnDiscard = false;

            // Back to whichever field the user was working in.
            (_lastEditedField ?? TriggerBox).Focus(FocusState.Programmatic);
        }

        private void SnippetField_GotFocus(object sender, RoutedEventArgs e) => _lastEditedField = (Control)sender;

        private void DiscardChanges_Click(object sender, RoutedEventArgs e)
        {
            _allowDialogClose = true;
            SnippetDialog.Hide();
            if (_closeWindowOnDiscard)
            {
                // The window was being closed and waited for this answer.
                App.EditorWindow?.Close();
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

        private static void Announce(TextBlock status, string activityId) => Announce(status, status.Text, activityId);

        private static void Announce(UIElement element, string text, string activityId)
        {
            var peer = FrameworkElementAutomationPeer.FromElement(element)
                ?? FrameworkElementAutomationPeer.CreatePeerForElement(element);
            peer?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted,
                AutomationNotificationProcessing.ImportantMostRecent,
                text,
                activityId);
        }

        private void FocusAfterLayout(Control control)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => control.Focus(FocusState.Programmatic));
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
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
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

        /// <summary>
        /// Moves the snippets to a file picked in the Save dialog: Windows asks before replacing a file, and one that has
        /// snippets of its own then asks whether to use them instead.
        /// </summary>
        private async void MoveSnippets_Click(object sender, RoutedEventArgs e)
        {
            SnippetFolderFlyout.Hide();
            await RunExclusiveDialogAsync(async () =>
            {
                if (App.EditorWindow == null)
                {
                    return;
                }

                var picker = new FileSavePicker(EditorWindowId())
                {
                    SuggestedFileName = Path.GetFileName(ViewModel.SnippetsFilePath),
                    DefaultFileExtension = SnippetsFileExtension,
                };
                picker.FileTypeChoices.Add(ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_SnippetFile_FileType"), new List<string> { SnippetsFileExtension });
                if (ViewModel.SnippetsPickerFolder is string folder && Directory.Exists(folder))
                {
                    picker.SuggestedFolder = folder;
                }
                else
                {
                    picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                }

                string path = (await picker.PickSaveFileAsync())?.Path;
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                TextExpanderFileConflictChoice choice = TextExpanderFileConflictChoice.ReplaceFile;
                if (ViewModel.FileHasSnippets(path))
                {
                    TextExpanderFileConflictChoice? selected = await ConfirmFileHasSnippetsAsync(path);
                    if (!selected.HasValue)
                    {
                        return;
                    }

                    choice = selected.Value;
                }

                string error = ViewModel.MoveSnippetsTo(path, choice, out string status);
                if (error != null)
                {
                    await ShowStorageErrorAsync(error);
                    return;
                }

                // Moving onto the database already in use changes nothing, so the status bar stays as it was.
                if (status != null)
                {
                    SetSnippetStatus(status, "textExpanderSnippetStorageChanged");
                }
            });
        }

        /// <summary>
        /// Uses a snippets file picked in the Open dialog, from the flyout or the error bar. A file that isn't one says so,
        /// and Choose a different file opens the dialog again.
        /// </summary>
        private async void UseSnippetsFile_Click(object sender, RoutedEventArgs e)
        {
            SnippetFolderFlyout.Hide();
            await RunExclusiveDialogAsync(async () =>
            {
                if (App.EditorWindow == null)
                {
                    return;
                }

                while (true)
                {
                    var picker = new FileOpenPicker(EditorWindowId());
                    picker.FileTypeChoices.Add(ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_SnippetFile_FileType"), new List<string> { SnippetsFileExtension });
                    if (ViewModel.SnippetsPickerFolder is string folder && Directory.Exists(folder))
                    {
                        picker.SuggestedFolder = folder;
                    }
                    else
                    {
                        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                    }

                    string path = (await picker.PickSingleFileAsync())?.Path;
                    if (string.IsNullOrEmpty(path))
                    {
                        return;
                    }

                    string error = ViewModel.UseSnippetsFile(path, out string status);
                    if (error == null)
                    {
                        SetSnippetStatus(status, "textExpanderSnippetStorageChanged");
                        return;
                    }

                    var resources = ResourceLoaderInstance.ResourceLoader;
                    if (error != string.Format(CultureInfo.CurrentCulture, resources.GetString("TextExpander_SnippetFile_NotSnippets"), Path.GetFileName(path)))
                    {
                        await ShowStorageErrorAsync(error);
                        return;
                    }

                    if (XamlRoot == null)
                    {
                        return;
                    }

                    var refused = new ContentDialog
                    {
                        XamlRoot = XamlRoot,
                        Title = error,
                        PrimaryButtonText = resources.GetString("TextExpander_SnippetFile_ChooseDifferent"),
                        CloseButtonText = resources.GetString("TextExpander_Dialog_Close"),
                        DefaultButton = ContentDialogButton.Primary,
                    };
                    if (await refused.ShowAsync() != ContentDialogResult.Primary)
                    {
                        return;
                    }
                }
            });
        }

        /// <summary>Asks whether to use the snippets already in the file at <paramref name="path"/> or replace them; null for Cancel, the default. Caller must hold <see cref="RunExclusiveDialogAsync"/>.</summary>
        private async Task<TextExpanderFileConflictChoice?> ConfirmFileHasSnippetsAsync(string path)
        {
            if (XamlRoot == null)
            {
                return null;
            }

            var resources = ResourceLoaderInstance.ResourceLoader;
            var confirm = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = resources.GetString("TextExpander_SnippetFile_Conflict_Title"),
                Content = new TextBlock
                {
                    Text = string.Format(CultureInfo.CurrentCulture, resources.GetString("TextExpander_SnippetFile_Conflict_Message"), Path.GetFileName(path)),
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = resources.GetString("TextExpander_SnippetFile_Conflict_Use"),
                SecondaryButtonText = resources.GetString("TextExpander_SnippetFile_Conflict_Replace"),
                CloseButtonText = resources.GetString("TextExpander_Dialog_Cancel"),
                DefaultButton = ContentDialogButton.Close,
            };

            return await confirm.ShowAsync() switch
            {
                ContentDialogResult.Primary => TextExpanderFileConflictChoice.UseFile,
                ContentDialogResult.Secondary => TextExpanderFileConflictChoice.ReplaceFile,
                _ => null,
            };
        }

        private static Microsoft.UI.WindowId EditorWindowId()
            => Microsoft.UI.Win32Interop.GetWindowIdFromWindow(WinRT.Interop.WindowNative.GetWindowHandle(App.EditorWindow));

        /// <summary>
        /// Shows the sync advice's steps under its heading: a numbered list, which a screen reader reads as "1 of 2", or
        /// one sentence. Each step's button name is bold.
        /// </summary>
        private void ShowSyncAdvice()
        {
            IReadOnlyList<TextExpanderSyncStep> steps = ViewModel.SyncSteps;
            SyncStepList.Children.Clear();
            for (int i = 0; i < steps.Count; i++)
            {
                var sentence = new Paragraph();
                sentence.Inlines.Add(new Run { Text = steps[i].Before });
                sentence.Inlines.Add(new Run { Text = steps[i].Button, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                sentence.Inlines.Add(new Run { Text = steps[i].After });
                var text = new RichTextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = false };
                text.Blocks.Add(sentence);
                if (steps.Count == 1)
                {
                    SyncStepList.Children.Add(text);
                    continue;
                }

                AutomationProperties.SetAutomationControlType(text, AutomationControlType.ListItem);
                AutomationProperties.SetPositionInSet(text, i + 1);
                AutomationProperties.SetSizeOfSet(text, steps.Count);
                var number = new TextBlock { Text = (i + 1).ToString(CultureInfo.CurrentCulture) + ".", Width = 20 };
                AutomationProperties.SetAccessibilityView(number, AccessibilityView.Raw);
                Grid.SetColumn(text, 1);
                var item = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
                item.Children.Add(number);
                item.Children.Add(text);
                SyncStepList.Children.Add(item);
            }
        }

        /// <summary>Shows a storage error dialog. Caller must hold <see cref="RunExclusiveDialogAsync"/>.</summary>
        private async Task ShowStorageErrorAsync(string error)
        {
            if (XamlRoot == null)
            {
                return;
            }

            var resources = ResourceLoaderInstance.ResourceLoader;
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = resources.GetString("TextExpander_SnippetFolder_Error_Title"),
                Content = error,
                CloseButtonText = resources.GetString("TextExpander_Dialog_Close"),
                DefaultButton = ContentDialogButton.Close,
            };
            await dialog.ShowAsync();
        }

        private void SnippetField_Changed(object sender, TextChangedEventArgs e) => Validate();

        private void Validate()
        {
            string trigger = TriggerBox.Text ?? string.Empty;
            string replacement = _replacementEditor.Text;

            UpdateCursorVariableMenu(replacement);
            ShowPreview(replacement);
            ShowNearMiss(replacement);
            ShowHistoryNote(replacement);

            // Only an existing snippet's ID can name a different entry after a reload. A new one is checked
            // against the reloaded file below, so its Save stays available.
            if (_isSnippetDialogOpen && _editingId.HasValue && _editingRevision != ViewModel.SnippetRevision)
            {
                SnippetProblem = ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_EditorFileChanged");
                IsSnippetValid = false;
                IsTriggerInvalid = false;
                return;
            }

            // Quiet while the dialog is still empty, but once there's text a missing trigger
            // says why Save is off.
            string problem = ViewModel.ValidateSnippet(_editingId, trigger);
            SnippetProblem = trigger.Length == 0 && replacement.Length == 0 ? null : problem;
            IsSnippetValid = problem == null;

            // The trigger is what's wrong when it breaks a rule, or when it's taken; any other problem is the file's.
            IsTriggerInvalid = HasSnippetProblem && (!SnippetFile.IsValidTrigger(trigger, out _) || !ViewModel.HasSnippetError);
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

        private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args) => FitSnippetDialog();

        /// <summary>Sizes the dialog's content as Keyboard Manager's, 760 wide, or as wide as the window leaves room for.</summary>
        private void FitSnippetDialog()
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

            if (_isSnippetDialogOpen && !string.Equals(NearMissText.Text, _nearMissAnnounced, StringComparison.Ordinal))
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
                if (_isSnippetDialogOpen && _nearMiss != null && !string.Equals(text, _nearMissAnnounced, StringComparison.Ordinal))
                {
                    // A hint, so it doesn't cut off what's being read.
                    _nearMissAnnounced = text;
                    var peer = FrameworkElementAutomationPeer.FromElement(NearMissText) ?? FrameworkElementAutomationPeer.CreatePeerForElement(NearMissText);
                    peer?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, "textExpanderNearMiss");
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
            if (note != null && !wasShown && _isSnippetDialogOpen)
            {
                var peer = FrameworkElementAutomationPeer.FromElement(HistoryOffText) ?? FrameworkElementAutomationPeer.CreatePeerForElement(HistoryOffText);
                peer?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, note, "textExpanderHistoryOff");
            }
        }

        /// <summary>Windows says clipboard history was turned on or off, maybe from the link here: the notes follow.</summary>
        private void ClipboardHistory_EnabledChanged(object sender, object e)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                _clipboardHistory = TextExpanderClipboardHistory.Read();
                if (_isSnippetDialogOpen)
                {
                    ShowHistoryNote(_replacementEditor.Text);
                }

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
