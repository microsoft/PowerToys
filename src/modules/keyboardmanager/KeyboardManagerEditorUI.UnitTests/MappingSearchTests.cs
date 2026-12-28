// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Domain;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Interop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public sealed class MappingSearchTests
    {
        private static readonly string[] CtrlIds = { "ctrl" };
        private static readonly string[] AltIds = { "alt" };
        private static readonly string[] ShiftIds = { "shift" };
        private static readonly string[] CtrlAltIds = { "ctrl", "alt" };
        private static readonly string[] GlobalIds = { "key", "ctrl", "alt" };
        private static readonly string[] DeletedIds = { "key", "ctrl", "text" };
        private static readonly string[] SurvivingIds = { "alt", "shift" };
        private static readonly string[] KeyTextIds = { "key", "text" };
        private static readonly string[] MustSurviveIds = { "must-survive" };
        private static readonly string[] AvailabilityCalls = { "availability" };
        private static readonly string[] F13Keys = { "F13" };
        private static readonly string[] CtrlVKeys = { "Ctrl", "V" };
        private static readonly string[] CtrlAKeys = { "Ctrl", "A" };
        private static readonly string[] BKeys = { "B" };

        [TestMethod]
        [DataRow("notepad", 1)]
        [DataRow("  NOTEPAD  ", 1)]
        [DataRow("F13", 1)]
        [DataRow("F14", 1)]
        [DataRow("zzzz", 0)]
        [DataRow("", 4)]
        public void SearchUsesProductionProjectionAndTrimmedCaseInsensitivePredicate(string query, int expected)
        {
            IToggleableShortcut[] rows = SeedRows();
            string[] originalIds = rows.Select(row => row.Id).ToArray();
            Assert.AreEqual(expected, rows.Count(new MappingQuery(query).Matches));
            CollectionAssert.AreEqual(originalIds, rows.Select(row => row.Id).ToArray());
            Assert.IsTrue(rows.All(row => row.IsActive));
        }

        [TestMethod]
        public void ModifierFiltersUseTriggerCodesWithOrAndApplicationAndTextWithAnd()
        {
            IToggleableShortcut[] rows = SeedRows();
            CollectionAssert.AreEqual(CtrlIds, MatchIds(rows, new MappingQuery(Ctrl: true)));
            CollectionAssert.AreEqual(AltIds, MatchIds(rows, new MappingQuery(Alt: true)));
            CollectionAssert.AreEqual(CtrlAltIds, MatchIds(rows, new MappingQuery(Ctrl: true, Alt: true)));
            CollectionAssert.AreEqual(ShiftIds, MatchIds(rows, new MappingQuery("F17", Shift: true, App: "NOTEPAD")));
            Assert.IsEmpty(MatchIds(rows, new MappingQuery("F17", Ctrl: true, App: "notepad")));
            Assert.IsEmpty(MatchIds(rows, new MappingQuery("F15", Ctrl: true, App: "notepad")));
        }

        [TestMethod]
        [DataRow(0x11, false, true, false, false)]
        [DataRow(0xA2, false, true, false, false)]
        [DataRow(0xA3, false, true, false, false)]
        [DataRow(0x12, false, false, true, false)]
        [DataRow(0xA4, false, false, true, false)]
        [DataRow(0xA5, false, false, true, false)]
        [DataRow(0x10, false, false, false, true)]
        [DataRow(0xA0, false, false, false, true)]
        [DataRow(0xA1, false, false, false, true)]
        [DataRow(0x5B, true, false, false, false)]
        [DataRow(0x5C, true, false, false, false)]
        public void EveryExistingModifierVariantMatchesWithoutLocalizedNames(int code, bool win, bool ctrl, bool alt, bool shift)
        {
            var row = new Remapping { TriggerKeyCodes = new[] { code, 0x7C }, SearchableText = "localized names" };
            Assert.IsTrue(new MappingQuery(Win: win, Ctrl: ctrl, Alt: alt, Shift: shift).Matches(row));
        }

        [TestMethod]
        public void ModifierInTargetDoesNotMatchTriggerFilter()
        {
            var mapping = new ShortcutKeyMapping { OriginalKeys = "124", TargetKeys = "162;86" };
            var row = new Remapping
            {
                TriggerKeyCodes = new[] { 124 },
                SearchableText = MappingSearch.Project(mapping, F13Keys, CtrlVKeys),
            };
            Assert.IsTrue(new MappingQuery("Ctrl").Matches(row));
            Assert.IsFalse(new MappingQuery(Ctrl: true).Matches(row));
        }

        [TestMethod]
        public void GlobalSpecificAndClearedFiltersRecoverAllRowsWithoutChangingSource()
        {
            IToggleableShortcut[] rows = SeedRows();
            CollectionAssert.AreEqual(GlobalIds, MatchIds(rows, new MappingQuery(App: MappingQuery.GlobalOnlyToken)));
            CollectionAssert.AreEqual(ShiftIds, MatchIds(rows, new MappingQuery(App: "NOTEPAD")));
            Assert.IsEmpty(MatchIds(rows, new MappingQuery("zzzz")));
            Assert.AreEqual(4, MatchIds(rows, new MappingQuery()).Length);
            Assert.AreEqual(4, rows.Length);
            Assert.IsTrue(rows.All(row => row.IsActive));
        }

        [TestMethod]
        public void ProjectionUsesOnlyCategorySpecificFields()
        {
            var mapping = new ShortcutKeyMapping
            {
                TargetKeys = "66",
                TargetApp = "Notepad",
                TargetText = "replacement text",
                ProgramPath = @"C:\Tools\app.exe",
                ProgramArgs = "--argument",
                StartInDirectory = "excluded-directory",
                UriToOpen = "https://example.com/route",
            };
            string Project(ShortcutOperationType operation)
            {
                mapping.OperationType = operation;
                return MappingSearch.Project(mapping, CtrlAKeys, BKeys);
            }

            Assert.AreEqual("ctrl a b notepad", Project(ShortcutOperationType.RemapShortcut));
            Assert.AreEqual("ctrl a replacement text notepad", Project(ShortcutOperationType.RemapText));
            Assert.AreEqual(@"ctrl a c:\tools\app.exe --argument notepad", Project(ShortcutOperationType.RunProgram));
            Assert.AreEqual("ctrl a https://example.com/route notepad", Project(ShortcutOperationType.OpenUri));
            mapping.TargetKeys = "256";
            Assert.AreEqual("ctrl a notepad", Project(ShortcutOperationType.RemapShortcut), "Disable must not search a synthetic target key name.");
        }

        [TestMethod]
        public void BulkDeletePlanUsesOnlyCurrentSelectedItemsAcrossSectionsAndKeepsHiddenUnselectedIds()
        {
            var rows = SeedRows().ToList();
            var text = new TextMapping { Id = "text", SearchableText = "f18 bulk fixture", IsActive = true, IsAllApps = true };
            rows.Add(text);
            var selection = new List<IToggleableShortcut> { rows[0], rows[1] };
            IReadOnlyList<string> plan = MappingSelection.PlanDelete(selection, Array.Empty<IToggleableShortcut>(), new[] { text });
            selection.Clear();
            CollectionAssert.AreEqual(DeletedIds, plan.ToArray(), "The plan must be a snapshot before deletion changes selection.");
            var survivors = rows.Where(row => !plan.Contains(row.Id)).ToArray();
            CollectionAssert.AreEqual(SurvivingIds, survivors.Select(row => row.Id).ToArray());
            Assert.IsFalse(new MappingQuery(App: MappingQuery.GlobalOnlyToken).Matches(survivors[1]), "The hidden app-specific UUID must survive.");
            Assert.IsTrue(new MappingQuery(App: MappingQuery.GlobalOnlyToken).Matches(survivors[0]), "The visible but unselected UUID must survive.");
            Assert.AreEqual(5, rows.Count, "Planning is not a storage mutation.");
        }

        [TestMethod]
        public void SelectionPlanDoesNotInventVisibilityOrDeduplicationPolicy()
        {
            var hiddenSelected = new Remapping { Id = "selected-before-filter", IsAllApps = false, AppName = "notepad" };
            IReadOnlyList<string> plan = MappingSelection.PlanDelete(new[] { hiddenSelected }, new[] { hiddenSelected });
            CollectionAssert.AreEqual(new[] { hiddenSelected.Id, hiddenSelected.Id }, plan.ToArray());
            Assert.IsEmpty(MappingSelection.PlanDelete(Array.Empty<IToggleableShortcut>()));
        }

        [TestMethod]
        [DataRow(false, true)]
        [DataRow(true, false)]
        public void CancelledOrUnavailableBulkDeleteDoesNotReadSelectionOrDelete(bool confirmed, bool available)
        {
            var events = new List<string>();
            bool executed = MappingSelection.DeleteConfirmed(
                confirmed,
                () =>
                {
                    events.Add("availability");
                    return available;
                },
                () =>
                {
                    events.Add("selection");
                    return MustSurviveIds;
                },
                id => events.Add("delete:" + id));
            Assert.IsFalse(executed);
            CollectionAssert.AreEqual(confirmed ? AvailabilityCalls : Array.Empty<string>(), events);
        }

        [TestMethod]
        public void ConfirmedBulkDeleteSnapshotsAllSectionIdsBeforeFirstDeletionChangesSelection()
        {
            var selected = new List<IToggleableShortcut> { new Remapping { Id = "key" }, new TextMapping { Id = "text" } };
            var deleted = new List<string>();
            Assert.IsTrue(MappingSelection.DeleteConfirmed(
                true,
                () => true,
                () => MappingSelection.PlanDelete(selected),
                id =>
                {
                    deleted.Add(id);
                    selected.Clear();
                }));
            CollectionAssert.AreEqual(KeyTextIds, deleted);
        }

        private static string[] MatchIds(IEnumerable<IToggleableShortcut> rows, MappingQuery query) =>
            rows.Where(query.Matches).Select(row => row.Id).ToArray();

        private static IToggleableShortcut[] SeedRows() =>
        [
            Row("key", "124", "125", "F13", "F14"),
            Row("ctrl", "162;126", "162;86", "Ctrl;F15", "Ctrl;V"),
            Row("alt", "164;127", "87", "Alt;F16", "W"),
            Row("shift", "160;128", "81", "Shift;F17", "Q", "notepad"),
        ];

        private static Remapping Row(string id, string original, string target, string trigger, string targetNames, string app = "")
        {
            var mapping = new ShortcutKeyMapping { OriginalKeys = original, TargetKeys = target, TargetApp = app };
            return new Remapping
            {
                Id = id,
                Shortcut = trigger.Split(';').ToList(),
                RemappedKeys = targetNames.Split(';').ToList(),
                IsAllApps = string.IsNullOrEmpty(app),
                AppName = app,
                TriggerKeyCodes = original.Split(';').Select(int.Parse).ToArray(),
                SearchableText = MappingSearch.Project(mapping, trigger.Split(';'), targetNames.Split(';')),
            };
        }
    }
}
