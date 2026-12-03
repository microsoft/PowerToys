// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.WinUI.Controls;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace Microsoft.PowerToys.TextExpander.Editor.Views
{
    public sealed partial class TextExpanderPage
    {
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
                var line = new WrapPanel { HorizontalSpacing = 4, VerticalSpacing = 4 };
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

            try
            {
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
            catch (Exception ex) when (ex is ArgumentException or COMException or InvalidOperationException)
            {
                CancelClipboardEdit();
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
                    var whyRun = new Run { Text = "  " + why };
                    BindingOperations.SetBinding(
                        whyRun,
                        TextElement.ForegroundProperty,
                        new Binding { Source = ClipboardCountsHeading, Path = new PropertyPath(nameof(TextBlock.Foreground)) });
                    text.Inlines.Add(whyRun);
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
            if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                CancelClipboardEdit();
            }
            else if (e.Key == VirtualKey.Enter && e.OriginalSource is not (ButtonBase or ComboBox or ComboBoxItem))
            {
                // A button or link gets its own Enter, and a list opens with it.
                e.Handled = true;
                CommitClipboardEdit();
            }
        }

        private void ClipboardUpdate_Click(object sender, RoutedEventArgs e) => CommitClipboardEdit();

        private void ClipboardCancel_Click(object sender, RoutedEventArgs e) => CancelClipboardEdit();

        /// <summary>Puts the variable the panel makes in place of the one it was opened on, as one undo step.</summary>
        private void CommitClipboardEdit()
        {
            if (_clipboardEdit is { } edit)
            {
                _clipboardEdit = null;
                _replacementEditor.ReplaceVariable(edit.Start, edit.End, edit.Token, ReadClipboardChoices().ToToken());
            }

            if (ClipboardFlyout.IsOpen)
            {
                ClipboardFlyout.Hide();
            }
        }

        private void CancelClipboardEdit(bool hideFlyout = true)
        {
            if (_clipboardEdit == null && (!hideFlyout || !ClipboardFlyout.IsOpen))
            {
                return;
            }

            _clipboardEdit = null;
            if (hideFlyout && ClipboardFlyout.IsOpen)
            {
                ClipboardFlyout.Hide();
            }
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

                if (!string.Equals(_replacementEditor.Text, session.OriginalText, StringComparison.Ordinal))
                {
                    CancelPromptEdit();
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
            if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                CancelPromptEdit();
            }
            else if (e.Key == VirtualKey.Enter && e.OriginalSource is not Button)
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
            if (_promptFlyoutCloseIntent != PromptFlyoutCloseIntent.None || _promptEditSession == null)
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
            if (_promptEditSession != null)
            {
                CancelPromptEdit(hideFlyout: false);
            }

            _promptFlyoutCloseIntent = PromptFlyoutCloseIntent.None;
            FocusAfterLayout(ReplacementBox);
        }

        private bool TryCommitPromptEdit(bool hideFlyout)
        {
            if (_promptEditSession == null)
            {
                return true;
            }

            TextExpanderPromptEditSession session = _promptEditSession;
            if (!string.Equals(_replacementEditor.Text, session.OriginalText, StringComparison.Ordinal))
            {
                CancelPromptEdit(hideFlyout);
                return true;
            }

            TextExpanderPromptEditDecision decision = session.Resolve(
                PromptQuestionBox.Text,
                PromptRequired.IsOn);
            if (decision.Kind == TextExpanderPromptEditDecisionKind.KeepOpen)
            {
                ShowPromptValidation(decision.Error, refocus: true);
                return false;
            }

            _promptEditSession = null;
            _promptFlyoutCloseIntent = PromptFlyoutCloseIntent.Commit;
            ClearPromptValidation();

            if (session.IsNew)
            {
                _replacementEditor.InsertVariableAt(decision.Token, session.ReplaceStart, session.ReplaceEnd, selectEditablePart: false);
            }
            else if (!string.Equals(decision.Token, session.OriginalToken, StringComparison.Ordinal))
            {
                _replacementEditor.ReplaceVariable(session.ReplaceStart, session.ReplaceEnd, session.OriginalToken, decision.Token);
            }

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
                Announce(PromptQuestionError, message, "textExpanderPromptQuestionError");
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
    }
}
