// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KeyboardManagerEditorUI.Domain;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Interop;
using KeyboardManagerEditorUI.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static KeyboardManagerEditorUI.Interop.ShortcutKeyMapping;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public sealed class EditorDraftSessionTests
    {
        private static readonly string[] ModifierCalls = { "modifiers" };
        private static readonly string[] ModifierLegalityCalls = { "modifiers", "illegal" };
        private static readonly string[] DuplicateCalls = { "duplicate" };
        private static readonly string[] DuplicateConflictCalls = { "duplicate", "conflict" };
        private static readonly string[] DuplicateConflictSelfCalls = { "duplicate", "conflict", "equal" };

        [TestMethod]
        [DataRow(0, "", "B", false)]
        [DataRow(0, "A", "", false)]
        [DataRow(0, "A", "B", true)]
        [DataRow(1, "A", "", false)]
        [DataRow(1, "A", " ", true)]
        [DataRow(2, "A", " ", false)]
        [DataRow(2, "A", "https://example.com", true)]
        [DataRow(3, "A", " ", false)]
        [DataRow(3, "A", "notepad.exe", true)]
        [DataRow(4, "A", "B", false)]
        [DataRow(5, "A", "", true)]
        public void InputCompletenessPreservesActionSpecificWhitespace(int action, string trigger, string payload, bool expected)
        {
            var draft = Draft((MappingAction)action, trigger, payload);
            Assert.AreEqual(expected, draft.IsInputComplete);
        }

        [TestMethod]
        public void DraftCopiesMutableKeyListsAndAcceptedCommandDoesNotExposeSavedMapping()
        {
            var triggers = new List<string> { "A" };
            var targets = new List<string> { "B" };
            var draft = new MappingDraft(triggers, targets) { Condition = SingleKeyRemapCondition.Alone };
            triggers[0] = "D";
            targets.Clear();
            var session = new EditorDraftSession(draft, true, "edited-id");
            Assert.AreEqual(ValidationErrorType.NoError, session.TryAccept(new Boundary(), out var command));
            Assert.IsNotNull(command);

            var first = command.BuildMapping(exactMatch: true);
            first.TargetKeys = "67";
            var second = command.BuildMapping(exactMatch: true);
            Assert.AreEqual("65", second.OriginalKeys);
            Assert.AreEqual("66", second.TargetKeys);
            Assert.AreEqual(SingleKeyRemapCondition.Alone, second.Condition);
            Assert.IsTrue(second.ExactMatch);
            Assert.IsTrue(session.IsEditMode);
            Assert.AreEqual("edited-id", session.EditingId);
        }

        [TestMethod]
        [DataRow(0, "", "", ValidationErrorType.EmptyOriginalKeys)]
        [DataRow(0, "Ctrl;A", "", ValidationErrorType.EmptyRemappedKeys)]
        [DataRow(1, "", "", ValidationErrorType.EmptyOriginalKeys)]
        [DataRow(1, "Ctrl;A", "", ValidationErrorType.EmptyTargetText)]
        [DataRow(2, "", "", ValidationErrorType.EmptyUrl)]
        [DataRow(2, "", "https://example.com", ValidationErrorType.OneKeyMapping)]
        [DataRow(2, "A", "https://example.com", ValidationErrorType.OneKeyMapping)]
        [DataRow(3, "", "", ValidationErrorType.EmptyProgramPath)]
        [DataRow(3, "A", "notepad.exe", ValidationErrorType.OneKeyMapping)]
        [DataRow(5, "", "", ValidationErrorType.EmptyOriginalKeys)]
        public void MissingFieldsPrecedePlatformValidation(int action, string trigger, string payload, ValidationErrorType expected)
        {
            var boundary = new Boundary { ModifiersOnly = true, Illegal = true, Duplicate = true, Conflict = true, Equal = true };
            var session = new EditorDraftSession(Draft((MappingAction)action, trigger, payload) with { IsAppSpecific = true });
            Assert.AreEqual(expected, session.Validate(boundary));
            Assert.IsEmpty(boundary.Calls);
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(1)]
        [DataRow(2)]
        [DataRow(3)]
        [DataRow(5)]
        public void SaveCommandEmptyTriggerGuardPrecedesEveryActionSpecificPayloadError(int action)
        {
            var boundary = new Boundary { Illegal = true, Duplicate = true };
            var session = new EditorDraftSession(Draft((MappingAction)action, string.Empty, string.Empty));
            Assert.AreEqual(ValidationErrorType.EmptyOriginalKeys, session.TryAccept(boundary, out var command));
            Assert.IsNull(command);
            Assert.IsEmpty(boundary.Calls);
        }

        [TestMethod]
        public void ModifierOnlyPrecedesMissingAppAndIllegalShortcut()
        {
            var boundary = new Boundary { ModifiersOnly = true, Illegal = true };
            var draft = Draft(MappingAction.KeyOrShortcut, "Ctrl;A", "B") with { IsAppSpecific = true };
            Assert.AreEqual(ValidationErrorType.ModifierOnly, new EditorDraftSession(draft).Validate(boundary));
            CollectionAssert.AreEqual(ModifierCalls, boundary.Calls);
        }

        [TestMethod]
        public void MissingAppPrecedesNativeLegalityAndRecoversWhenNamed()
        {
            var draft = Draft(MappingAction.KeyOrShortcut, "Ctrl;A", "D") with { IsAppSpecific = true };
            var boundary = new Boundary { Illegal = true };
            Assert.IsTrue(draft.IsInputComplete, "Completeness intentionally does not replace full scope validation.");
            Assert.AreEqual(ValidationErrorType.EmptyAppName, new EditorDraftSession(draft).Validate(boundary));
            Assert.IsFalse(boundary.Calls.Contains("illegal"));
            Assert.AreEqual(ValidationErrorType.IllegalShortcut, new EditorDraftSession(draft with { AppName = "notepad" }).Validate(boundary));
            boundary.Illegal = false;
            Assert.AreEqual(ValidationErrorType.NoError, new EditorDraftSession(draft with { AppName = "notepad" }).Validate(boundary));
        }

        [TestMethod]
        public void NativeLegalityResultPrecedesDuplicateWithoutPretendingToValidateChordRules()
        {
            var boundary = new Boundary { Illegal = true, Duplicate = true };
            Assert.AreEqual(
                ValidationErrorType.IllegalShortcut,
                new EditorDraftSession(Draft(MappingAction.KeyOrShortcut, "Ctrl;A", "B")).TryAccept(boundary, out var command));
            Assert.IsNull(command);
            CollectionAssert.AreEqual(ModifierLegalityCalls, boundary.Calls);
        }

        [TestMethod]
        public void DuplicatePrecedesModifierConflictWhichPrecedesSelfMapping()
        {
            var session = new EditorDraftSession(Draft(MappingAction.KeyOrShortcut, "A", "A"));
            var boundary = new Boundary { Duplicate = true, Conflict = true, Equal = true };
            Assert.AreEqual(ValidationErrorType.DuplicateMapping, session.Validate(boundary));
            CollectionAssert.AreEqual(DuplicateCalls, boundary.Calls);
            boundary.Duplicate = false;
            boundary.Calls.Clear();
            Assert.AreEqual(ValidationErrorType.ConflictingModifier, session.Validate(boundary));
            CollectionAssert.AreEqual(DuplicateConflictCalls, boundary.Calls);
            boundary.Conflict = false;
            boundary.Calls.Clear();
            Assert.AreEqual(ValidationErrorType.SelfMapping, session.Validate(boundary));
            CollectionAssert.AreEqual(DuplicateConflictSelfCalls, boundary.Calls);
        }

        [TestMethod]
        public void TargetShortcutAlsoConsultsNativeModifierAndLegalityBoundary()
        {
            var boundary = new Boundary { Illegal = true };
            var session = new EditorDraftSession(Draft(MappingAction.KeyOrShortcut, "A", "Ctrl;B"));
            Assert.AreEqual(ValidationErrorType.IllegalShortcut, session.Validate(boundary));
            CollectionAssert.AreEqual(ModifierLegalityCalls, boundary.Calls);
            boundary.ModifiersOnly = true;
            Assert.AreEqual(ValidationErrorType.ModifierOnly, session.Validate(boundary));
        }

        [TestMethod]
        public void TextDoesNotApplySingleKeyModifierConflictOrSelfMapping()
        {
            var boundary = new Boundary { Conflict = true, Equal = true };
            Assert.AreEqual(ValidationErrorType.NoError, new EditorDraftSession(Draft(MappingAction.Text, "A", "A")).Validate(boundary));
            CollectionAssert.AreEqual(DuplicateCalls, boundary.Calls);
        }

        [TestMethod]
        [DataRow(0, 0)]
        [DataRow(0, 1)]
        [DataRow(5, 0)]
        [DataRow(5, 1)]
        public void KeyAndDisablePreserveConditionAndExactMatch(int action, int condition)
        {
            var boundary = new Boundary();
            var draft = Draft((MappingAction)action, "A", "B") with { Condition = (SingleKeyRemapCondition)condition };
            Assert.AreEqual(ValidationErrorType.NoError, new EditorDraftSession(draft).TryAccept(boundary, out var command));
            Assert.IsNotNull(command);
            var mapping = command.BuildMapping(exactMatch: true);
            Assert.AreEqual("65", mapping.OriginalKeys);
            Assert.AreEqual(action == 5 ? "256" : "66", mapping.TargetKeys);
            Assert.AreEqual((SingleKeyRemapCondition)condition, mapping.Condition);
            Assert.AreEqual((SingleKeyRemapCondition)condition, boundary.LastCondition);
            Assert.IsTrue(mapping.ExactMatch);
        }

        [TestMethod]
        [DataRow(1)]
        [DataRow(2)]
        [DataRow(3)]
        public void SpecialActionsKeepCanonicalTargetAndOnlyTheirOwnOperationFields(int action)
        {
            var draft = Draft((MappingAction)action, "Ctrl;A", "payload") with
            {
                IsAppSpecific = true,
                AppName = "notepad",
                ProgramArgs = "action-persistence.txt",
                StartInDirectory = @"C:\Windows",
                Elevation = ElevationLevel.DifferentUser,
                IfRunningAction = ProgramAlreadyRunningAction.CloseAndEndTask,
                Visibility = StartWindowType.Maximized,
                Condition = SingleKeyRemapCondition.Alone,
            };
            var boundary = new Boundary();
            Assert.AreEqual(ValidationErrorType.NoError, new EditorDraftSession(draft).TryAccept(boundary, out var command));
            Assert.IsNotNull(command);
            var mapping = command.BuildMapping(exactMatch: true);
            Assert.AreEqual("162;65", mapping.OriginalKeys);
            Assert.AreEqual(string.Empty, mapping.TargetKeys);
            Assert.AreEqual("notepad", mapping.TargetApp);
            Assert.AreEqual(SingleKeyRemapCondition.Always, mapping.Condition);
            Assert.AreEqual(SingleKeyRemapCondition.Always, boundary.LastCondition);
            Assert.IsTrue(mapping.ExactMatch);
            Assert.AreEqual(action == 1 ? ShortcutOperationType.RemapText : action == 2 ? ShortcutOperationType.OpenUri : ShortcutOperationType.RunProgram, mapping.OperationType);
            Assert.AreEqual(action == 1 ? "payload" : string.Empty, mapping.TargetText);
            Assert.AreEqual(action == 2 ? "payload" : string.Empty, mapping.UriToOpen);
            Assert.AreEqual(action == 3 ? "payload" : string.Empty, mapping.ProgramPath);
            Assert.AreEqual(action == 3 ? "action-persistence.txt" : string.Empty, mapping.ProgramArgs);
            Assert.AreEqual(action == 3 ? @"C:\Windows" : string.Empty, mapping.StartInDirectory);
            Assert.AreEqual(action == 3 ? ElevationLevel.DifferentUser : ElevationLevel.NonElevated, mapping.Elevation);
            Assert.AreEqual(action == 3 ? ProgramAlreadyRunningAction.CloseAndEndTask : ProgramAlreadyRunningAction.ShowWindow, mapping.IfRunningAction);
            Assert.AreEqual(action == 3 ? StartWindowType.Maximized : StartWindowType.Normal, mapping.Visibility);
        }

        [TestMethod]
        [DataRow("unknown", "B")]
        [DataRow("A", "unknown")]
        public void UnresolvableKeyCannotProduceAnAcceptedCommand(string trigger, string target)
        {
            var session = new EditorDraftSession(Draft(MappingAction.KeyOrShortcut, trigger, target));
            Assert.AreEqual(ValidationErrorType.NoError, session.TryAccept(new Boundary(), out var command));
            Assert.IsNull(command, "Native name conversion failure must not become a zero-key mapping.");
        }

        [TestMethod]
        public void DuplicateAddConflictingEditAndCancelledCorrectedDraftLeaveSavedRowsUntouched()
        {
            var original = new ShortcutSettings { Id = "original", Shortcut = new ShortcutKeyMapping { OriginalKeys = "65", TargetKeys = "66" } };
            var unrelated = new ShortcutSettings { Id = "unrelated", Shortcut = new ShortcutKeyMapping { OriginalKeys = "68", TargetKeys = "69" } };
            var saved = new Dictionary<string, ShortcutSettings> { [original.Id] = original, [unrelated.Id] = unrelated };
            var duplicateAdd = new EditorDraftSession(Draft(MappingAction.KeyOrShortcut, "A", "C"));
            Assert.AreEqual(ValidationErrorType.DuplicateMapping, duplicateAdd.TryAccept(new Boundary(saved, duplicateAdd), out var rejectedAdd));
            Assert.IsNull(rejectedAdd);

            var conflictingEdit = new EditorDraftSession(Draft(MappingAction.KeyOrShortcut, "A", "E"), true, unrelated.Id);
            Assert.AreEqual(ValidationErrorType.DuplicateMapping, conflictingEdit.TryAccept(new Boundary(saved, conflictingEdit), out var rejectedEdit));
            Assert.IsNull(rejectedEdit);
            var corrected = new EditorDraftSession(Draft(MappingAction.KeyOrShortcut, "D", "C"), true, unrelated.Id);
            Assert.AreEqual(ValidationErrorType.NoError, corrected.TryAccept(new Boundary(saved, corrected), out var cancelledCommand));
            Assert.IsNotNull(cancelledCommand);
            Assert.AreEqual("67", cancelledCommand.BuildMapping(false).TargetKeys);
            Assert.AreEqual(2, saved.Count);
            Assert.AreSame(original, saved["original"]);
            Assert.AreSame(unrelated, saved["unrelated"]);
            Assert.AreEqual("66", saved["original"].Shortcut.TargetKeys);
            Assert.AreEqual("69", saved["unrelated"].Shortcut.TargetKeys);
            Assert.IsTrue(saved.Values.All(row => row.IsActive));
        }

        internal static MappingDraft Draft(MappingAction action, string trigger, string payload) =>
            new(trigger.Split(';', StringSplitOptions.RemoveEmptyEntries), payload.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                Action = action,
                Text = payload,
                Url = payload,
                ProgramPath = payload,
            };

        private sealed class Boundary : IMappingDraftValidation
        {
            private readonly Dictionary<string, ShortcutSettings> _saved;
            private readonly EditorDraftSession _session;

            public Boundary(Dictionary<string, ShortcutSettings> saved = null, EditorDraftSession session = null)
            {
                _saved = saved;
                _session = session;
            }

            public List<string> Calls { get; } = new();

            public bool ModifiersOnly { get; set; }

            public bool Illegal { get; set; }

            public bool Duplicate { get; set; }

            public bool Conflict { get; set; }

            public bool Equal { get; set; }

            public SingleKeyRemapCondition LastCondition { get; private set; }

            public bool ContainsOnlyModifiers(IReadOnlyList<string> keys)
            {
                Calls.Add("modifiers");
                return ModifiersOnly;
            }

            public bool IsIllegalShortcut(IReadOnlyList<string> keys)
            {
                Calls.Add("illegal");
                return Illegal;
            }

            public bool IsDuplicate(IReadOnlyList<string> keys, SingleKeyRemapCondition condition)
            {
                Calls.Add("duplicate");
                LastCondition = condition;
                return _saved is null || _session is null ? Duplicate :
                    DuplicateMappingHelper.IsDuplicateMapping(
                        _saved,
                        string.Join(";", keys.Select(key => GetKeyCode(key).ToString(CultureInfo.InvariantCulture))),
                        _session.IsEditMode,
                        _session.Draft.AppName,
                        _session.EditingId,
                        (first, second) => first == second,
                        condition);
            }

            public bool HasConflictingModifier(string key)
            {
                Calls.Add("conflict");
                return Conflict;
            }

            public bool AreEqual(IReadOnlyList<string> original, IReadOnlyList<string> target)
            {
                Calls.Add("equal");
                return Equal;
            }

            public int GetKeyCode(string name) => name switch
            {
                "Ctrl" => 162,
                "A" => 65,
                "B" => 66,
                "C" => 67,
                "D" => 68,
                "E" => 69,
                _ => 0,
            };
        }
    }
}
