// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.Windows.Storage.Pickers;
using WinRT.Interop;

namespace Microsoft.PowerToys.TextExpander.Editor.Views
{
    public sealed partial class TextExpanderPage
    {
        private static WindowId EditorWindowId()
            => Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(App.EditorWindow));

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

                    UseSnippetsResult result = ViewModel.UseSnippetsFile(path);
                    switch (result.Outcome)
                    {
                        case UseSnippetsOutcome.Success:
                            SetSnippetStatus(result.Status, "textExpanderSnippetStorageChanged");
                            return;

                        case UseSnippetsOutcome.Failed:
                            await ShowStorageErrorAsync(result.Error);
                            return;

                        case UseSnippetsOutcome.NotSnippetsFile:
                            break;
                    }

                    if (XamlRoot == null)
                    {
                        return;
                    }

                    var resources = ResourceLoaderInstance.ResourceLoader;
                    var refused = new ContentDialog
                    {
                        XamlRoot = XamlRoot,
                        Title = result.Error,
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
                sentence.Inlines.Add(new Run { Text = steps[i].Button, FontWeight = FontWeights.SemiBold });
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
    }
}
