// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using KeyboardManagerEditorUI.Helpers;

namespace KeyboardManagerEditorUI.Domain
{
    internal sealed record MappingQuery(string Text = "", bool Win = false, bool Ctrl = false, bool Alt = false, bool Shift = false, string? App = null)
    {
        internal const string GlobalOnlyToken = "\u0001global-only";

        public bool Matches(IToggleableShortcut row)
        {
            bool modifierMatch = (!Win && !Ctrl && !Alt && !Shift) ||
                row.TriggerKeyCodes.Any(code =>
                    (Win && code is 0x5B or 0x5C) ||
                    (Ctrl && code is 0x11 or 0xA2 or 0xA3) ||
                    (Alt && code is 0x12 or 0xA4 or 0xA5) ||
                    (Shift && code is 0x10 or 0xA0 or 0xA1));
            bool appMatch = App is null ||
                (App == GlobalOnlyToken ? row.IsAllApps :
                    !row.IsAllApps && string.Equals(row.AppName, App, StringComparison.OrdinalIgnoreCase));
            return modifierMatch && appMatch &&
                row.SearchableText.Contains(Text.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
