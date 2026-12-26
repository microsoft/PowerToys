// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Interop;

namespace KeyboardManagerEditorUI.Domain
{
    internal sealed class EditorDraftSession
    {
        public EditorDraftSession(MappingDraft draft, bool isEditMode = false, string? editingId = null)
        {
            Draft = draft;
            IsEditMode = isEditMode;
            EditingId = editingId;
        }

        public MappingDraft Draft { get; }

        public bool IsEditMode { get; }

        public string? EditingId { get; }

        public ValidationErrorType Validate(IMappingDraftValidation rules)
        {
            var draft = Draft;
            if (draft.Action == MappingAction.MouseClick)
            {
                return ValidationErrorType.NoError;
            }

            var keys = draft.TriggerKeys;
            bool launch = draft.Action is MappingAction.OpenApp or MappingAction.OpenUrl;
            if (draft.Action == MappingAction.OpenUrl && string.IsNullOrWhiteSpace(draft.Url))
            {
                return ValidationErrorType.EmptyUrl;
            }

            if (draft.Action == MappingAction.OpenApp && string.IsNullOrWhiteSpace(draft.ProgramPath))
            {
                return ValidationErrorType.EmptyProgramPath;
            }

            if (launch && keys.Count < 2)
            {
                return ValidationErrorType.OneKeyMapping;
            }

            if (keys.Count == 0)
            {
                return ValidationErrorType.EmptyOriginalKeys;
            }

            if (draft.Action == MappingAction.KeyOrShortcut && draft.ActionKeys.Count == 0)
            {
                return ValidationErrorType.EmptyRemappedKeys;
            }

            if (draft.Action == MappingAction.Text && string.IsNullOrEmpty(draft.Text))
            {
                return ValidationErrorType.EmptyTargetText;
            }

            if ((keys.Count > 1 && rules.ContainsOnlyModifiers(keys)) ||
                (draft.Action == MappingAction.KeyOrShortcut && draft.ActionKeys.Count > 1 && rules.ContainsOnlyModifiers(draft.ActionKeys)))
            {
                return ValidationErrorType.ModifierOnly;
            }

            if (draft.IsAppSpecific && string.IsNullOrWhiteSpace(draft.AppName))
            {
                return ValidationErrorType.EmptyAppName;
            }

            if ((keys.Count > 1 && rules.IsIllegalShortcut(keys)) ||
                (draft.Action == MappingAction.KeyOrShortcut && draft.ActionKeys.Count > 1 && rules.IsIllegalShortcut(draft.ActionKeys)))
            {
                return ValidationErrorType.IllegalShortcut;
            }

            SingleKeyRemapCondition condition = draft.Action is MappingAction.KeyOrShortcut or MappingAction.Disable
                ? draft.Condition : SingleKeyRemapCondition.Always;
            if (rules.IsDuplicate(keys, condition))
            {
                return ValidationErrorType.DuplicateMapping;
            }

            if (draft.Action != MappingAction.Text && keys.Count == 1 && rules.HasConflictingModifier(keys[0]))
            {
                return ValidationErrorType.ConflictingModifier;
            }

            if (draft.Action == MappingAction.KeyOrShortcut && rules.AreEqual(keys, draft.ActionKeys))
            {
                return ValidationErrorType.SelfMapping;
            }

            return ValidationErrorType.NoError;
        }

        public ValidationErrorType TryAccept(IMappingDraftValidation rules, out AcceptedMappingCommand? command)
        {
            command = null;

            // The dialog's Save guard precedes action-specific validation. In particular, launch
            // validators report missing payloads first when called outside the Save command.
            if (Draft.TriggerKeys.Count == 0)
            {
                return ValidationErrorType.EmptyOriginalKeys;
            }

            ValidationErrorType error = Validate(rules);
            if (error == ValidationErrorType.NoError)
            {
                command = AcceptedMappingCommand.Create(Draft, rules.GetKeyCode);
            }

            return error;
        }
    }
}
