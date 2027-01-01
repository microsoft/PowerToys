// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using FancyZonesEditor;
using ModernWpf;
using ModernWpf.Controls;

namespace UnitTestsFancyZonesEditor;

[TestClass]
[DoNotParallelize]
public class DialogFocusHelperTests
{
    private static readonly TimeSpan DispatcherTimeout = TimeSpan.FromSeconds(10);
    private static readonly string[] QuickKeyOptions = ["None", "1", "2"];

    [STATestMethod]
    public void EditDialog_EscapeKey_RestoresFocusToEditButton()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            var otherButton = new Button { Content = "Other" };
            var panel = new StackPanel();
            panel.Children.Add(editButton);
            panel.Children.Add(otherButton);
            window.Content = panel;

            PumpDispatcher(DispatcherPriority.Loaded);
            FocusElement(window, editButton);

            ContentDialog dialog = CreateTestDialog(window);
            dialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() => SendEscapeKey(window, dialog)));
            };

            ContentDialogResult result = WaitForTaskOnDispatcher(
                DialogFocusHelper.ShowDialogWithFocusRestoreAsync(dialog, editButton));

            Assert.AreEqual(ContentDialogResult.None, result);
            Assert.AreSame(editButton, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void EditDialog_CancelButton_RestoresFocusToEditButton()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            window.Content = editButton;

            PumpDispatcher(DispatcherPriority.Loaded);
            FocusElement(window, editButton);

            ContentDialog dialog = CreateTestDialog(window);
            dialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() =>
                    {
                        Button? cancelButton = FindDescendantButtonByName(dialog, "SecondaryButton");
                        Assert.IsNotNull(cancelButton, "Expected ContentDialog SecondaryButton template part.");
                        InvokeButton(cancelButton);
                    }));
            };

            ContentDialogResult result = WaitForTaskOnDispatcher(
                DialogFocusHelper.ShowDialogWithFocusRestoreAsync(dialog, editButton));

            Assert.AreEqual(ContentDialogResult.Secondary, result);
            Assert.AreSame(editButton, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void EditDialog_SaveButton_RestoresFocusToEditButton()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            window.Content = editButton;

            PumpDispatcher(DispatcherPriority.Loaded);
            FocusElement(window, editButton);

            ContentDialog dialog = CreateTestDialog(window);
            dialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() =>
                    {
                        Button? saveButton = FindDescendantButtonByName(dialog, "PrimaryButton");
                        Assert.IsNotNull(saveButton, "Expected ContentDialog PrimaryButton template part.");
                        InvokeButton(saveButton);
                    }));
            };

            ContentDialogResult result = WaitForTaskOnDispatcher(
                DialogFocusHelper.ShowDialogWithFocusRestoreAsync(dialog, editButton));

            Assert.AreEqual(ContentDialogResult.Primary, result);
            Assert.AreSame(editButton, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void EditDialog_ProgrammaticHide_RestoresFocusToEditButton()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            window.Content = editButton;

            PumpDispatcher(DispatcherPriority.Loaded);
            FocusElement(window, editButton);

            ContentDialog dialog = CreateTestDialog(window);
            dialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() => dialog.Hide()));
            };

            ContentDialogResult result = WaitForTaskOnDispatcher(
                DialogFocusHelper.ShowDialogWithFocusRestoreAsync(dialog, editButton));

            Assert.AreEqual(ContentDialogResult.None, result);
            Assert.AreSame(editButton, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void EditDialog_InTreeReusedDialog_RestoresFocusAcrossMultipleCards()
    {
        RunInOffScreenWindow(window =>
        {
            var items = new ObservableCollection<string> { "Focus", "Columns" };
            ModernWpf.Controls.GridView gridView = CreateLayoutGridView(items);
            ContentDialog inTreeDialog = CreateTestDialog(window);

            var rootGrid = new Grid();
            rootGrid.Children.Add(gridView);
            rootGrid.Children.Add(inTreeDialog);
            window.Content = rootGrid;

            PumpDispatcher(DispatcherPriority.Loaded);
            Assert.IsNotNull(inTreeDialog.Parent, "Expected in-tree ContentDialog to have a logical parent.");

            var cardA = gridView.ItemContainerGenerator.ContainerFromItem("Focus") as UIElement;
            var cardB = gridView.ItemContainerGenerator.ContainerFromItem("Columns") as UIElement;
            Assert.IsNotNull(cardA);
            Assert.IsNotNull(cardB);

            Button? editButtonA = FindDescendantButtonByName(cardA, "EditLayoutButton");
            Button? editButtonB = FindDescendantButtonByName(cardB, "EditLayoutButton");
            Assert.IsNotNull(editButtonA);
            Assert.IsNotNull(editButtonB);

            inTreeDialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() => SendEscapeKey(window, inTreeDialog)));
            };

            FocusElement(window, editButtonA);
            ContentDialogResult firstResult = WaitForTaskOnDispatcher(
                DialogFocusHelper.ShowDialogWithFocusRestoreAsync(inTreeDialog, editButtonA));

            Assert.AreEqual(ContentDialogResult.None, firstResult);
            Assert.AreSame(editButtonA, GetFocusedElement(window));

            FocusElement(window, editButtonB);
            ContentDialogResult secondResult = WaitForTaskOnDispatcher(
                DialogFocusHelper.ShowDialogWithFocusRestoreAsync(inTreeDialog, editButtonB));

            Assert.AreEqual(ContentDialogResult.None, secondResult);
            Assert.AreSame(editButtonB, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void IsSameOrDescendantOf_InTreeOpenContentDialog_RecognizesContentAndTemplateParts()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            var dialogTextBox = new TextBox { Text = "Columns" };
            var inTreeDialog = new ContentDialog
            {
                Owner = window,
                Title = "Edit layout",
                Content = dialogTextBox,
                PrimaryButtonText = "Save",
                SecondaryButtonText = "Cancel",
            };

            var rootGrid = new Grid();
            rootGrid.Children.Add(editButton);
            rootGrid.Children.Add(inTreeDialog);
            window.Content = rootGrid;

            PumpDispatcher(DispatcherPriority.Loaded);
            Assert.IsNotNull(inTreeDialog.Parent);

            bool? contentRecognized = null;
            bool? templateButtonRecognized = null;
            bool? outsideControlRecognized = null;

            inTreeDialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() =>
                    {
                        Button? secondaryButton = FindDescendantButtonByName(window, "SecondaryButton");
                        Assert.IsNotNull(secondaryButton, "Expected SecondaryButton inside open in-tree ContentDialog.");

                        contentRecognized = DialogFocusHelper.IsSameOrDescendantOf(dialogTextBox, inTreeDialog);
                        templateButtonRecognized = DialogFocusHelper.IsSameOrDescendantOf(secondaryButton, inTreeDialog);
                        outsideControlRecognized = DialogFocusHelper.IsSameOrDescendantOf(editButton, inTreeDialog);

                        inTreeDialog.Hide();
                    }));
            };

            WaitForTaskOnDispatcher(inTreeDialog.ShowAsync());

            Assert.AreEqual(true, contentRecognized, "Content child of an open in-tree ContentDialog should be recognized as its descendant.");
            Assert.AreEqual(true, templateButtonRecognized, "Template button inside an open in-tree ContentDialog should be recognized as its descendant.");
            Assert.AreEqual(false, outsideControlRecognized, "Sibling control outside the ContentDialog must not be recognized as its descendant.");
        });
    }

    [STATestMethod]
    public void EditDialog_InTreeComboBoxDropdown_EscapeClosesDropdownOnlyThenDialogAndRestoresFocus()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            var quickKeyComboBox = new ComboBox
            {
                ItemsSource = QuickKeyOptions,
                SelectedIndex = 0,
            };

            var inTreeDialog = new ContentDialog
            {
                Owner = window,
                Title = "Edit layout",
                Content = quickKeyComboBox,
                PrimaryButtonText = "Save",
                SecondaryButtonText = "Cancel",
            };

            var rootGrid = new Grid();
            rootGrid.Children.Add(editButton);
            rootGrid.Children.Add(inTreeDialog);
            window.Content = rootGrid;

            var tracker = new EscapeKeyTracker();
            ContentDialog? openedDialog = null;
            int closingEventsCount = 0;
            int hideDialogActions = 0;
            int closeWindowActions = 0;

            inTreeDialog.Opened += (_, _) => openedDialog = inTreeDialog;
            inTreeDialog.Closing += (_, _) => closingEventsCount++;
            inTreeDialog.Closed += (_, _) =>
            {
                if (openedDialog == inTreeDialog)
                {
                    openedDialog = null;
                }
            };

            window.Deactivated += (_, _) => tracker.Reset();
            window.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape && !e.IsRepeat)
                {
                    tracker.Reset();
                }
            };
            window.AddHandler(
                Keyboard.KeyDownEvent,
                new KeyEventHandler((_, e) =>
                {
                    if (e.Key == Key.Escape)
                    {
                        tracker.OnEscapeKeyDown(openedDialog != null, e.IsRepeat, e.Handled);
                    }
                }),
                handledEventsToo: true);
            window.KeyUp += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    switch (tracker.OnEscapeKeyUp(openedDialog != null))
                    {
                        case EscapeKeyTracker.EscapeKeyAction.HideDialog:
                            hideDialogActions++;
                            openedDialog?.Hide();
                            break;
                        case EscapeKeyTracker.EscapeKeyAction.CloseWindow:
                            closeWindowActions++;
                            break;
                        default:
                            break;
                    }
                }
            };

            PumpDispatcher(DispatcherPriority.Loaded);
            FocusElement(window, editButton);

            Task<ContentDialogResult>? dialogTask = null;
            bool firstEscapeLeftDialogOpen = false;
            bool firstEscapeClosedDropDown = false;
            int closingEventsAfterFirstEscape = -1;
            int hideActionsAfterFirstEscape = -1;

            inTreeDialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() =>
                    {
                        FocusElement(window, quickKeyComboBox);
                        quickKeyComboBox.IsDropDownOpen = true;
                        PumpDispatcher(DispatcherPriority.Loaded);
                        Assert.IsTrue(quickKeyComboBox.IsDropDownOpen, "Expected ComboBox dropdown to open.");

                        // First Esc: closes only the ComboBox dropdown; ContentDialog must stay open.
                        SendEscapePressAndRelease(window, quickKeyComboBox);
                        PumpDispatcher(DispatcherPriority.Background);

                        firstEscapeClosedDropDown = !quickKeyComboBox.IsDropDownOpen;
                        firstEscapeLeftDialogOpen = openedDialog == inTreeDialog && dialogTask != null && !dialogTask.IsCompleted;
                        closingEventsAfterFirstEscape = closingEventsCount;
                        hideActionsAfterFirstEscape = hideDialogActions;

                        // Second Esc: closes the ContentDialog without closing the window.
                        if (openedDialog == inTreeDialog && closingEventsCount == 0)
                        {
                            SendEscapePressAndRelease(window, quickKeyComboBox);
                        }
                    }));
            };

            dialogTask = DialogFocusHelper.ShowDialogWithFocusRestoreAsync(inTreeDialog, editButton);
            ContentDialogResult result = WaitForTaskOnDispatcher(dialogTask);

            Assert.IsTrue(firstEscapeClosedDropDown, "First Esc should close the ComboBox dropdown.");
            Assert.IsTrue(firstEscapeLeftDialogOpen, "First Esc closing the ComboBox dropdown must not close the ContentDialog.");
            Assert.AreEqual(0, closingEventsAfterFirstEscape, "First Esc closing the ComboBox dropdown must not initiate ContentDialog.Closing.");
            Assert.AreEqual(0, hideActionsAfterFirstEscape, "KeyUp after ComboBox-handled Esc must not dispatch HideDialog.");
            Assert.AreEqual(ContentDialogResult.None, result);
            Assert.IsNull(openedDialog);
            Assert.AreEqual(1, closingEventsCount, "Second Esc should close the ContentDialog once.");
            Assert.AreEqual(0, closeWindowActions, "Closing ContentDialog with Esc must not close the owner window.");
            Assert.AreSame(editButton, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void EditDialog_ClosingTailFocusMove_DoesNotStealFocusFromAnotherControl()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            var otherButton = new Button { Content = "Another Card" };
            var panel = new StackPanel();
            panel.Children.Add(editButton);
            panel.Children.Add(otherButton);
            window.Content = panel;

            PumpDispatcher(DispatcherPriority.Loaded);
            FocusElement(window, editButton);

            ContentDialog dialog = CreateTestDialog(window);
            Task<ContentDialogResult>? dialogTask = null;
            dialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() =>
                    {
                        SendEscapeKey(window, dialog);
                        if (dialogTask != null && !dialogTask.IsCompleted)
                        {
                            FocusElement(window, otherButton);
                        }
                    }));
            };
            dialog.Closed += (_, _) =>
            {
                if (!ReferenceEquals(GetFocusedElement(window), otherButton))
                {
                    FocusElement(window, otherButton);
                }
            };

            dialogTask = DialogFocusHelper.ShowDialogWithFocusRestoreAsync(dialog, editButton);
            ContentDialogResult result = WaitForTaskOnDispatcher(dialogTask);

            Assert.AreEqual(ContentDialogResult.None, result);
            Assert.AreSame(otherButton, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void EditDialog_UiaInvokeWithoutPriorKeyboardFocus_RestoresFocusToEditButton()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            var otherButton = new Button { Content = "Other" };
            var panel = new StackPanel();
            panel.Children.Add(editButton);
            panel.Children.Add(otherButton);
            window.Content = panel;

            PumpDispatcher(DispatcherPriority.Loaded);
            FocusElement(window, otherButton);

            ContentDialog dialog = CreateTestDialog(window);
            dialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() => SendEscapeKey(window, dialog)));
            };

            UIElement? resolvedTrigger = null;
            Task<ContentDialogResult>? dialogTask = null;

            editButton.Click += (sender, _) =>
            {
                resolvedTrigger = DialogFocusHelper.ResolveTriggerElement(sender, GetFocusedElement(window));
                dialogTask = DialogFocusHelper.ShowDialogWithFocusRestoreAsync(dialog, resolvedTrigger);
            };

            InvokeButton(editButton);
            PumpDispatcher(DispatcherPriority.Input);

            Assert.AreSame(editButton, resolvedTrigger);
            Assert.IsNotNull(dialogTask);

            ContentDialogResult result = WaitForTaskOnDispatcher(dialogTask);

            Assert.AreEqual(ContentDialogResult.None, result);
            Assert.AreSame(editButton, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void ContextMenuEdit_RestoresFocusToPlacementTarget_AndHandlesClearedPlacementTarget()
    {
        RunInOffScreenWindow(window =>
        {
            var items = new ObservableCollection<string> { "Focus", "Columns" };
            ModernWpf.Controls.GridView gridView = CreateLayoutGridView(items);
            var otherButton = new Button { Content = "Other" };

            var panel = new StackPanel();
            panel.Children.Add(gridView);
            panel.Children.Add(otherButton);
            window.Content = panel;

            PumpDispatcher(DispatcherPriority.Loaded);

            var cardContainer = gridView.ItemContainerGenerator.ContainerFromItem("Columns") as UIElement;
            Assert.IsNotNull(cardContainer);

            Button? cardEditButton = FindDescendantButtonByName(cardContainer, "EditLayoutButton");
            Assert.IsNotNull(cardEditButton);

            var editMenuItem = new MenuItem { Header = "Edit" };
            var contextMenu = new ContextMenu
            {
                PlacementTarget = cardContainer,
            };
            contextMenu.Items.Add(editMenuItem);

            // Right-click / unrelated focus: resolves to the card container and restores focus after Esc.
            UIElement? rightClickTrigger = DialogFocusHelper.ResolveTriggerElement(
                editMenuItem,
                currentFocusedElement: null,
                fallbackContainerResolver: () => DialogFocusHelper.FindLayoutFocusTarget(window, "Columns", preferEditButton: false));
            Assert.AreSame(cardContainer, rightClickTrigger);

            // Shift+F10 while EditLayoutButton inside the card has focus: preserves focus on the child button.
            UIElement? keyboardMenuTrigger = DialogFocusHelper.ResolveTriggerElement(
                editMenuItem,
                currentFocusedElement: cardEditButton,
                fallbackContainerResolver: () => DialogFocusHelper.FindLayoutFocusTarget(window, "Columns", preferEditButton: false));
            Assert.AreSame(cardEditButton, keyboardMenuTrigger);

            // PlacementTarget cleared before MenuItem.Click dispatches: falls back to the model's container.
            contextMenu.PlacementTarget = null;
            UIElement? clearedPlacementTrigger = DialogFocusHelper.ResolveTriggerElement(
                editMenuItem,
                currentFocusedElement: null,
                fallbackContainerResolver: () => DialogFocusHelper.FindLayoutFocusTarget(window, "Columns", preferEditButton: false));
            Assert.AreSame(cardContainer, clearedPlacementTrigger);

            FocusElement(window, otherButton);

            ContentDialog dialog = CreateTestDialog(window);
            dialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() => SendEscapeKey(window, dialog)));
            };

            ContentDialogResult result = WaitForTaskOnDispatcher(
                DialogFocusHelper.ShowDialogWithFocusRestoreAsync(dialog, clearedPlacementTrigger));

            Assert.AreEqual(ContentDialogResult.None, result);
            Assert.AreSame(cardContainer, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void ResolveTriggerElement_RejectsContextMenuFocus_AndPrefersFallbackOverUnrelatedFocus()
    {
        RunInOffScreenWindow(window =>
        {
            var cardButton = new Button { Content = "Card" };
            var unrelatedButton = new Button { Content = "Unrelated" };
            var nonFocusableSender = new Border
            {
                Width = 40,
                Height = 20,
                Focusable = false,
            };

            var panel = new StackPanel();
            panel.Children.Add(cardButton);
            panel.Children.Add(unrelatedButton);
            panel.Children.Add(nonFocusableSender);
            window.Content = panel;

            PumpDispatcher(DispatcherPriority.Loaded);

            var editMenuItem = new MenuItem { Header = "Edit" };
            var otherMenuItem = new MenuItem { Header = "Delete" };
            var contextMenu = new ContextMenu
            {
                PlacementTarget = nonFocusableSender,
                StaysOpen = true,
            };
            contextMenu.Items.Add(editMenuItem);
            contextMenu.Items.Add(otherMenuItem);

            try
            {
                contextMenu.IsOpen = true;
                PumpDispatcher(DispatcherPriority.Loaded);

                Assert.IsTrue(
                    DialogFocusHelper.CanReceiveKeyboardFocus(otherMenuItem),
                    "Expected open ContextMenu item to be loaded and focusable so IsInsideContextMenu is exercised.");

                // ContextMenu item focused inside the open menu must be rejected by IsInsideContextMenu.
                UIElement? menuFocusedResult = DialogFocusHelper.ResolveTriggerElement(
                    editMenuItem,
                    currentFocusedElement: otherMenuItem,
                    fallbackContainerResolver: () => null);
                Assert.IsNull(menuFocusedResult);

                // Non-MenuItem branch must also reject a focusable element inside an open ContextMenu.
                UIElement? nonMenuContextMenuFocusedResult = DialogFocusHelper.ResolveTriggerElement(
                    nonFocusableSender,
                    currentFocusedElement: otherMenuItem,
                    fallbackContainerResolver: () => null);
                Assert.IsNull(nonMenuContextMenuFocusedResult);
            }
            finally
            {
                contextMenu.IsOpen = false;
                PumpDispatcher(DispatcherPriority.Background);
            }

            // Non-MenuItem non-focusable sender consults fallbackContainerResolver before unrelated focus.
            UIElement? fallbackPreferredResult = DialogFocusHelper.ResolveTriggerElement(
                nonFocusableSender,
                currentFocusedElement: unrelatedButton,
                fallbackContainerResolver: () => cardButton);
            Assert.AreSame(cardButton, fallbackPreferredResult);

            // Without a focusable fallback, falls back to currentFocusedElement.
            UIElement? unrelatedFallbackResult = DialogFocusHelper.ResolveTriggerElement(
                nonFocusableSender,
                currentFocusedElement: unrelatedButton,
                fallbackContainerResolver: () => null);
            Assert.AreSame(unrelatedButton, unrelatedFallbackResult);
        });
    }

    [STATestMethod]
    public void EditDialog_SuppressedRestore_DoesNotStealFocusOnTransition()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            window.Content = editButton;

            PumpDispatcher(DispatcherPriority.Loaded);
            FocusElement(window, editButton);

            bool shouldRestoreInvoked = false;
            ContentDialog dialog = CreateTestDialog(window);
            dialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() => SendEscapeKey(window, dialog)));
            };
            dialog.Closed += (_, _) =>
            {
                // Clear focus right before ShowAsync() completes so HasFocusMovedToAnotherLiveControl
                // is false and only shouldRestoreFocus prevents TryRestoreFocus from restoring editButton.
                Keyboard.ClearFocus();
                FocusManager.SetFocusedElement(window, null);
            };

            ContentDialogResult result = WaitForTaskOnDispatcher(
                DialogFocusHelper.ShowDialogWithFocusRestoreAsync(
                    dialog,
                    editButton,
                    shouldRestoreFocus: () =>
                    {
                        shouldRestoreInvoked = true;
                        return false;
                    }));

            Assert.AreEqual(ContentDialogResult.None, result);
            Assert.IsTrue(shouldRestoreInvoked, "Expected shouldRestoreFocus callback to be evaluated after dialog closes.");
            Assert.AreNotSame(editButton, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void EditDialog_SuppressedRestoreDuringSecondDialogTransition_DoesNotStealFocusFromReplacementDialog()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            var editDialog = CreateTestDialog(window);
            var confirmTextBox = new TextBox { Text = "Confirm" };
            var confirmDialog = new ContentDialog
            {
                Owner = window,
                Title = "Delete layout",
                Content = confirmTextBox,
                PrimaryButtonText = "Delete",
                SecondaryButtonText = "Cancel",
            };

            var rootGrid = new Grid();
            rootGrid.Children.Add(editButton);
            rootGrid.Children.Add(editDialog);
            window.Content = rootGrid;

            PumpDispatcher(DispatcherPriority.Loaded);
            FocusElement(window, editButton);

            bool shouldRestoreFocus = true;
            bool shouldRestoreInvoked = false;
            var confirmOpened = new TaskCompletionSource<bool>();
            Task<ContentDialogResult>? confirmDialogTask = null;

            confirmDialog.Opened += (_, _) => confirmOpened.TrySetResult(true);
            editDialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() =>
                    {
                        shouldRestoreFocus = false;
                        editDialog.Hide();
                        confirmDialogTask = confirmDialog.ShowAsync();
                    }));
            };

            ContentDialogResult editResult = WaitForTaskOnDispatcher(
                DialogFocusHelper.ShowDialogWithFocusRestoreAsync(
                    editDialog,
                    editButton,
                    shouldRestoreFocus: () =>
                    {
                        shouldRestoreInvoked = true;
                        return shouldRestoreFocus;
                    }));

            WaitForTaskOnDispatcher(confirmOpened.Task);

            try
            {
                Assert.AreEqual(ContentDialogResult.None, editResult);
                Assert.IsTrue(shouldRestoreInvoked);
                Assert.IsNotNull(confirmDialogTask);
                Assert.IsFalse(confirmDialogTask.IsCompleted, "Replacement confirmation dialog should remain open after edit dialog finishes closing.");

                IInputElement? focusedAfterEditClose = GetFocusedElement(window);
                Assert.AreNotSame(editButton, focusedAfterEditClose);
                Assert.IsTrue(
                    DialogFocusHelper.IsSameOrDescendantOf(focusedAfterEditClose as DependencyObject, confirmDialog),
                    "Focus should stay inside the replacement confirmation dialog.");
            }
            finally
            {
                if (confirmDialogTask != null && !confirmDialogTask.IsCompleted)
                {
                    confirmDialog.Hide();
                    WaitForTaskOnDispatcher(confirmDialogTask);
                }
            }
        });
    }

    [STATestMethod]
    public void EditDialog_DeleteConfirmationCancelled_RestoresFocusToOriginalEditButton()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            var newLayoutButton = new Button { Content = "Create new layout" };
            var editDialog = CreateTestDialog(window);
            var confirmDialog = new ContentDialog
            {
                Owner = window,
                Title = "Delete layout",
                Content = "Are you sure?",
                PrimaryButtonText = "Delete",
                SecondaryButtonText = "Cancel",
            };

            var rootGrid = new Grid();
            var panel = new StackPanel();
            panel.Children.Add(editButton);
            panel.Children.Add(newLayoutButton);
            rootGrid.Children.Add(panel);
            rootGrid.Children.Add(editDialog);
            window.Content = rootGrid;

            PumpDispatcher(DispatcherPriority.Loaded);
            FocusElement(window, editButton);

            bool shouldRestoreFocus = true;
            var confirmOpened = new TaskCompletionSource<bool>();
            Task<ContentDialogResult>? confirmDialogTask = null;

            confirmDialog.Opened += (_, _) => confirmOpened.TrySetResult(true);
            editDialog.Opened += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() =>
                    {
                        shouldRestoreFocus = false;
                        editDialog.Hide();
                        confirmDialogTask = confirmDialog.ShowAsync();
                    }));
            };

            ContentDialogResult editResult = WaitForTaskOnDispatcher(
                DialogFocusHelper.ShowDialogWithFocusRestoreAsync(
                    editDialog,
                    editButton,
                    shouldRestoreFocus: () => shouldRestoreFocus));

            WaitForTaskOnDispatcher(confirmOpened.Task);
            Assert.IsNotNull(confirmDialogTask);

            ContentDialogResult confirmResult;
            try
            {
                SendEscapeKey(window, confirmDialog);
                confirmResult = WaitForTaskOnDispatcher(confirmDialogTask);
            }
            finally
            {
                if (!confirmDialogTask.IsCompleted)
                {
                    confirmDialog.Hide();
                    WaitForTaskOnDispatcher(confirmDialogTask);
                }
            }

            bool restored = DialogFocusHelper.TryRestoreFocusAfterDialogClose(
                confirmDialog,
                originalTrigger: editButton,
                primaryRestoreTarget: editButton,
                fallbackResolver: () => newLayoutButton);

            Assert.AreEqual(ContentDialogResult.None, editResult);
            Assert.AreEqual(ContentDialogResult.None, confirmResult);
            Assert.IsTrue(restored);
            Assert.AreSame(editButton, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void DeleteConfirmation_ConfirmedRemoval_RestoresFocusToAdjacentCardOrNewLayoutButton()
    {
        RunInOffScreenWindow(window =>
        {
            var items = new ObservableCollection<string> { "Custom 1", "Custom 2" };
            ModernWpf.Controls.GridView gridView = CreateLayoutGridView(items);
            var newLayoutButton = new Button { Content = "Create new layout" };

            var panel = new StackPanel();
            panel.Children.Add(gridView);
            panel.Children.Add(newLayoutButton);
            window.Content = panel;

            PumpDispatcher(DispatcherPriority.Loaded);

            var custom1Card = gridView.ItemContainerGenerator.ContainerFromItem("Custom 1") as UIElement;
            var custom2Card = gridView.ItemContainerGenerator.ContainerFromItem("Custom 2") as UIElement;
            Assert.IsNotNull(custom1Card);
            Assert.IsNotNull(custom2Card);

            Button? custom1EditButton = FindDescendantButtonByName(custom1Card, "EditLayoutButton");
            Button? custom2EditButton = FindDescendantButtonByName(custom2Card, "EditLayoutButton");
            Assert.IsNotNull(custom1EditButton);
            Assert.IsNotNull(custom2EditButton);

            // Step 1: Delete first custom layout -> focus restores to adjacent remaining card (Custom 2).
            FocusElement(window, custom1EditButton);
            var firstConfirmDialog = new ContentDialog
            {
                Owner = window,
                Title = "Delete layout",
                Content = "Are you sure?",
                PrimaryButtonText = "Delete",
                SecondaryButtonText = "Cancel",
            };
            var firstConfirmOpened = new TaskCompletionSource<bool>();
            firstConfirmDialog.Opened += (_, _) => firstConfirmOpened.TrySetResult(true);

            Task<ContentDialogResult> firstConfirmTask = firstConfirmDialog.ShowAsync();
            WaitForTaskOnDispatcher(firstConfirmOpened.Task);

            ContentDialogResult firstResult;
            try
            {
                Button? deleteButton = FindDescendantButtonByName(firstConfirmDialog, "PrimaryButton");
                Assert.IsNotNull(deleteButton, "Expected ContentDialog PrimaryButton template part.");
                InvokeButton(deleteButton);
                firstResult = WaitForTaskOnDispatcher(firstConfirmTask);
            }
            finally
            {
                if (!firstConfirmTask.IsCompleted)
                {
                    firstConfirmDialog.Hide();
                    WaitForTaskOnDispatcher(firstConfirmTask);
                }
            }

            Assert.AreEqual(ContentDialogResult.Primary, firstResult);

            UIElement? externalFocusBeforeFirstDelete = DialogFocusHelper.GetExternalFocusedControl(firstConfirmDialog, custom1EditButton);
            int firstDeletedIndex = items.IndexOf("Custom 1");
            items.Remove("Custom 1");
            PumpDispatcher(DispatcherPriority.Loaded);
            Assert.IsFalse(DialogFocusHelper.CanReceiveKeyboardFocus(custom1EditButton));

            string? adjacentAfterFirstDelete = DialogFocusHelper.GetAdjacentItemAfterRemoval(items, firstDeletedIndex);
            Assert.AreEqual("Custom 2", adjacentAfterFirstDelete);

            bool restoredToAdjacent = DialogFocusHelper.TryRestoreFocusAfterItemRemoval(
                externalFocusBeforeFirstDelete,
                fallbackResolver: () => DialogFocusHelper.FindLayoutFocusTarget(
                    window,
                    adjacentAfterFirstDelete,
                    preferEditButton: false,
                    defaultFallback: newLayoutButton));

            Assert.IsTrue(restoredToAdjacent);
            Assert.AreSame(custom2Card, GetFocusedElement(window));

            // Step 2: Delete last remaining custom layout -> focus falls back to NewLayoutButton.
            FocusElement(window, custom2EditButton);
            var secondConfirmDialog = new ContentDialog
            {
                Owner = window,
                Title = "Delete layout",
                Content = "Are you sure?",
                PrimaryButtonText = "Delete",
                SecondaryButtonText = "Cancel",
            };
            var secondConfirmOpened = new TaskCompletionSource<bool>();
            secondConfirmDialog.Opened += (_, _) => secondConfirmOpened.TrySetResult(true);

            Task<ContentDialogResult> secondConfirmTask = secondConfirmDialog.ShowAsync();
            WaitForTaskOnDispatcher(secondConfirmOpened.Task);

            ContentDialogResult secondResult;
            try
            {
                Button? deleteButton = FindDescendantButtonByName(secondConfirmDialog, "PrimaryButton");
                Assert.IsNotNull(deleteButton, "Expected ContentDialog PrimaryButton template part.");
                InvokeButton(deleteButton);
                secondResult = WaitForTaskOnDispatcher(secondConfirmTask);
            }
            finally
            {
                if (!secondConfirmTask.IsCompleted)
                {
                    secondConfirmDialog.Hide();
                    WaitForTaskOnDispatcher(secondConfirmTask);
                }
            }

            Assert.AreEqual(ContentDialogResult.Primary, secondResult);

            UIElement? externalFocusBeforeSecondDelete = DialogFocusHelper.GetExternalFocusedControl(secondConfirmDialog, custom2EditButton);
            int secondDeletedIndex = items.IndexOf("Custom 2");
            items.Remove("Custom 2");
            PumpDispatcher(DispatcherPriority.Loaded);
            Assert.IsFalse(DialogFocusHelper.CanReceiveKeyboardFocus(custom2EditButton));

            string? adjacentAfterSecondDelete = DialogFocusHelper.GetAdjacentItemAfterRemoval(items, secondDeletedIndex);
            Assert.IsNull(adjacentAfterSecondDelete);

            bool restoredToFallback = DialogFocusHelper.TryRestoreFocusAfterItemRemoval(
                externalFocusBeforeSecondDelete,
                fallbackResolver: () => DialogFocusHelper.FindLayoutFocusTarget(
                    window,
                    adjacentAfterSecondDelete,
                    preferEditButton: false,
                    defaultFallback: newLayoutButton));

            Assert.IsTrue(restoredToFallback);
            Assert.AreSame(newLayoutButton, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void TryRestoreFocusAfterDialogClose_ClosingTailFocusMove_DoesNotStealFocusFromAnotherControl()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            var otherButton = new Button { Content = "Another Card" };
            var newLayoutButton = new Button { Content = "Create new layout" };

            var panel = new StackPanel();
            panel.Children.Add(editButton);
            panel.Children.Add(otherButton);
            panel.Children.Add(newLayoutButton);
            window.Content = panel;

            PumpDispatcher(DispatcherPriority.Loaded);
            FocusElement(window, editButton);

            var confirmDialog = new ContentDialog
            {
                Owner = window,
                Title = "Delete layout",
                Content = "Are you sure?",
                PrimaryButtonText = "Delete",
                SecondaryButtonText = "Cancel",
            };
            var confirmOpened = new TaskCompletionSource<bool>();
            confirmDialog.Opened += (_, _) => confirmOpened.TrySetResult(true);
            confirmDialog.Closed += (_, _) => FocusElement(window, otherButton);

            Task<ContentDialogResult> confirmTask = confirmDialog.ShowAsync();
            WaitForTaskOnDispatcher(confirmOpened.Task);

            try
            {
                SendEscapeKey(window, confirmDialog);
                WaitForTaskOnDispatcher(confirmTask);
            }
            finally
            {
                if (!confirmTask.IsCompleted)
                {
                    confirmDialog.Hide();
                    WaitForTaskOnDispatcher(confirmTask);
                }
            }

            UIElement? externalFocus = DialogFocusHelper.GetExternalFocusedControl(confirmDialog, editButton);
            Assert.AreSame(otherButton, externalFocus);

            bool restoredOnCancel = DialogFocusHelper.TryRestoreFocusAfterDialogClose(
                confirmDialog,
                originalTrigger: editButton,
                primaryRestoreTarget: editButton,
                fallbackResolver: () => newLayoutButton);

            Assert.IsFalse(restoredOnCancel);
            Assert.AreSame(otherButton, GetFocusedElement(window));

            bool restoredOnDelete = DialogFocusHelper.TryRestoreFocusAfterItemRemoval(
                externalFocus,
                fallbackResolver: () => newLayoutButton);

            Assert.IsFalse(restoredOnDelete);
            Assert.AreSame(otherButton, GetFocusedElement(window));
        });
    }

    [STATestMethod]
    public void TryGetDataContext_AndGetAdjacentItemAfterRemoval_HandleNullAndBoundaryCases()
    {
        Assert.IsFalse(DialogFocusHelper.TryGetDataContext<string>(null, out string? nullSenderResult));
        Assert.IsNull(nullSenderResult);

        Assert.IsFalse(DialogFocusHelper.TryGetDataContext<string>(new object(), out string? nonElementResult));
        Assert.IsNull(nonElementResult);

        var buttonWithNullContext = new Button();
        Assert.IsFalse(DialogFocusHelper.TryGetDataContext<string>(buttonWithNullContext, out string? nullContextResult));
        Assert.IsNull(nullContextResult);

        var buttonWithWrongContext = new Button { DataContext = 42 };
        Assert.IsFalse(DialogFocusHelper.TryGetDataContext<string>(buttonWithWrongContext, out string? wrongTypeResult));
        Assert.IsNull(wrongTypeResult);

        var buttonWithMatchingContext = new Button { DataContext = "Columns" };
        Assert.IsTrue(DialogFocusHelper.TryGetDataContext<string>(buttonWithMatchingContext, out string? matchingResult));
        Assert.AreEqual("Columns", matchingResult);

        Assert.IsNull(DialogFocusHelper.GetAdjacentItemAfterRemoval<string>(null, 0));
        Assert.IsNull(DialogFocusHelper.GetAdjacentItemAfterRemoval(new List<string>(), 0));
        Assert.IsNull(DialogFocusHelper.GetAdjacentItemAfterRemoval(new List<string> { "A" }, -1));

        // First item removed from ["A", "B", "C"] -> remaining ["B", "C"] at removedIndex 0 picks "B".
        Assert.AreEqual("B", DialogFocusHelper.GetAdjacentItemAfterRemoval(new List<string> { "B", "C" }, 0));

        // Middle item removed from ["A", "B", "C"] -> remaining ["A", "C"] at removedIndex 1 picks "C".
        Assert.AreEqual("C", DialogFocusHelper.GetAdjacentItemAfterRemoval(new List<string> { "A", "C" }, 1));

        // Last item removed from ["A", "B", "C"] -> remaining ["A", "B"] at removedIndex 2 clamps to "B".
        Assert.AreEqual("B", DialogFocusHelper.GetAdjacentItemAfterRemoval(new List<string> { "A", "B" }, 2));
    }

    [STATestMethod]
    public void ResolveHandoffTrigger_InheritsOnlyWhenSenderIsInsideActiveDialog()
    {
        RunInOffScreenWindow(window =>
        {
            var editButton = new Button { Content = "Edit" };
            var outsideButton = new Button { Content = "Outside" };
            var deleteButton = new Button { Content = "Delete" };
            var editDialog = new ContentDialog
            {
                Owner = window,
                Title = "Edit layout",
                Content = deleteButton,
                PrimaryButtonText = "Save",
                SecondaryButtonText = "Cancel",
            };

            var contextMenuDeleteItem = new MenuItem { Header = "Delete" };
            var contextMenu = new ContextMenu
            {
                PlacementTarget = outsideButton,
            };
            contextMenu.Items.Add(contextMenuDeleteItem);

            var rootGrid = new Grid();
            var panel = new StackPanel();
            panel.Children.Add(editButton);
            panel.Children.Add(outsideButton);
            rootGrid.Children.Add(panel);
            rootGrid.Children.Add(editDialog);
            window.Content = rootGrid;

            PumpDispatcher(DispatcherPriority.Loaded);
            Assert.IsNotNull(editDialog.Parent);

            var dialogOpened = new TaskCompletionSource<bool>();
            editDialog.Opened += (_, _) => dialogOpened.TrySetResult(true);

            Task<ContentDialogResult> dialogTask = editDialog.ShowAsync();
            WaitForTaskOnDispatcher(dialogOpened.Task);

            try
            {
                Assert.AreSame(
                    editButton,
                    DialogFocusHelper.ResolveHandoffTrigger(deleteButton, editDialog, editButton));
                Assert.IsNull(
                    DialogFocusHelper.ResolveHandoffTrigger(contextMenuDeleteItem, editDialog, editButton));
                Assert.IsNull(
                    DialogFocusHelper.ResolveHandoffTrigger(outsideButton, editDialog, editButton));
                Assert.IsNull(
                    DialogFocusHelper.ResolveHandoffTrigger(null, editDialog, editButton));
            }
            finally
            {
                if (!dialogTask.IsCompleted)
                {
                    editDialog.Hide();
                    WaitForTaskOnDispatcher(dialogTask);
                }
            }
        });
    }

    [STATestMethod]
    public void FindLayoutFocusTarget_SkipsUnrelatedFirstGridView()
    {
        RunInOffScreenWindow(window =>
        {
            var monitors = new ObservableCollection<string> { "Monitor 1" };
            var layouts = new ObservableCollection<string> { "Focus", "Columns" };

            var monitorsGridView = new ModernWpf.Controls.GridView
            {
                ItemsSource = monitors,
            };
            ModernWpf.Controls.GridView layoutsGridView = CreateLayoutGridView(layouts);
            var newLayoutButton = new Button { Content = "Create new layout" };

            var panel = new StackPanel();
            panel.Children.Add(monitorsGridView);
            panel.Children.Add(layoutsGridView);
            panel.Children.Add(newLayoutButton);
            window.Content = panel;

            PumpDispatcher(DispatcherPriority.Loaded);

            var columnsCard = layoutsGridView.ItemContainerGenerator.ContainerFromItem("Columns") as UIElement;
            Assert.IsNotNull(columnsCard);

            Button? columnsEditButton = FindDescendantButtonByName(columnsCard, "EditLayoutButton");
            Assert.IsNotNull(columnsEditButton);

            Assert.AreSame(
                columnsEditButton,
                DialogFocusHelper.FindLayoutFocusTarget(window, "Columns", preferEditButton: true, defaultFallback: newLayoutButton));
            Assert.AreSame(
                columnsCard,
                DialogFocusHelper.FindLayoutFocusTarget(window, "Columns", preferEditButton: false, defaultFallback: newLayoutButton));
        });
    }

    [STATestMethod]
    public void TryRestoreFocus_UnavailablePrimaryTarget_FallsBackToCardThenDefaultButton()
    {
        RunInOffScreenWindow(window =>
        {
            var items = new ObservableCollection<string> { "Priority Grid" };
            ModernWpf.Controls.GridView gridView = CreateLayoutGridView(items);
            var newLayoutButton = new Button { Content = "Create new layout" };
            var unavailableTrigger = new Button
            {
                Content = "Collapsed",
                Visibility = Visibility.Collapsed,
            };

            var panel = new StackPanel();
            panel.Children.Add(gridView);
            panel.Children.Add(newLayoutButton);
            panel.Children.Add(unavailableTrigger);
            window.Content = panel;

            PumpDispatcher(DispatcherPriority.Loaded);

            var cardContainer = gridView.ItemContainerGenerator.ContainerFromItem("Priority Grid") as UIElement;
            Assert.IsNotNull(cardContainer);

            Button? editButton = FindDescendantButtonByName(cardContainer, "EditLayoutButton");
            Assert.IsNotNull(editButton);

            // Primary trigger unavailable -> resolves to card's EditLayoutButton when preferEditButton is true.
            bool restoredToEditButton = DialogFocusHelper.TryRestoreFocus(
                unavailableTrigger,
                () => DialogFocusHelper.FindLayoutFocusTarget(window, "Priority Grid", preferEditButton: true, defaultFallback: newLayoutButton));
            Assert.IsTrue(restoredToEditButton);
            Assert.AreSame(editButton, GetFocusedElement(window));

            // Card's EditLayoutButton disabled -> falls back to the GridViewItem container.
            editButton.IsEnabled = false;
            bool restoredToCard = DialogFocusHelper.TryRestoreFocus(
                unavailableTrigger,
                () => DialogFocusHelper.FindLayoutFocusTarget(window, "Priority Grid", preferEditButton: true, defaultFallback: newLayoutButton));
            Assert.IsTrue(restoredToCard);
            Assert.AreSame(cardContainer, GetFocusedElement(window));

            // Model removed from GridView -> falls back to defaultFallback (NewLayoutButton).
            items.Remove("Priority Grid");
            PumpDispatcher(DispatcherPriority.Loaded);

            bool restoredToDefault = DialogFocusHelper.TryRestoreFocus(
                unavailableTrigger,
                () => DialogFocusHelper.FindLayoutFocusTarget(window, "Priority Grid", preferEditButton: true, defaultFallback: newLayoutButton));
            Assert.IsTrue(restoredToDefault);
            Assert.AreSame(newLayoutButton, GetFocusedElement(window));

            // Nothing focusable -> returns false safely.
            newLayoutButton.IsEnabled = false;
            bool restoredNothing = DialogFocusHelper.TryRestoreFocus(
                unavailableTrigger,
                () => DialogFocusHelper.FindLayoutFocusTarget(window, "Priority Grid", preferEditButton: true, defaultFallback: newLayoutButton));
            Assert.IsFalse(restoredNothing);
        });
    }

    [STATestMethod]
    public void TryRestoreFocus_DetachedOrUnfocusableElement_ReturnsFalse()
    {
        RunInOffScreenWindow(window =>
        {
            var unfocusableButton = new Button
            {
                Content = "Unfocusable",
                Focusable = false,
            };
            var disabledButton = new Button
            {
                Content = "Disabled",
                IsEnabled = false,
            };
            var detachedButton = new Button { Content = "Detached" };

            var panel = new StackPanel();
            panel.Children.Add(unfocusableButton);
            panel.Children.Add(disabledButton);
            window.Content = panel;

            PumpDispatcher(DispatcherPriority.Loaded);

            Assert.IsFalse(DialogFocusHelper.TryRestoreFocus(null));
            Assert.IsFalse(DialogFocusHelper.TryRestoreFocus(detachedButton));
            Assert.IsFalse(DialogFocusHelper.TryRestoreFocus(unfocusableButton));
            Assert.IsFalse(DialogFocusHelper.TryRestoreFocus(disabledButton));
        });
    }

    private static void RunInOffScreenWindow(Action<Window> testBody)
    {
        SynchronizationContext? previousContext = SynchronizationContext.Current;
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));

        Window? window = null;
        try
        {
            window = new Window
            {
                Width = 600,
                Height = 400,
                Left = -10000,
                Top = -10000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
            };

            window.Resources.MergedDictionaries.Add(new ThemeResources());
            window.Resources.MergedDictionaries.Add(new XamlControlsResources());
            window.Resources["OverlayCornerRadius"] = new CornerRadius(4);
            window.Show();

            testBody(window);
        }
        finally
        {
            if (window != null)
            {
                window.Close();
                PumpDispatcher(DispatcherPriority.Background);
            }

            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private static ContentDialog CreateTestDialog(Window owner)
    {
        return new ContentDialog
        {
            Owner = owner,
            Title = "Edit layout",
            Content = new TextBox { Text = "Columns" },
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Cancel",
        };
    }

    private static ModernWpf.Controls.GridView CreateLayoutGridView(ObservableCollection<string> items)
    {
        const string templateXaml =
            "<DataTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
            "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">" +
            "<Grid><Button x:Name=\"EditLayoutButton\" Content=\"{Binding}\" /></Grid>" +
            "</DataTemplate>";

        return new ModernWpf.Controls.GridView
        {
            ItemsSource = items,
            ItemTemplate = (DataTemplate)XamlReader.Parse(templateXaml),
        };
    }

    private static void FocusElement(Window window, UIElement element)
    {
        if (!element.Focus())
        {
            FocusManager.SetFocusedElement(window, element);
        }
    }

    private static IInputElement? GetFocusedElement(Window window)
    {
        return Keyboard.FocusedElement ?? FocusManager.GetFocusedElement(window);
    }

    private static void InvokeButton(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        var invokeProvider = peer.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
        Assert.IsNotNull(invokeProvider);
        invokeProvider.Invoke();
    }

    private static void SendEscapeKey(Window window, ContentDialog dialog)
    {
        PresentationSource? source = PresentationSource.FromVisual(dialog) ?? PresentationSource.FromVisual(window);
        Assert.IsNotNull(source, "Expected a WPF PresentationSource for the test window.");

        UIElement target = GetFocusedElement(window) as UIElement ?? dialog;
        var previewArgs = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        target.RaiseEvent(previewArgs);

        if (!previewArgs.Handled)
        {
            var keyDownArgs = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape)
            {
                RoutedEvent = Keyboard.KeyDownEvent,
            };
            target.RaiseEvent(keyDownArgs);
        }
    }

    private static void SendEscapePressAndRelease(Window window, UIElement target)
    {
        PresentationSource? source = PresentationSource.FromVisual(target) ?? PresentationSource.FromVisual(window);
        Assert.IsNotNull(source, "Expected a WPF PresentationSource for the test window.");

        var previewKeyDownArgs = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        target.RaiseEvent(previewKeyDownArgs);

        if (!previewKeyDownArgs.Handled)
        {
            var keyDownArgs = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape)
            {
                RoutedEvent = Keyboard.KeyDownEvent,
            };
            target.RaiseEvent(keyDownArgs);
        }

        UIElement keyUpTarget = target.IsVisible
            ? target
            : GetFocusedElement(window) as UIElement ?? window;
        PresentationSource? keyUpSource = PresentationSource.FromVisual(keyUpTarget) ?? PresentationSource.FromVisual(window);
        Assert.IsNotNull(keyUpSource, "Expected a WPF PresentationSource for KeyUp.");

        var previewKeyUpArgs = new KeyEventArgs(Keyboard.PrimaryDevice, keyUpSource, Environment.TickCount, Key.Escape)
        {
            RoutedEvent = Keyboard.PreviewKeyUpEvent,
        };
        keyUpTarget.RaiseEvent(previewKeyUpArgs);

        if (!previewKeyUpArgs.Handled)
        {
            var keyUpArgs = new KeyEventArgs(Keyboard.PrimaryDevice, keyUpSource, Environment.TickCount, Key.Escape)
            {
                RoutedEvent = Keyboard.KeyUpEvent,
            };
            keyUpTarget.RaiseEvent(keyUpArgs);
        }
    }

    private static T WaitForTaskOnDispatcher<T>(Task<T> task)
    {
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            bool timedOut = false;

            var timer = new DispatcherTimer(DispatcherPriority.Send)
            {
                Interval = DispatcherTimeout,
            };
            timer.Tick += (_, _) =>
            {
                timedOut = true;
                frame.Continue = false;
            };

            _ = task.ContinueWith(
                _ => frame.Continue = false,
                TaskScheduler.FromCurrentSynchronizationContext());

            timer.Start();
            try
            {
                Dispatcher.PushFrame(frame);
            }
            finally
            {
                timer.Stop();
            }

            if (timedOut && !task.IsCompleted)
            {
                Assert.Fail($"Timed out after {DispatcherTimeout.TotalSeconds}s waiting for ContentDialog operation.");
            }
        }

        return task.GetAwaiter().GetResult();
    }

    private static void PumpDispatcher(DispatcherPriority priority)
    {
        var frame = new DispatcherFrame();
        bool timedOut = false;

        var timer = new DispatcherTimer(DispatcherPriority.Send)
        {
            Interval = DispatcherTimeout,
        };
        timer.Tick += (_, _) =>
        {
            timedOut = true;
            frame.Continue = false;
        };

        Dispatcher.CurrentDispatcher.BeginInvoke(
            priority,
            new DispatcherOperationCallback(_ =>
            {
                frame.Continue = false;
                return null;
            }),
            null);

        timer.Start();
        try
        {
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            timer.Stop();
        }

        if (timedOut)
        {
            Assert.Fail($"Timed out pumping WPF dispatcher at priority {priority}.");
        }
    }

    private static Button? FindDescendantButtonByName(DependencyObject root, string name)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            DependencyObject current = queue.Dequeue();
            if (current is Button button && string.Equals(button.Name, name, StringComparison.Ordinal))
            {
                return button;
            }

            int childCount = VisualTreeHelper.GetChildrenCount(current);
            for (int i = 0; i < childCount; i++)
            {
                queue.Enqueue(VisualTreeHelper.GetChild(current, i));
            }
        }

        return null;
    }
}
