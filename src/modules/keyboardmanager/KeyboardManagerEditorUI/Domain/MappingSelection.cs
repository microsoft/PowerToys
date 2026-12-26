// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Helpers;

namespace KeyboardManagerEditorUI.Domain
{
    internal static class MappingSelection
    {
        public static bool DeleteConfirmed(
            bool confirmed,
            Func<bool> canDelete,
            Func<IReadOnlyList<string>> captureSelectedIds,
            Action<string> delete)
        {
            if (!confirmed || !canDelete())
            {
                return false;
            }

            IReadOnlyList<string> ids = captureSelectedIds();
            foreach (string id in ids)
            {
                delete(id);
            }

            return true;
        }

        // The adapter passes the current WinUI SelectedItems, not backing/filtered rows.
        // Preserve section order and duplicate identities exactly as the original bulk path.
        public static IReadOnlyList<string> PlanDelete(params IEnumerable<IToggleableShortcut>[] selectedSections) =>
            Array.AsReadOnly(selectedSections.SelectMany(section => section).Select(row => row.Id).ToArray());
    }
}
