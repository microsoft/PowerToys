// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Interop;

namespace KeyboardManagerEditorUI.Domain
{
    internal static class KeyPickerListPolicy
    {
        public static List<KeyNameEntry> SelectableEntries(IEnumerable<KeyNameEntry> nativeEntries) =>
            nativeEntries.Where(entry => entry.KeyCode != 0).ToList();

        public static List<KeyNameEntry> Filter(List<KeyNameEntry> entries, string? query)
        {
            query = query?.Trim() ?? string.Empty;
            return query.Length == 0 ? entries :
                entries.Where(entry => entry.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        public static KeyNameEntry? SubmittedEntry(List<KeyNameEntry> entries, string? submittedQuery) =>
            Filter(entries, submittedQuery).FirstOrDefault();
    }
}
