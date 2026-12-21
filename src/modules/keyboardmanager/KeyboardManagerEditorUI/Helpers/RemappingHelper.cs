// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using KeyboardManagerEditorUI.Interop;
using Windows.System;

namespace KeyboardManagerEditorUI.Helpers
{
    public static class RemappingHelper
    {
        public static bool IsModifierKey(VirtualKey key)
        {
            return key == VirtualKey.Control
                || key == VirtualKey.LeftControl
                || key == VirtualKey.RightControl
                || key == VirtualKey.Menu
                || key == VirtualKey.LeftMenu
                || key == VirtualKey.RightMenu
                || key == VirtualKey.Shift
                || key == VirtualKey.LeftShift
                || key == VirtualKey.RightShift
                || key == VirtualKey.LeftWindows
                || key == VirtualKey.RightWindows;
        }

        /// <summary>
        /// Returns the sort order for a modifier key in the standard display order:
        /// Win(0) → Ctrl(1) → Alt(2) → Shift(3).
        /// Non-modifier (action) keys return 4.
        /// This matches the old C++ GetKeyVector behavior.
        /// </summary>
        public static int GetModifierSortOrder(VirtualKey key)
        {
            return key switch
            {
                VirtualKey.LeftWindows or VirtualKey.RightWindows => 0,
                VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl => 1,
                VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu => 2,
                VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift => 3,
                _ => 4,
            };
        }

        /// <summary>
        /// Sorts a list of modifier keys in the standard display order:
        /// Win → Ctrl → Alt → Shift.
        /// </summary>
        public static void SortModifierKeys(List<VirtualKey> modifierKeys)
        {
            modifierKeys.Sort((a, b) => GetModifierSortOrder(a).CompareTo(GetModifierSortOrder(b)));
        }

        /// <summary>
        /// Returns true when the trigger key sequence contains exactly one non-empty key.
        /// </summary>
        public static bool IsSingleKeyTrigger(IEnumerable<string>? triggerKeys)
        {
            if (triggerKeys is null)
            {
                return false;
            }

            int count = 0;
            foreach (string key in triggerKeys)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    count++;
                    if (count > 1)
                    {
                        return false;
                    }
                }
            }

            return count == 1;
        }

        /// <summary>
        /// Returns true when the single-key remap condition (Always / Alone) is applicable in the editor UI:
        /// a keyboard single-key trigger paired with a Key/Shortcut or Disable action.
        /// </summary>
        public static bool IsSingleKeyConditionApplicable(
            bool isKeyTrigger,
            IEnumerable<string>? triggerKeys,
            bool isKeyOrDisableAction) =>
            isKeyTrigger && isKeyOrDisableAction && IsSingleKeyTrigger(triggerKeys);

        /// <summary>
        /// Returns the effective single-key remap condition, falling back to <see cref="SingleKeyRemapCondition.Always"/>
        /// when the condition is not applicable or is not a defined enum value.
        /// </summary>
        public static SingleKeyRemapCondition GetEffectiveCondition(
            SingleKeyRemapCondition selectedCondition,
            bool isConditionApplicable) =>
            isConditionApplicable && Enum.IsDefined(selectedCondition)
                ? selectedCondition
                : SingleKeyRemapCondition.Always;

        /// <summary>
        /// Returns true when a persisted mapping supports <see cref="SingleKeyRemapCondition.Alone"/>:
        /// a <see cref="ShortcutOperationType.RemapShortcut"/> entry (single-key to key, single-key to
        /// shortcut, or single-key Disable) with a single trigger key code.
        /// </summary>
        internal static bool IsSingleKeyConditionApplicable(ShortcutOperationType operationType, string? originalKeys) =>
            operationType == ShortcutOperationType.RemapShortcut &&
            !string.IsNullOrWhiteSpace(originalKeys) &&
            IsSingleKeyTrigger(originalKeys.Split(';', StringSplitOptions.RemoveEmptyEntries));

        /// <summary>
        /// Normalizes a persisted mapping's condition to <see cref="SingleKeyRemapCondition.Always"/>
        /// whenever the mapping is not eligible for a single-key condition.
        /// </summary>
        internal static SingleKeyRemapCondition GetEffectiveCondition(
            ShortcutOperationType operationType,
            string? originalKeys,
            SingleKeyRemapCondition condition) =>
            GetEffectiveCondition(condition, IsSingleKeyConditionApplicable(operationType, originalKeys));
    }
}
