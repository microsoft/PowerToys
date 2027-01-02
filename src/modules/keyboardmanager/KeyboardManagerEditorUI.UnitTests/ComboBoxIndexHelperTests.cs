// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Interop;
using KeyboardManagerEditorUI.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public class ComboBoxIndexHelperTests
    {
        private static readonly string[] ExpectedIfRunningUids =
        {
            "IfRunning_ShowWindow",
            "IfRunning_StartAnother",
            "IfRunning_DoNothing",
            "IfRunning_Close",
            "IfRunning_EndTask",
            "IfRunning_CloseAndEndTask",
        };

        private static readonly string[] ExpectedElevationUids =
        {
            "Elevation_Normal",
            "Elevation_Elevated",
            "Elevation_DifferentUser",
        };

        private static readonly string[] ExpectedVisibilityUids =
        {
            "Visibility_Normal",
            "Visibility_Hidden",
            "Visibility_Minimized",
            "Visibility_Maximized",
        };

        private static readonly string[] ExpectedConditionUids =
        {
            "Condition_Always",
            "Condition_Alone",
        };

        [TestMethod]
        [DataRow(0, 1, 0)]
        [DataRow(0, 6, 0)]
        [DataRow(1, 6, 1)]
        [DataRow(4, 6, 4)]
        [DataRow(5, 6, 5)]
        public void NormalizeIndex_ShouldReturnIndex_WhenWithinRange(int index, int itemCount, int expected)
        {
            Assert.AreEqual(expected, ComboBoxIndexHelper.NormalizeIndex(index, itemCount));
        }

        [TestMethod]
        [DataRow(-1, 6)]
        [DataRow(-2, 6)]
        [DataRow(int.MinValue, 6)]
        public void NormalizeIndex_ShouldReturnZero_WhenIndexIsNegative(int index, int itemCount)
        {
            Assert.AreEqual(0, ComboBoxIndexHelper.NormalizeIndex(index, itemCount));
        }

        [TestMethod]
        [DataRow(5, 5)]
        [DataRow(6, 6)]
        [DataRow(99, 6)]
        [DataRow(int.MaxValue, 6)]
        public void NormalizeIndex_ShouldReturnZero_WhenIndexExceedsItemCount(int index, int itemCount)
        {
            Assert.AreEqual(0, ComboBoxIndexHelper.NormalizeIndex(index, itemCount));
        }

        [TestMethod]
        [DataRow(0, 0)]
        [DataRow(1, 0)]
        [DataRow(-1, 0)]
        [DataRow(0, -1)]
        [DataRow(5, -1)]
        [DataRow(0, int.MinValue)]
        public void NormalizeIndex_ShouldReturnZero_WhenItemCountIsNonPositive(int index, int itemCount)
        {
            Assert.AreEqual(0, ComboBoxIndexHelper.NormalizeIndex(index, itemCount));
        }

        [TestMethod]
        [DataRow(0, 0)]
        [DataRow(1, 0)]
        [DataRow(-1, 0)]
        [DataRow(0, -1)]
        [DataRow(5, -1)]
        [DataRow(0, int.MinValue)]
        public void TryNormalizeIndex_ShouldReturnFalseAndNegativeOne_WhenItemCountIsNonPositive(int index, int itemCount)
        {
            bool result = ComboBoxIndexHelper.TryNormalizeIndex(index, itemCount, out int normalizedIndex);

            Assert.IsFalse(result);
            Assert.AreEqual(-1, normalizedIndex);
        }

        [TestMethod]
        [DataRow(0, 6, 0)]
        [DataRow(5, 6, 5)]
        [DataRow(-1, 6, 0)]
        [DataRow(int.MinValue, 6, 0)]
        [DataRow(6, 6, 0)]
        [DataRow(99, 6, 0)]
        [DataRow(int.MaxValue, 6, 0)]
        public void TryNormalizeIndex_ShouldReturnTrueAndNormalizedIndex_WhenItemCountIsPositive(int index, int itemCount, int expected)
        {
            bool result = ComboBoxIndexHelper.TryNormalizeIndex(index, itemCount, out int normalizedIndex);

            Assert.IsTrue(result);
            Assert.AreEqual(expected, normalizedIndex);
        }

        [TestMethod]
        public void EnumComboBoxMapping_ShouldBeContiguousAndFallbackOutOfRangeValues()
        {
            AssertEnumContiguityAndFallback<ShortcutKeyMapping.ProgramAlreadyRunningAction>(6);
            AssertEnumContiguityAndFallback<ShortcutKeyMapping.ElevationLevel>(3);
            AssertEnumContiguityAndFallback<ShortcutKeyMapping.StartWindowType>(4);
            AssertEnumContiguityAndFallback<SingleKeyRemapCondition>(2);
            Assert.AreEqual(5, (int)ShortcutKeyMapping.ProgramAlreadyRunningAction.CloseAndEndTask);
        }

        [TestMethod]
        public void UnifiedMappingControlXaml_ShouldMatchEnumCountsAndLocalizedResources()
        {
            string xamlPath = Path.Combine(AppContext.BaseDirectory, "TestResources", "UnifiedMappingControl.xaml");
            string reswPath = Path.Combine(AppContext.BaseDirectory, "TestResources", "Resources.resw");
            Assert.IsTrue(File.Exists(xamlPath), $"Expected XAML resource at '{xamlPath}'.");
            Assert.IsTrue(File.Exists(reswPath), $"Expected resw resource at '{reswPath}'.");

            XDocument xaml = XDocument.Load(xamlPath);
            Dictionary<string, string> resources = LoadReswEntries(reswPath);

            List<string> ifRunningUids = AssertComboBoxContract<ShortcutKeyMapping.ProgramAlreadyRunningAction>(
                xaml,
                "IfRunningComboBox",
                ExpectedIfRunningUids,
                resources);
            AssertComboBoxContract<ShortcutKeyMapping.ElevationLevel>(
                xaml,
                "ElevationComboBox",
                ExpectedElevationUids,
                resources);
            AssertComboBoxContract<ShortcutKeyMapping.StartWindowType>(
                xaml,
                "VisibilityComboBox",
                ExpectedVisibilityUids,
                resources);
            AssertComboBoxContract<SingleKeyRemapCondition>(
                xaml,
                "ConditionComboBox",
                ExpectedConditionUids,
                resources);

            Assert.AreEqual(
                "IfRunning_CloseAndEndTask",
                ifRunningUids[(int)ShortcutKeyMapping.ProgramAlreadyRunningAction.CloseAndEndTask]);
            Assert.AreEqual("Close and end task", resources["IfRunning_CloseAndEndTask.Content"]);
        }

        [TestMethod]
        public void CloseAndEndTask_ShouldRoundTripThroughJsonSerialization()
        {
            var mapping = CreateRunProgramMapping(ShortcutKeyMapping.ProgramAlreadyRunningAction.CloseAndEndTask);

            string json = JsonSerializer.Serialize(mapping);
            ShortcutKeyMapping deserialized = JsonSerializer.Deserialize<ShortcutKeyMapping>(json);

            Assert.IsNotNull(deserialized);
            Assert.AreEqual(ShortcutKeyMapping.ProgramAlreadyRunningAction.CloseAndEndTask, deserialized.IfRunningAction);
            Assert.AreEqual(5, (int)deserialized.IfRunningAction);
            Assert.AreEqual(mapping, deserialized);
        }

        [TestMethod]
        public void CloseAndEndTask_ShouldAffectMappingEqualityAndCollectionComparison()
        {
            var closeAndEndTaskA = CreateRunProgramMapping(ShortcutKeyMapping.ProgramAlreadyRunningAction.CloseAndEndTask);
            var closeAndEndTaskB = CreateRunProgramMapping(ShortcutKeyMapping.ProgramAlreadyRunningAction.CloseAndEndTask);
            var endTask = CreateRunProgramMapping(ShortcutKeyMapping.ProgramAlreadyRunningAction.EndTask);

            Assert.AreEqual(closeAndEndTaskA, closeAndEndTaskB);
            Assert.AreEqual(closeAndEndTaskA.GetHashCode(), closeAndEndTaskB.GetHashCode());
            Assert.AreNotEqual(closeAndEndTaskA, endTask);

            Assert.IsTrue(KeyboardMappingService.MappingCollectionsEqual(
                Array.Empty<KeyMapping>(),
                Array.Empty<KeyMapping>(),
                Array.Empty<KeyToTextMapping>(),
                Array.Empty<KeyToTextMapping>(),
                new List<ShortcutKeyMapping> { closeAndEndTaskA },
                new List<ShortcutKeyMapping> { closeAndEndTaskB }));

            Assert.IsFalse(KeyboardMappingService.MappingCollectionsEqual(
                Array.Empty<KeyMapping>(),
                Array.Empty<KeyMapping>(),
                Array.Empty<KeyToTextMapping>(),
                Array.Empty<KeyToTextMapping>(),
                new List<ShortcutKeyMapping> { closeAndEndTaskA },
                new List<ShortcutKeyMapping> { endTask }));
        }

        [TestMethod]
        public void ReconcileMappings_ShouldUpdateInPlace_WhenOnlyIfRunningActionChangesToCloseAndEndTask()
        {
            const string mappingId = "run-program-id";
            var existing = CreateRunProgramMapping(ShortcutKeyMapping.ProgramAlreadyRunningAction.EndTask);
            var updated = CreateRunProgramMapping(ShortcutKeyMapping.ProgramAlreadyRunningAction.CloseAndEndTask);
            var settings = new EditorSettings
            {
                ShortcutSettingsDictionary = new Dictionary<string, ShortcutSettings>
                {
                    [mappingId] = new ShortcutSettings
                    {
                        Id = mappingId,
                        Shortcut = existing,
                        IsActive = true,
                    },
                },
                ShortcutsByOperationType = new Dictionary<ShortcutOperationType, List<string>>
                {
                    [ShortcutOperationType.RunProgram] = new List<string> { mappingId },
                },
            };

            bool firstReconcileChanged = SettingsManager.ReconcileMappings(
                settings,
                new List<ShortcutKeyMapping> { updated });

            Assert.IsTrue(firstReconcileChanged);
            Assert.AreEqual(1, settings.ShortcutSettingsDictionary.Count);
            Assert.IsTrue(settings.ShortcutSettingsDictionary.TryGetValue(mappingId, out ShortcutSettings reconciledEntry));
            Assert.AreEqual(mappingId, reconciledEntry.Id);
            Assert.IsTrue(reconciledEntry.IsActive);
            Assert.AreEqual(
                ShortcutKeyMapping.ProgramAlreadyRunningAction.CloseAndEndTask,
                reconciledEntry.Shortcut.IfRunningAction);
            CollectionAssert.AreEqual(
                new List<string> { mappingId },
                settings.ShortcutsByOperationType[ShortcutOperationType.RunProgram]);

            var identical = CreateRunProgramMapping(ShortcutKeyMapping.ProgramAlreadyRunningAction.CloseAndEndTask);
            bool secondReconcileChanged = SettingsManager.ReconcileMappings(
                settings,
                new List<ShortcutKeyMapping> { identical });

            Assert.IsFalse(secondReconcileChanged);
        }

        private static void AssertEnumContiguityAndFallback<TEnum>(int expectedCount)
            where TEnum : struct, Enum
        {
            TEnum[] values = Enum.GetValues<TEnum>();
            Assert.AreEqual(expectedCount, values.Length);

            int[] numericValues = values
                .Select(value => Convert.ToInt32(value, CultureInfo.InvariantCulture))
                .OrderBy(value => value)
                .ToArray();

            for (int expectedIndex = 0; expectedIndex < expectedCount; expectedIndex++)
            {
                Assert.AreEqual(expectedIndex, numericValues[expectedIndex]);
                Assert.AreEqual(expectedIndex, ComboBoxIndexHelper.NormalizeIndex(expectedIndex, expectedCount));
                Assert.IsTrue(ComboBoxIndexHelper.TryNormalizeIndex(expectedIndex, expectedCount, out int normalized));
                Assert.AreEqual(expectedIndex, normalized);
            }

            Assert.AreEqual(0, ComboBoxIndexHelper.NormalizeIndex(-1, expectedCount));
            Assert.AreEqual(0, ComboBoxIndexHelper.NormalizeIndex(expectedCount, expectedCount));
            Assert.AreEqual(0, ComboBoxIndexHelper.NormalizeIndex(expectedCount + 10, expectedCount));

            Assert.IsTrue(ComboBoxIndexHelper.TryNormalizeIndex(-1, expectedCount, out int negativeFallback));
            Assert.AreEqual(0, negativeFallback);

            Assert.IsTrue(ComboBoxIndexHelper.TryNormalizeIndex(expectedCount, expectedCount, out int upperFallback));
            Assert.AreEqual(0, upperFallback);
        }

        private static List<string> AssertComboBoxContract<TEnum>(
            XDocument xaml,
            string comboBoxName,
            string[] expectedUids,
            Dictionary<string, string> resources)
            where TEnum : struct, Enum
        {
            XNamespace presentationNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

            XElement comboBox = xaml
                .Descendants(presentationNamespace + "ComboBox")
                .SingleOrDefault(element => string.Equals(
                    (string)element.Attribute(xamlNamespace + "Name"),
                    comboBoxName,
                    StringComparison.Ordinal));
            Assert.IsNotNull(comboBox, $"Expected ComboBox '{comboBoxName}' in UnifiedMappingControl.xaml.");

            List<string> actualUids = comboBox
                .Elements(presentationNamespace + "ComboBoxItem")
                .Select(item => (string)item.Attribute(xamlNamespace + "Uid"))
                .ToList();

            int enumLength = Enum.GetValues<TEnum>().Length;
            Assert.AreEqual(enumLength, actualUids.Count, $"ComboBox '{comboBoxName}' item count must match {typeof(TEnum).Name}.");
            CollectionAssert.AreEqual(expectedUids, actualUids, $"ComboBox '{comboBoxName}' x:Uid sequence mismatch.");

            foreach (string uid in actualUids)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(uid), $"ComboBox '{comboBoxName}' contains an item without x:Uid.");

                string resourceKey = uid + ".Content";
                Assert.IsTrue(resources.TryGetValue(resourceKey, out string content), $"Missing resource entry '{resourceKey}' in Resources.resw.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(content), $"Resource entry '{resourceKey}' must not be empty.");
            }

            return actualUids;
        }

        private static Dictionary<string, string> LoadReswEntries(string reswPath)
        {
            XDocument resw = XDocument.Load(reswPath);
            Assert.IsNotNull(resw.Root);

            return resw.Root
                .Elements("data")
                .ToDictionary(
                    data => (string)data.Attribute("name"),
                    data => data.Element("value")?.Value ?? string.Empty,
                    StringComparer.Ordinal);
        }

        private static ShortcutKeyMapping CreateRunProgramMapping(ShortcutKeyMapping.ProgramAlreadyRunningAction ifRunningAction)
        {
            return new ShortcutKeyMapping
            {
                OperationType = ShortcutOperationType.RunProgram,
                OriginalKeys = "162;80",
                TargetKeys = string.Empty,
                ProgramPath = @"C:\Windows\System32\notepad.exe",
                ProgramArgs = "--test",
                StartInDirectory = @"C:\Windows",
                Elevation = ShortcutKeyMapping.ElevationLevel.NonElevated,
                IfRunningAction = ifRunningAction,
                Visibility = ShortcutKeyMapping.StartWindowType.Normal,
            };
        }
    }
}
