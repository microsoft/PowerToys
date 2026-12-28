// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Helpers;

namespace KeyboardManagerEditorUI.Domain
{
    internal static class MappingEditorPolicy
    {
        public static bool IsConditionEligible(bool isKeyboardTrigger, IEnumerable<string> triggerKeys, MappingAction action) =>
            isKeyboardTrigger &&
            triggerKeys.Count(key => !string.IsNullOrEmpty(key)) == 1 &&
            action is MappingAction.KeyOrShortcut or MappingAction.Disable;

        public static ValidationErrorType InlineError(
            MappingAction action,
            InlineFieldState text,
            InlineFieldState url,
            InlineFieldState program)
        {
            var (field, error) = action switch
            {
                MappingAction.Text => (text, ValidationErrorType.EmptyTargetText),
                MappingAction.OpenUrl => (url, ValidationErrorType.EmptyUrl),
                MappingAction.OpenApp => (program, ValidationErrorType.EmptyProgramPath),
                _ => (default(InlineFieldState), ValidationErrorType.NoError),
            };
            return field.IsAvailable && field.IsDirty && string.IsNullOrWhiteSpace(field.Value)
                ? error : ValidationErrorType.NoError;
        }
    }
}
