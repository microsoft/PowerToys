// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using KeyboardManagerEditorUI.Interop;

namespace KeyboardManagerEditorUI.Domain
{
    // Platform rules stay at the native boundary. Fakes characterize ordering, not chord legality.
    internal interface IMappingDraftValidation
    {
        bool ContainsOnlyModifiers(IReadOnlyList<string> keys);

        bool IsIllegalShortcut(IReadOnlyList<string> keys);

        bool IsDuplicate(IReadOnlyList<string> keys, SingleKeyRemapCondition condition);

        bool HasConflictingModifier(string key);

        bool AreEqual(IReadOnlyList<string> original, IReadOnlyList<string> target);

        int GetKeyCode(string name);
    }
}
