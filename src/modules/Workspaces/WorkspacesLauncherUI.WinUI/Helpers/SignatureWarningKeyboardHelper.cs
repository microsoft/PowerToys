// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace WorkspacesLauncherUI.Helpers
{
    internal static class SignatureWarningKeyboardHelper
    {
        internal static bool ShouldTriggerSkipOnEscape(
            bool isCopyErrorOpen,
            bool isDismissedOrClosed,
            bool isHandled = false,
            bool isKeyRepeat = false,
            bool hasModifierKeys = false)
        {
            return !isHandled &&
                !isCopyErrorOpen &&
                !isDismissedOrClosed &&
                !isKeyRepeat &&
                !hasModifierKeys;
        }

        internal static bool ShouldTriggerDefaultSkipOnEnter(
            object originalSource,
            object focusedElement,
            bool isCopyErrorOpen,
            bool isDismissedOrClosed = false,
            bool isHandled = false,
            bool isKeyRepeat = false,
            bool hasModifierKeys = false)
        {
            return ShouldTriggerDefaultSkipOnEnter(
                EnumerateVisualAncestorTypes(originalSource),
                EnumerateVisualAncestorTypes(focusedElement),
                isCopyErrorOpen,
                isDismissedOrClosed,
                isHandled,
                isKeyRepeat,
                hasModifierKeys);
        }

        internal static bool ShouldTriggerDefaultSkipOnEnter(
            IEnumerable<Type> originalSourceChain,
            IEnumerable<Type> focusedElementChain,
            bool isCopyErrorOpen,
            bool isDismissedOrClosed = false,
            bool isHandled = false,
            bool isKeyRepeat = false,
            bool hasModifierKeys = false)
        {
            if (isHandled || isCopyErrorOpen || isDismissedOrClosed || isKeyRepeat || hasModifierKeys)
            {
                return false;
            }

            return !IsInteractiveEnterTarget(originalSourceChain) &&
                !IsInteractiveEnterTarget(focusedElementChain);
        }

        internal static bool IsInteractiveEnterTarget(IEnumerable<Type> elementAndAncestors)
        {
            if (elementAndAncestors == null)
            {
                return false;
            }

            bool isDirectSource = true;
            foreach (Type type in elementAndAncestors)
            {
                if (type == null)
                {
                    continue;
                }

                if (isDirectSource && typeof(Expander).IsAssignableFrom(type))
                {
                    return true;
                }

                isDirectSource = false;

                if (typeof(ButtonBase).IsAssignableFrom(type) ||
                    typeof(ContentDialog).IsAssignableFrom(type) ||
                    typeof(TextBox).IsAssignableFrom(type) ||
                    typeof(RichEditBox).IsAssignableFrom(type) ||
                    typeof(PasswordBox).IsAssignableFrom(type) ||
                    typeof(ComboBox).IsAssignableFrom(type) ||
                    typeof(MenuFlyoutItemBase).IsAssignableFrom(type) ||
                    typeof(SplitButton).IsAssignableFrom(type) ||
                    typeof(Hyperlink).IsAssignableFrom(type))
                {
                    return true;
                }
            }

            return false;
        }

        private static IEnumerable<Type> EnumerateVisualAncestorTypes(object element)
        {
            if (element == null)
            {
                yield break;
            }

            if (element is not UIElement visual)
            {
                yield return element.GetType();
                yield break;
            }

            DependencyObject current = visual;
            while (current != null)
            {
                yield return current.GetType();
                current = VisualTreeHelper.GetParent(current);
            }
        }
    }
}
