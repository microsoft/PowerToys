// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;

namespace KeyboardManagerEditorUI.Domain
{
    internal static class KeyPickerPolicy
    {
        public static KeyPickerError Validate(
            IReadOnlyList<string> keys,
            int changedIndex,
            int newKeyCode,
            Func<int, int> getKeyType,
            Func<string, int> getKeyCode)
        {
            int newKeyType = getKeyType(newKeyCode);
            bool isModifier = newKeyType < 4;
            int nonEmptyCount = keys.Count(key => !string.IsNullOrEmpty(key));
            if (!isModifier && changedIndex == 0 && nonEmptyCount > 1)
            {
                return KeyPickerError.ShortcutStartWithModifier;
            }

            if (isModifier)
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    if (i != changedIndex && !string.IsNullOrEmpty(keys[i]) &&
                        getKeyType(getKeyCode(keys[i])) == newKeyType)
                    {
                        return KeyPickerError.RepeatedModifier;
                    }
                }
            }

            return isModifier && changedIndex == keys.Count - 1 && nonEmptyCount >= 5
                ? KeyPickerError.MaxShortcutSize : KeyPickerError.None;
        }

        public static void GrowOrTrim(IList<string> keys, int changedIndex, int newKeyCode, Func<int, int> getKeyType)
        {
            bool isModifier = getKeyType(newKeyCode) < 4;
            if (isModifier && changedIndex == keys.Count - 1 && keys.Count < 5)
            {
                keys.Add(string.Empty);
            }
            else if (!isModifier)
            {
                while (keys.Count > changedIndex + 1)
                {
                    keys.RemoveAt(keys.Count - 1);
                }
            }
        }
    }
}
