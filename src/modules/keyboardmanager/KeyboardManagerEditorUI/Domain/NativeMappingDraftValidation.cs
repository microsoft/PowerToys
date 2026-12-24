// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Interop;

namespace KeyboardManagerEditorUI.Domain
{
    internal sealed class NativeMappingDraftValidation : IMappingDraftValidation
    {
        private readonly KeyboardMappingService _service;
        private readonly EditorDraftSession _session;

        public NativeMappingDraftValidation(KeyboardMappingService service, EditorDraftSession session)
        {
            _service = service;
            _session = session;
        }

        public bool ContainsOnlyModifiers(IReadOnlyList<string> keys) => ValidationHelper.ContainsOnlyModifierKeys(keys.ToList());

        public bool IsIllegalShortcut(IReadOnlyList<string> keys) => ValidationHelper.IsIllegalShortcut(keys.ToList(), _service);

        public bool IsDuplicate(IReadOnlyList<string> keys, SingleKeyRemapCondition condition) =>
            ValidationHelper.IsDuplicateMapping(keys.ToList(), _session.IsEditMode, _service, _session.Draft.AppName, _session.EditingId, condition);

        public bool HasConflictingModifier(string key) =>
            ValidationHelper.HasConflictingModifierMapping(key, _session.IsEditMode, _service, _session.EditingId);

        public bool AreEqual(IReadOnlyList<string> original, IReadOnlyList<string> target) =>
            ValidationHelper.IsSelfMapping(original.ToList(), target.ToList(), _service);

        public int GetKeyCode(string name) => _service.GetKeyCodeFromName(name);
    }
}
