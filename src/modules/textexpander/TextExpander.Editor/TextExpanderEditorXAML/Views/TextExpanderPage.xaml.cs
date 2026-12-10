// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Microsoft.PowerToys.Settings.UI.Library;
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
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.Storage.Pickers;
using Windows.Foundation;

namespace Microsoft.PowerToys.TextExpander.Editor.Views
{
    public sealed partial class TextExpanderPage : Page
    {
        private const string SnippetsFileExtension = ".json";

        private bool _isDialogOrPickerOpen;
        private MenuFlyout _rowMenu;
        private SnippetEditDialog _snippetDialog;

        public TextExpanderPage()
        {
            var settingsUtils = new TextExpanderSettingsUtils();
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            bool isElevated = new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            ViewModel = new TextExpanderViewModel(settingsUtils, isElevated);
            this.InitializeComponent();

            // An InfoBar announces itself as it opens only if it already has an automation peer, which nothing
            // makes for a collapsed one, so these get theirs now.
            FrameworkElementAutomationPeer.CreatePeerForElement(SnippetErrorBar);
            FrameworkElementAutomationPeer.CreatePeerForElement(SnippetStatus);

            // The title bar shows the window's icon, copied beside this app as PowerToys.TextExpander.ico.
            AppTitleBar.Title = ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_EditorTitle");
            string icon = Path.Combine(AppContext.BaseDirectory, "PowerToys.TextExpander.ico");
            if (File.Exists(icon))
            {
                AppTitleBar.IconSource = new ImageIconSource { ImageSource = new BitmapImage(new Uri(icon)) };
            }

            var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

            // While shown, the list picks up the starter snippets the engine writes when it first starts.
            Loaded += (_, _) =>
            {
                ViewModel.Dispatch = action => dispatcher.TryEnqueue(() => action());
                ViewModel.WatchSettings();
            };
            Unloaded += (_, _) =>
            {
                ViewModel.Dispose();
                _snippetDialog?.OnHostUnloaded();
            };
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
            };
        }

        private TextExpanderViewModel ViewModel { get; set; }

        internal static void Announce(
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

        /// <summary>
        /// Called as the user closes the window. With an edited snippet open, asks "Discard your changes?" as Cancel
        /// and Esc do, and returns true to keep the window open; Discard then closes it.
        /// </summary>
        internal bool AskToDiscardBeforeClosing()
            => _snippetDialog?.AskToDiscardBeforeClosing() == true;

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
        /// Gets the snippet an item in a row's menu stands for. A menu isn't in the list's tree, so each item carries
        /// its row's snippet in Tag="{x:Bind}", which stays current as the list reuses its rows.
        /// </summary>
        private static TextExpanderSnippetViewModel GetSnippetFromSender(object sender)
            => (sender as FrameworkElement)?.Tag as TextExpanderSnippetViewModel;

        private static Microsoft.UI.WindowId EditorWindowId()
            => Microsoft.UI.Win32Interop.GetWindowIdFromWindow(WinRT.Interop.WindowNative.GetWindowHandle(App.EditorWindow));

        private async void AddSnippet_Click(object sender, RoutedEventArgs e)
        {
            await ShowSnippetDialogAsync(null, string.Empty, string.Empty);
        }

        private async void StarterSnippet_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: string trigger })
            {
                return;
            }

            var resources = ResourceLoaderInstance.ResourceLoader;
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
            bool hadError = ViewModel.HasSnippetError;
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
            else if (hadError)
            {
                // The error bar announces itself only as it opens, and a failed Retry leaves it open.
                Announce(SnippetErrorBar, ViewModel.SnippetError, "textExpanderSnippetError");
            }
        }

        private async void OpenSnippetsFile_Click(object sender, RoutedEventArgs e)
        {
            SnippetFolderFlyout.Hide();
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
            await EditSnippetAsync(e.ClickedItem as TextExpanderSnippetViewModel);
        }

        private Task RunRowActionAsync(TextExpanderSnippetViewModel row, Func<TextExpanderSnippetViewModel, Task> action)
            => RunExclusiveDialogAsync(async () =>
            {
                string problem = ViewModel.ValidateRow(row);
                if (problem != null)
                {
                    await ShowErrorCoreAsync(problem);
                    return;
                }

                await action(row);
            });

        private async void EditSnippet_Click(object sender, RoutedEventArgs e)
            => await EditSnippetAsync(GetSnippetFromSender(sender));

        private Task EditSnippetAsync(TextExpanderSnippetViewModel row)
            => RunRowActionAsync(row, snippet => ShowSnippetDialogCoreAsync(snippet.Id, snippet.Trigger, snippet.Replacement));

        private async void DuplicateSnippet_Click(object sender, RoutedEventArgs e)
            => await DuplicateSnippetAsync(GetSnippetFromSender(sender));

        // The copy opens in the editor with a suggested trigger; nothing is written until Save.
        private Task DuplicateSnippetAsync(TextExpanderSnippetViewModel row)
            => RunRowActionAsync(row, snippet => ShowSnippetDialogCoreAsync(null, ViewModel.SuggestDuplicateTrigger(snippet.Id) ?? string.Empty, snippet.Replacement));

        private async void DeleteSnippet_Click(object sender, RoutedEventArgs e)
            => await DeleteSnippetAsync(GetSnippetFromSender(sender));

        private Task DeleteSnippetAsync(TextExpanderSnippetViewModel row)
            => RunRowActionAsync(row, async snippet =>
            {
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

        /// <summary>Keeps the More options menu that is opening, which a reload then hides.</summary>
        private void RowMenu_Opening(object sender, object e) => _rowMenu = (MenuFlyout)sender;

        private async Task ShowSnippetDialogAsync(int? id, string trigger, string replacement)
        {
            await RunExclusiveDialogAsync(() => ShowSnippetDialogCoreAsync(id, trigger, replacement));
        }

        private async Task ShowSnippetDialogCoreAsync(int? id, string trigger, string replacement)
        {
            SetSnippetStatus(string.Empty);
            _snippetDialog ??= new SnippetEditDialog(ViewModel);
            if (await _snippetDialog.ShowEditAsync(XamlRoot, id, trigger, replacement) is int saved)
            {
                AnnounceSnippetChange("TextExpander_SnippetSaved");

                // On the row of the snippet just saved: edited, added or duplicated.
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

                bool useExisting = false;
                if (ViewModel.FileHasSnippets(path))
                {
                    ContentDialogResult selected = await ConfirmFileHasSnippetsAsync(path);
                    if (selected == ContentDialogResult.Primary)
                    {
                        useExisting = true;
                    }
                    else if (selected != ContentDialogResult.Secondary)
                    {
                        return;
                    }
                }

                string error = useExisting
                    ? ViewModel.UseSnippetsFile(path, out string status)
                    : ViewModel.MoveSnippetsTo(path, out status);
                if (error != null)
                {
                    await ShowErrorCoreAsync(error, "TextExpander_SnippetFolder_Error_Title", "TextExpander_Dialog_Close");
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

                    string error = ViewModel.UseSnippetsFile(path, out string status, out bool notSnippetsFile);
                    if (error == null)
                    {
                        SetSnippetStatus(status, "textExpanderSnippetStorageChanged");
                        return;
                    }

                    var resources = ResourceLoaderInstance.ResourceLoader;
                    if (!notSnippetsFile)
                    {
                        await ShowErrorCoreAsync(error, "TextExpander_SnippetFolder_Error_Title", "TextExpander_Dialog_Close");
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

        /// <summary>Asks whether to use the snippets already in the file at <paramref name="path"/> (Primary) or replace them (Secondary); None for Cancel, the default. Caller must hold <see cref="RunExclusiveDialogAsync"/>.</summary>
        private async Task<ContentDialogResult> ConfirmFileHasSnippetsAsync(string path)
        {
            if (XamlRoot == null)
            {
                return ContentDialogResult.None;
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

            return await confirm.ShowAsync();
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

        /// <summary>
        /// Serializes all ContentDialog and file picker flows on the UI thread so WinUI never throws 0x80000019
        /// when two dialogs compete for the same XamlRoot.
        /// </summary>
        private async Task RunExclusiveDialogAsync(Func<Task> action)
        {
            if (_isDialogOrPickerOpen || XamlRoot == null || !ViewModel.CanEditSnippets)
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

        private async Task ShowErrorCoreAsync(
            string message,
            string titleResourceKey = "TextExpander_SaveSnippetsErrorDialog_Title",
            string closeButtonResourceKey = "TextExpander_SaveSnippetsErrorDialog_CloseButtonText")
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
                CloseButtonText = resourceLoader.GetString(closeButtonResourceKey),
                DefaultButton = ContentDialogButton.Close,
            };

            await dialog.ShowAsync();
        }
    }
}
