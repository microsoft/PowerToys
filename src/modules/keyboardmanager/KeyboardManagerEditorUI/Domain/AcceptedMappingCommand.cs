// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KeyboardManagerEditorUI.Interop;

namespace KeyboardManagerEditorUI.Domain
{
    internal sealed class AcceptedMappingCommand
    {
        private readonly MappingDraft _draft;
        private readonly string _originalKeys;
        private readonly string _targetKeys;

        private AcceptedMappingCommand(MappingDraft draft, string originalKeys, string targetKeys)
        {
            _draft = draft;
            _originalKeys = originalKeys;
            _targetKeys = targetKeys;
        }

        internal static AcceptedMappingCommand? Create(MappingDraft draft, Func<string, int> getKeyCode)
        {
            string? Encode(IEnumerable<string> keys)
            {
                int[] codes = keys.Select(getKeyCode).ToArray();
                return codes.Length == 0 || codes.Contains(0) ? null :
                    string.Join(";", codes.Select(code => code.ToString(CultureInfo.InvariantCulture)));
            }

            string? original = Encode(draft.TriggerKeys);
            if (original is null)
            {
                return null;
            }

            string target = string.Empty;
            if (draft.Action == MappingAction.KeyOrShortcut)
            {
                string? encoded = Encode(draft.ActionKeys);
                if (encoded is null)
                {
                    return null;
                }

                target = encoded;
            }
            else if (draft.Action == MappingAction.Disable)
            {
                target = "256";
            }

            return new AcceptedMappingCommand(draft, original, target);
        }

        public ShortcutKeyMapping BuildMapping(bool exactMatch)
        {
            var mapping = new ShortcutKeyMapping
            {
                OriginalKeys = _originalKeys,
                ExactMatch = exactMatch,
                TargetApp = _draft.IsAppSpecific ? _draft.AppName : string.Empty,
            };
            switch (_draft.Action)
            {
                case MappingAction.KeyOrShortcut:
                case MappingAction.Disable:
                    mapping.OperationType = ShortcutOperationType.RemapShortcut;
                    mapping.TargetKeys = _targetKeys;
                    mapping.Condition = _draft.Condition;
                    break;
                case MappingAction.Text:
                    mapping.OperationType = ShortcutOperationType.RemapText;
                    mapping.TargetText = _draft.Text;
                    break;
                case MappingAction.OpenUrl:
                    mapping.OperationType = ShortcutOperationType.OpenUri;
                    mapping.UriToOpen = _draft.Url;
                    break;
                case MappingAction.OpenApp:
                    mapping.OperationType = ShortcutOperationType.RunProgram;
                    mapping.ProgramPath = _draft.ProgramPath;
                    mapping.ProgramArgs = _draft.ProgramArgs;
                    mapping.StartInDirectory = _draft.StartInDirectory;
                    mapping.Elevation = _draft.Elevation;
                    mapping.IfRunningAction = _draft.IfRunningAction;
                    mapping.Visibility = _draft.Visibility;
                    break;
                case MappingAction.MouseClick:
                    throw new NotImplementedException("Mouse click remapping is not yet supported.");
            }

            return mapping;
        }
    }
}
