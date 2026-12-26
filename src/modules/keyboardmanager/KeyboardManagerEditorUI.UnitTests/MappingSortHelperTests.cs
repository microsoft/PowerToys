// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public class MappingSortHelperTests
    {
        private static readonly string[] ExpectedDefaultOrder = ["1", "2", "3"];
        private static readonly string[] ExpectedAscendingOrder =
        [
            "a-lower",
            "alt-single",
            "alt-a",
            "ctrl-a-global",
            "ctrl-a-code",
            "ctrl-a-notepad",
            "ctrl-left-a",
            "win-a",
        ];

        private static readonly string[] ExpectedDescendingOrder = ["win-z", "ctrl-a", "alt-b"];

        [TestMethod]
        public void Sort_Default_PreservesOriginalOrder()
        {
            var items = new[]
            {
                CreateRemapping("1", ["Win", "Z"]),
                CreateRemapping("2", ["Alt", "A"]),
                CreateRemapping("3", ["Ctrl", "B"]),
            };

            var sortedIds = MappingSortHelper.Sort(items, MappingSortOrder.Default, StringComparer.OrdinalIgnoreCase)
                .Select(item => item.Id)
                .ToArray();

            CollectionAssert.AreEqual(ExpectedDefaultOrder, sortedIds);
        }

        [TestMethod]
        public void Sort_AlphabeticalAscending_OrdersByTriggerKeysThenScope()
        {
            var items = new[]
            {
                CreateRemapping("win-a", ["Win", "A"]),
                CreateRemapping("ctrl-left-a", ["Ctrl (Left)", "A"]),
                CreateRemapping("ctrl-a-notepad", ["Ctrl", "A"], appName: "notepad.exe"),
                CreateRemapping("ctrl-a-global", ["Ctrl", "A"]),
                CreateRemapping("ctrl-a-code", ["Ctrl", "A"], appName: "code.exe"),
                CreateRemapping("alt-single", ["Alt"]),
                CreateRemapping("alt-a", ["Alt", "A"]),
                CreateRemapping("a-lower", ["a"]),
            };

            var sortedIds = MappingSortHelper.Sort(items, MappingSortOrder.AlphabeticalAscending, StringComparer.OrdinalIgnoreCase)
                .Select(item => item.Id)
                .ToArray();

            CollectionAssert.AreEqual(ExpectedAscendingOrder, sortedIds);
        }

        [TestMethod]
        public void Sort_AlphabeticalDescending_ReversesAlphabeticalOrder()
        {
            var items = new[]
            {
                CreateRemapping("ctrl-a", ["Ctrl", "A"]),
                CreateRemapping("win-z", ["Win", "Z"]),
                CreateRemapping("alt-b", ["Alt", "B"]),
            };

            var sortedIds = MappingSortHelper.Sort(items, MappingSortOrder.AlphabeticalDescending, StringComparer.OrdinalIgnoreCase)
                .Select(item => item.Id)
                .ToArray();

            CollectionAssert.AreEqual(ExpectedDescendingOrder, sortedIds);
        }

        [TestMethod]
        public void NormalizeSettings_InvalidSortOrder_ResetsToDefault()
        {
            var settings = new EditorSettings
            {
                SortOrder = (MappingSortOrder)999,
            };

            bool changed = SettingsManager.NormalizeSettings(settings);

            Assert.IsTrue(changed);
            Assert.AreEqual(MappingSortOrder.Default, settings.SortOrder);
        }

        [TestMethod]
        public void NormalizeSettings_ValidSortOrder_PreservesValue()
        {
            var settings = new EditorSettings
            {
                SortOrder = MappingSortOrder.AlphabeticalAscending,
            };

            SettingsManager.NormalizeSettings(settings);

            Assert.AreEqual(MappingSortOrder.AlphabeticalAscending, settings.SortOrder);
        }

        private static Remapping CreateRemapping(string id, List<string> shortcut, string appName = "") =>
            new Remapping
            {
                Id = id,
                Shortcut = shortcut,
                IsAllApps = string.IsNullOrEmpty(appName),
                AppName = appName,
            };
    }
}
