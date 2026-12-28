// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using KeyboardManagerEditorUI.Interop;
using static KeyboardManagerEditorUI.Interop.ShortcutKeyMapping;

namespace KeyboardManagerEditorUI.Domain
{
    internal sealed record MappingDraft
    {
        public MappingDraft(IEnumerable<string> triggerKeys, IEnumerable<string> actionKeys)
        {
            TriggerKeys = Array.AsReadOnly(triggerKeys.ToArray());
            ActionKeys = Array.AsReadOnly(actionKeys.ToArray());
        }

        public ReadOnlyCollection<string> TriggerKeys { get; }

        public ReadOnlyCollection<string> ActionKeys { get; }

        public MappingAction Action { get; init; }

        public bool IsAppSpecific { get; init; }

        public string AppName { get; init; } = string.Empty;

        public string Text { get; init; } = string.Empty;

        public string Url { get; init; } = string.Empty;

        public string ProgramPath { get; init; } = string.Empty;

        public string ProgramArgs { get; init; } = string.Empty;

        public string StartInDirectory { get; init; } = string.Empty;

        public ElevationLevel Elevation { get; init; }

        public ProgramAlreadyRunningAction IfRunningAction { get; init; }

        public StartWindowType Visibility { get; init; }

        public SingleKeyRemapCondition Condition { get; init; }

        public bool IsInputComplete => TriggerKeys.Count > 0 && Action switch
        {
            MappingAction.KeyOrShortcut => ActionKeys.Count > 0,
            MappingAction.Text => !string.IsNullOrEmpty(Text),
            MappingAction.OpenUrl => !string.IsNullOrWhiteSpace(Url),
            MappingAction.OpenApp => !string.IsNullOrWhiteSpace(ProgramPath),
            MappingAction.Disable => true,
            _ => false,
        };
    }
}
