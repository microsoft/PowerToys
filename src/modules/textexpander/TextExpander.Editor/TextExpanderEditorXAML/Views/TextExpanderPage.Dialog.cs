// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.PowerToys.TextExpander.Editor.Views
{
    public sealed partial class TextExpanderPage
    {
        /// <summary>
        /// Called as the user closes the window. With an edited snippet open, asks "Discard your changes?" as Cancel
        /// and Esc do, and returns true to keep the window open; Discard then closes it.
        /// </summary>
        internal bool AskToDiscardBeforeClosing()
        {
            _closeWindowOnDiscard = _isSnippetDialogOpen && AskToDiscardChanges();
            return _closeWindowOnDiscard;
        }

        private async Task ShowSnippetDialogAsync(int? id, string trigger, string replacement)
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
                CancelClipboardEdit();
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
                    CancelClipboardEdit();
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
            if (!TryCommitPromptEdit(hideFlyout: true))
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

        /// <summary>Shows "Discard your changes?", with Keep editing focused, if the snippet has unsaved changes; returns whether it did.</summary>
        private bool AskToDiscardChanges()
        {
            // A close means discard the pending flyout edit, not light-dismiss-commit it.
            CancelPromptEdit();
            CancelClipboardEdit();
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

            double lineHeight = PreviewLineHeight * Math.Max(1.0, _uiSettings.TextScaleFactor);
            double rest = SnippetDialogContent.ActualHeight - SnippetPreviewText.ActualHeight;
            SnippetPreviewText.MaxLines = double.IsNaN(_dialogRoom) ? 8 : Math.Clamp((int)((_dialogRoom - rest) / lineHeight), 1, 8);
        }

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

        private DispatcherQueueTimer CreateNearMissTimer()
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
                    Announce(NearMissText, text, "textExpanderNearMiss", AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent);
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
                Announce(HistoryOffText, note, "textExpanderHistoryOff", AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent);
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
                Process.Start(new ProcessStartInfo(TextExpanderClipboardHistory.SettingsUri) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                Logger.LogWarning($"Could not open the clipboard page of Windows Settings: {ex.Message}");
            }
        }
    }
}
