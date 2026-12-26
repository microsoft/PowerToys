// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using ModernWpf.Controls;

namespace FancyZonesEditor
{
    internal static class DialogFocusHelper
    {
        private const string EditLayoutButtonName = "EditLayoutButton";

        internal static bool CanReceiveKeyboardFocus(UIElement element)
        {
            return element != null
                && element.Focusable
                && element.IsEnabled
                && element.IsVisible
                && (element is not FrameworkElement frameworkElement || frameworkElement.IsLoaded);
        }

        internal static bool TryGetDataContext<T>(object sender, out T dataContext)
            where T : class
        {
            if (sender is FrameworkElement frameworkElement && frameworkElement.DataContext is T typedDataContext)
            {
                dataContext = typedDataContext;
                return true;
            }

            dataContext = null;
            return false;
        }

        internal static T GetAdjacentItemAfterRemoval<T>(IList<T> items, int removedIndex)
            where T : class
        {
            if (items == null || items.Count == 0 || removedIndex < 0)
            {
                return null;
            }

            return items[Math.Min(removedIndex, items.Count - 1)];
        }

        internal static UIElement ResolveHandoffTrigger(
            object sender,
            DependencyObject activeDialog,
            UIElement activeDialogTrigger)
        {
            return IsSameOrDescendantOf(sender as DependencyObject, activeDialog)
                ? activeDialogTrigger
                : null;
        }

        internal static UIElement ResolveTriggerElement(
            object sender,
            IInputElement currentFocusedElement,
            Func<UIElement> fallbackContainerResolver = null)
        {
            if (sender is MenuItem menuItem)
            {
                ContextMenu contextMenu = ItemsControl.ItemsControlFromItemContainer(menuItem) as ContextMenu
                    ?? menuItem.Parent as ContextMenu
                    ?? LogicalTreeHelper.GetParent(menuItem) as ContextMenu;

                UIElement placementTarget = contextMenu?.PlacementTarget ?? fallbackContainerResolver?.Invoke();

                if (currentFocusedElement is UIElement focused
                    && placementTarget != null
                    && (ReferenceEquals(focused, placementTarget) || placementTarget.IsAncestorOf(focused))
                    && CanReceiveKeyboardFocus(focused))
                {
                    return focused;
                }

                if (CanReceiveKeyboardFocus(placementTarget))
                {
                    return placementTarget;
                }

                if (contextMenu?.PlacementTarget != null)
                {
                    UIElement fallbackContainer = fallbackContainerResolver?.Invoke();
                    if (CanReceiveKeyboardFocus(fallbackContainer))
                    {
                        return fallbackContainer;
                    }
                }

                if (currentFocusedElement is UIElement fallbackFocused
                    && CanReceiveKeyboardFocus(fallbackFocused)
                    && !IsInsideContextMenu(fallbackFocused))
                {
                    return fallbackFocused;
                }

                return null;
            }

            if (sender is UIElement senderElement && CanReceiveKeyboardFocus(senderElement))
            {
                return senderElement;
            }

            UIElement resolvedFallback = fallbackContainerResolver?.Invoke();
            if (CanReceiveKeyboardFocus(resolvedFallback))
            {
                return resolvedFallback;
            }

            if (currentFocusedElement is UIElement focusedElement
                && CanReceiveKeyboardFocus(focusedElement)
                && !IsInsideContextMenu(focusedElement))
            {
                return focusedElement;
            }

            return null;
        }

        internal static bool TryRestoreFocus(UIElement primaryTarget, Func<UIElement> fallbackResolver = null)
        {
            UIElement target = CanReceiveKeyboardFocus(primaryTarget)
                ? primaryTarget
                : fallbackResolver?.Invoke();

            if (!CanReceiveKeyboardFocus(target))
            {
                return false;
            }

            if (ReferenceEquals(Keyboard.FocusedElement, target))
            {
                return true;
            }

            if (target.Focus())
            {
                return true;
            }

            DependencyObject focusScope = FocusManager.GetFocusScope(target);
            if (focusScope == null)
            {
                return false;
            }

            FocusManager.SetFocusedElement(focusScope, target);
            return ReferenceEquals(FocusManager.GetFocusedElement(focusScope), target);
        }

        internal static UIElement GetExternalFocusedControl(ContentDialog dialog, UIElement focusReturnTarget)
        {
            if (dialog == null)
            {
                return null;
            }

            IInputElement currentFocused = Keyboard.FocusedElement;
            if (currentFocused == null)
            {
                DependencyObject focusScope = dialog.Owner
                    ?? (focusReturnTarget != null ? FocusManager.GetFocusScope(focusReturnTarget) : null)
                    ?? FocusManager.GetFocusScope(dialog);
                if (focusScope != null)
                {
                    currentFocused = FocusManager.GetFocusedElement(focusScope);
                }
            }

            return currentFocused is UIElement focusedElement
                && !ReferenceEquals(focusedElement, focusReturnTarget)
                && focusedElement is not Window
                && CanReceiveKeyboardFocus(focusedElement)
                && !IsSameOrDescendantOf(focusedElement, dialog)
                ? focusedElement
                : null;
        }

        internal static bool TryRestoreFocusAfterDialogClose(
            ContentDialog dialog,
            UIElement originalTrigger,
            UIElement primaryRestoreTarget,
            Func<UIElement> fallbackResolver = null)
        {
            ArgumentNullException.ThrowIfNull(dialog);

            if (GetExternalFocusedControl(dialog, originalTrigger) != null)
            {
                return false;
            }

            return TryRestoreFocus(primaryRestoreTarget, fallbackResolver);
        }

        internal static bool TryRestoreFocusAfterItemRemoval(
            UIElement externalFocusBeforeRemoval,
            Func<UIElement> fallbackResolver)
        {
            if (CanReceiveKeyboardFocus(externalFocusBeforeRemoval))
            {
                return false;
            }

            return TryRestoreFocus(null, fallbackResolver);
        }

        internal static async Task<ContentDialogResult> ShowDialogWithFocusRestoreAsync(
            ContentDialog dialog,
            UIElement focusReturnTarget,
            Func<bool> shouldRestoreFocus = null,
            Func<UIElement> fallbackResolver = null)
        {
            ArgumentNullException.ThrowIfNull(dialog);

            if (CanReceiveKeyboardFocus(focusReturnTarget) && !ReferenceEquals(Keyboard.FocusedElement, focusReturnTarget))
            {
                TryRestoreFocus(focusReturnTarget);
            }

            ContentDialogResult result = await dialog.ShowAsync();

            if (shouldRestoreFocus == null || shouldRestoreFocus())
            {
                TryRestoreFocusAfterDialogClose(dialog, focusReturnTarget, focusReturnTarget, fallbackResolver);
            }

            return result;
        }

        internal static UIElement FindLayoutFocusTarget(
            DependencyObject root,
            object layoutModel,
            bool preferEditButton,
            UIElement defaultFallback = null)
        {
            if (root != null && layoutModel != null)
            {
                var queue = new Queue<DependencyObject>();
                queue.Enqueue(root);

                while (queue.Count > 0)
                {
                    DependencyObject current = queue.Dequeue();
                    if (current is ModernWpf.Controls.GridView gridView
                        && gridView.ItemContainerGenerator.ContainerFromItem(layoutModel) is UIElement container)
                    {
                        if (preferEditButton)
                        {
                            Button editButton = FindDescendantButtonByName(container, EditLayoutButtonName);
                            if (CanReceiveKeyboardFocus(editButton))
                            {
                                return editButton;
                            }
                        }

                        if (CanReceiveKeyboardFocus(container))
                        {
                            return container;
                        }
                    }

                    if (current is Visual || current is Visual3D)
                    {
                        int childCount = VisualTreeHelper.GetChildrenCount(current);
                        for (int i = 0; i < childCount; i++)
                        {
                            queue.Enqueue(VisualTreeHelper.GetChild(current, i));
                        }
                    }
                }
            }

            return CanReceiveKeyboardFocus(defaultFallback) ? defaultFallback : null;
        }

        internal static bool IsSameOrDescendantOf(DependencyObject element, DependencyObject ancestor)
        {
            if (element == null || ancestor == null)
            {
                return false;
            }

            var visited = new HashSet<DependencyObject>();
            var pending = new Queue<DependencyObject>();
            pending.Enqueue(element);

            while (pending.Count > 0)
            {
                DependencyObject current = pending.Dequeue();
                if (!visited.Add(current))
                {
                    continue;
                }

                if (ReferenceEquals(current, ancestor))
                {
                    return true;
                }

                if (current is FrameworkElement frameworkElement && frameworkElement.TemplatedParent != null)
                {
                    pending.Enqueue(frameworkElement.TemplatedParent);
                }
                else if (current is FrameworkContentElement frameworkContentElement && frameworkContentElement.TemplatedParent != null)
                {
                    pending.Enqueue(frameworkContentElement.TemplatedParent);
                }

                if (current is Visual || current is Visual3D)
                {
                    DependencyObject visualParent = VisualTreeHelper.GetParent(current);
                    if (visualParent != null)
                    {
                        pending.Enqueue(visualParent);
                    }
                }

                DependencyObject logicalParent = LogicalTreeHelper.GetParent(current);
                if (logicalParent != null)
                {
                    pending.Enqueue(logicalParent);
                }
            }

            return false;
        }

        private static bool IsInsideContextMenu(DependencyObject element)
        {
            DependencyObject current = element;
            while (current != null)
            {
                if (current is ContextMenu)
                {
                    return true;
                }

                DependencyObject parent = current is Visual || current is Visual3D
                    ? VisualTreeHelper.GetParent(current)
                    : null;
                current = parent ?? LogicalTreeHelper.GetParent(current);
            }

            return false;
        }

        private static Button FindDescendantButtonByName(DependencyObject root, string name)
        {
            if (root == null)
            {
                return null;
            }

            var queue = new Queue<DependencyObject>();
            queue.Enqueue(root);

            while (queue.Count > 0)
            {
                DependencyObject current = queue.Dequeue();
                if (current is Button button && string.Equals(button.Name, name, StringComparison.Ordinal))
                {
                    return button;
                }

                if (current is Visual || current is Visual3D)
                {
                    int childCount = VisualTreeHelper.GetChildrenCount(current);
                    for (int i = 0; i < childCount; i++)
                    {
                        queue.Enqueue(VisualTreeHelper.GetChild(current, i));
                    }
                }
            }

            return null;
        }
    }
}
