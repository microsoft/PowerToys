// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Interop;

namespace KeyboardManagerEditorUI.Domain
{
    internal static class MappingSearch
    {
        public static string Project(ShortcutKeyMapping mapping, IEnumerable<string> triggerNames, IEnumerable<string>? targetNames = null)
        {
            IEnumerable<string> parts = mapping.OperationType switch
            {
                ShortcutOperationType.RemapShortcut => triggerNames.Concat(mapping.TargetKeys == "256" ? Enumerable.Empty<string>() : targetNames ?? Enumerable.Empty<string>()),
                ShortcutOperationType.RemapText => triggerNames.Append(mapping.TargetText),
                ShortcutOperationType.RunProgram => triggerNames.Append(mapping.ProgramPath).Append(mapping.ProgramArgs),
                ShortcutOperationType.OpenUri => triggerNames.Append(mapping.UriToOpen),
                _ => triggerNames,
            };
            return string.Join(" ", parts.Append(mapping.TargetApp ?? string.Empty).Where(part => !string.IsNullOrEmpty(part))).ToLowerInvariant();
        }
    }
}
