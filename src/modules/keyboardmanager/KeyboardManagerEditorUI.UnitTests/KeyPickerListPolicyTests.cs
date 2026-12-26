// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Domain;
using KeyboardManagerEditorUI.Interop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public sealed class KeyPickerListPolicyTests
    {
        private static readonly int[] SelectableCodes = { 174, 173, 175, 65 };
        private static readonly int[] SubmittedMatchCodes = { 174, 173, 175 };

        [TestMethod]
        public void NativeZeroKeysAreExcludedWithoutSortingOrMutatingNativeEntries()
        {
            var native = Entries();
            List<KeyNameEntry> selectable = KeyPickerListPolicy.SelectableEntries(native);
            CollectionAssert.AreEqual(SelectableCodes, selectable.Select(entry => entry.KeyCode).ToArray());
            Assert.AreEqual(6, native.Count);
            Assert.AreEqual(2, native.Count(entry => entry.KeyCode == 0));
            Assert.AreSame(native[1], selectable[0]);
        }

        [TestMethod]
        [DataRow(null, 4)]
        [DataRow("", 4)]
        [DataRow(" \t ", 4)]
        [DataRow("  vOLuME  ", 3)]
        [DataRow("MUTE", 1)]
        [DataRow("volume up", 1)]
        [DataRow("missing", 0)]
        public void FilterTrimsQueryAndMatchesNamesIgnoringCaseWithoutChangingSource(string query, int expected)
        {
            var selectable = KeyPickerListPolicy.SelectableEntries(Entries());
            List<KeyNameEntry> filtered = KeyPickerListPolicy.Filter(selectable, query);
            Assert.AreEqual(expected, filtered.Count);
            CollectionAssert.AreEqual(SelectableCodes, selectable.Select(entry => entry.KeyCode).ToArray());
        }

        [TestMethod]
        public void SubmittedQuerySelectsItsOwnMatchInsteadOfDeferredDisplayedResults()
        {
            var selectable = KeyPickerListPolicy.SelectableEntries(Entries());
            var deferredDisplayed = KeyPickerListPolicy.Filter(selectable, "volume");
            KeyNameEntry submitted = KeyPickerListPolicy.SubmittedEntry(selectable, " A ");
            Assert.IsNotNull(submitted);
            Assert.AreEqual(65, submitted.KeyCode);
            Assert.AreEqual(174, deferredDisplayed[0].KeyCode);
            CollectionAssert.AreEqual(SubmittedMatchCodes, deferredDisplayed.Select(entry => entry.KeyCode).ToArray());
        }

        [TestMethod]
        [DataRow("volume", 174)]
        [DataRow("UP", 175)]
        [DataRow(null, 174)]
        [DataRow("missing", -1)]
        public void SubmittedQueryKeepsNativeFirstMatchOrderAndReturnsNoSelectionForNoMatch(string query, int expectedCode)
        {
            var selectable = KeyPickerListPolicy.SelectableEntries(Entries());
            KeyNameEntry submitted = KeyPickerListPolicy.SubmittedEntry(selectable, query);
            Assert.AreEqual(expectedCode, submitted?.KeyCode ?? -1);
        }

        [TestMethod]
        public void EmptyNativeListCannotProduceASelection()
        {
            var selectable = KeyPickerListPolicy.SelectableEntries(Array.Empty<KeyNameEntry>());
            Assert.IsEmpty(KeyPickerListPolicy.Filter(selectable, string.Empty));
            Assert.IsNull(KeyPickerListPolicy.SubmittedEntry(selectable, "A"));
        }

        private static List<KeyNameEntry> Entries() =>
        [
            new(0, "None"),
            new(174, "Volume Down"),
            new(173, "Volume Mute"),
            new(0, "Synthetic invalid entry"),
            new(175, "Volume Up"),
            new(65, "A"),
        ];
    }
}
