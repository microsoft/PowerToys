// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Globalization;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Interop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public class ValidationHelperTests
    {
        private const int VkA = 0x41;
        private const int VkB = 0x42;
        private const int VkC = 0x43;
        private const int VkCapsLock = 0x14;
        private const int VkControl = 0x11;
        private const int VkLWin = 0x5B;
        private const int VkRWin = 0x5C;
        private const int VkDisabled = 0x100;
        private const int VkWinBoth = 0x104;
        private const int VkNumpadEnterSigned = unchecked((int)0x8000000D);
        private const string VkNumpadEnterUnsignedString = "2147483661";

        [TestMethod]
        public void GetOrphanedKeys_ShouldReturnSourceKey_ForSingleKeyRemap()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkA, VkB),
            });

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldReturnEmptyList_ForSwappedKeyRemaps()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkA, VkB),
                CreateKeyRemap(VkB, VkA),
            });

            Assert.AreEqual(0, orphanedKeys.Count);
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldReturnSourceKey_ForDisabledKey()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkA, VkDisabled),
            });

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldEvaluateReplacementCollection_WhenEditingExistingMapping()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkB, VkA),
            });

            CollectionAssert.AreEqual(new List<int> { VkB }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldNotTreatKeyInsideShortcutTargetAsAssigned()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkA, VkB),
                CreateShortcutRemap(VkC, VkControl, VkA),
            });

            CollectionAssert.AreEqual(new List<int> { VkA, VkC }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldNotReturnSourceKey_ForAloneRemap()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkControl, VkA, SingleKeyRemapCondition.Alone),
            });

            Assert.AreEqual(0, orphanedKeys.Count);
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldNotReturnSourceKey_ForAloneDisable()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkControl, VkDisabled, SingleKeyRemapCondition.Alone),
            });

            Assert.AreEqual(0, orphanedKeys.Count);
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldTreatAloneRemapTargetAsAssigned()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkA, VkB),
                CreateKeyRemap(VkControl, VkA, SingleKeyRemapCondition.Alone),
            });

            Assert.AreEqual(0, orphanedKeys.Count);
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldEvaluateSingleKeyRemap_EvenWithRetainedTargetApp()
        {
            ShortcutKeyMapping singleKeyWithRetainedTargetApp = CreateKeyRemap(VkA, VkB);
            singleKeyWithRetainedTargetApp.TargetApp = "notepad.exe";

            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[] { singleKeyWithRetainedTargetApp });

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldWarn_WhenEditingAppSpecificShortcutToSingleKeyRetainsTargetApp()
        {
            ShortcutKeyMapping replacedShortcut = new()
            {
                OperationType = ShortcutOperationType.RemapShortcut,
                OriginalKeys = string.Join(";", VkControl, VkA),
                TargetKeys = VkB.ToString(CultureInfo.InvariantCulture),
                TargetApp = "notepad.exe",
            };
            ShortcutKeyMapping replacementSingleKey = CreateKeyRemap(VkA, VkB);
            replacementSingleKey.TargetApp = "notepad.exe";

            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new List<ShortcutKeyMapping>(),
                replacedShortcut,
                replacementSingleKey);

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldReportSourceKey_WhenConditionChangesFromAloneToAlways()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new List<ShortcutKeyMapping>(),
                CreateKeyRemap(VkA, VkB, SingleKeyRemapCondition.Alone),
                CreateKeyRemap(VkA, VkB, SingleKeyRemapCondition.Always));

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldReturnEmptyList_WhenConditionChangesFromAlwaysToAlone()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new List<ShortcutKeyMapping>(),
                CreateKeyRemap(VkA, VkB, SingleKeyRemapCondition.Always),
                CreateKeyRemap(VkA, VkB, SingleKeyRemapCondition.Alone));

            Assert.AreEqual(0, orphanedKeys.Count);
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldNormalizeWinBothTargetToLeftWin()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkB, VkWinBoth),
                CreateKeyRemap(VkLWin, VkA),
            });

            CollectionAssert.AreEqual(new List<int> { VkB }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldNotWarnForLeftWin_WhenAnotherKeyTargetsWinBoth()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new[] { CreateKeyRemap(VkB, VkWinBoth) },
                null,
                CreateKeyRemap(VkLWin, VkA));

            Assert.AreEqual(0, orphanedKeys.Count);
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldNotTreatWinBothTargetAsCoveringRightWinOrWinBothSource()
        {
            IReadOnlyList<int> rightWinOrphaned = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkB, VkWinBoth),
                CreateKeyRemap(VkRWin, VkA),
            });
            CollectionAssert.AreEqual(new List<int> { VkB, VkRWin }, new List<int>(rightWinOrphaned));

            IReadOnlyList<int> winBothOrphaned = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkB, VkWinBoth),
                CreateKeyRemap(VkWinBoth, VkA),
            });
            CollectionAssert.AreEqual(new List<int> { VkB, VkWinBoth }, new List<int>(winBothOrphaned));
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldIgnoreAlwaysMappingShadowedByAloneMapping()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateKeyRemap(VkCapsLock, VkA, SingleKeyRemapCondition.Always),
                CreateKeyRemap(VkCapsLock, VkB, SingleKeyRemapCondition.Alone),
                CreateKeyRemap(VkA, VkC, SingleKeyRemapCondition.Always),
            });

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldWarnWhenAloneMappingShadowsAlwaysMapping()
        {
            IReadOnlyList<int> addingAC = ValidationHelper.GetOrphanedKeysCausedBy(
                new[]
                {
                    CreateKeyRemap(VkCapsLock, VkA, SingleKeyRemapCondition.Always),
                    CreateKeyRemap(VkCapsLock, VkB, SingleKeyRemapCondition.Alone),
                },
                null,
                CreateKeyRemap(VkA, VkC, SingleKeyRemapCondition.Always));
            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(addingAC));

            IReadOnlyList<int> addingShadowingAlone = ValidationHelper.GetOrphanedKeysCausedBy(
                new[]
                {
                    CreateKeyRemap(VkCapsLock, VkA, SingleKeyRemapCondition.Always),
                    CreateKeyRemap(VkA, VkC, SingleKeyRemapCondition.Always),
                },
                null,
                CreateKeyRemap(VkCapsLock, VkB, SingleKeyRemapCondition.Alone));
            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(addingShadowingAlone));
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldIgnoreTextMappingShadowedByAloneMapping()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateTextRemap(VkCapsLock, "hello"),
                CreateKeyRemap(VkCapsLock, VkB, SingleKeyRemapCondition.Alone),
            });

            Assert.AreEqual(0, orphanedKeys.Count);
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldAcceptNativeUnsignedTargetKeyCode()
        {
            ShortcutKeyMapping nativeUnsignedTarget = new()
            {
                OperationType = ShortcutOperationType.RemapShortcut,
                OriginalKeys = VkA.ToString(CultureInfo.InvariantCulture),
                TargetKeys = VkNumpadEnterUnsignedString,
            };

            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[] { nativeUnsignedTarget });

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldMatchSignedSourceWithNativeUnsignedTargetKeyCode()
        {
            ShortcutKeyMapping nativeUnsignedTarget = new()
            {
                OperationType = ShortcutOperationType.RemapShortcut,
                OriginalKeys = VkA.ToString(CultureInfo.InvariantCulture),
                TargetKeys = VkNumpadEnterUnsignedString,
            };
            ShortcutKeyMapping signedNumpadSource = CreateKeyRemap(VkNumpadEnterSigned, VkB);

            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                nativeUnsignedTarget,
                signedNumpadSource,
            });

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldAcceptNativeUnsignedKeyCodeInShortcutTarget()
        {
            ShortcutKeyMapping nativeUnsignedShortcutTarget = new()
            {
                OperationType = ShortcutOperationType.RemapShortcut,
                OriginalKeys = VkA.ToString(CultureInfo.InvariantCulture),
                TargetKeys = $"{VkControl};{VkNumpadEnterUnsignedString}",
            };

            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[] { nativeUnsignedShortcutTarget });

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldIgnoreKeysAlreadyOrphanedByOtherMappings()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new[] { CreateKeyRemap(VkA, VkB) },
                null,
                CreateKeyRemap(VkC, VkDisabled));

            CollectionAssert.AreEqual(new List<int> { VkC }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldReturnEmptyList_WhenNewMappingCompletesASwap()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new[] { CreateKeyRemap(VkA, VkB) },
                null,
                CreateKeyRemap(VkB, VkA));

            Assert.AreEqual(0, orphanedKeys.Count);
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldReturnKeyNewlyOrphanedByEdit()
        {
            // Editing B -> A into B -> C breaks the A/B swap, so A loses its assignment.
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new[] { CreateKeyRemap(VkA, VkB) },
                CreateKeyRemap(VkB, VkA),
                CreateKeyRemap(VkB, VkC));

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldReturnOwnSourceKey_WhenItWasAlreadyOrphaned()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new List<ShortcutKeyMapping>(),
                CreateKeyRemap(VkA, VkB),
                CreateKeyRemap(VkA, VkC));

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldReturnEmptyList_ForMultiKeyTrigger()
        {
            ShortcutKeyMapping shortcutTrigger = CreateKeyRemap(VkA, VkB);
            shortcutTrigger.OriginalKeys = string.Join(";", VkControl, VkC);

            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new List<ShortcutKeyMapping>(),
                null,
                shortcutTrigger);

            Assert.AreEqual(0, orphanedKeys.Count);
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldReturnSourceKey_ForKeyToTextRemap()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateTextRemap(VkA, "hello"),
            });

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeys_ShouldIgnoreKeyToTextRemap_WithEmptyText()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeys(new[]
            {
                CreateTextRemap(VkA, string.Empty),
            });

            Assert.AreEqual(0, orphanedKeys.Count);
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldReturnSourceKey_ForNewKeyToTextRemap()
        {
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new List<ShortcutKeyMapping>(),
                null,
                CreateTextRemap(VkA, "hello"));

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldReturnNewlyOrphanedKey_WhenEditingSwapIntoMultiKeyShortcut()
        {
            ShortcutKeyMapping multiKeyReplacement = CreateKeyRemap(VkB, VkA);
            multiKeyReplacement.OriginalKeys = string.Join(";", VkControl, VkB);

            // Editing B -> A into Ctrl+B -> A breaks the A/B swap, so A becomes orphaned.
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new[] { CreateKeyRemap(VkA, VkB) },
                CreateKeyRemap(VkB, VkA),
                multiKeyReplacement);

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldReturnNewlyOrphanedKey_WhenEditingSwapIntoOpenUrlOrOpenApp()
        {
            ShortcutKeyMapping openUrlReplacement = new()
            {
                OperationType = ShortcutOperationType.OpenUri,
                OriginalKeys = VkB.ToString(CultureInfo.InvariantCulture),
                UriToOpen = "https://example.com",
            };
            ShortcutKeyMapping openAppReplacement = new()
            {
                OperationType = ShortcutOperationType.RunProgram,
                OriginalKeys = VkB.ToString(CultureInfo.InvariantCulture),
                ProgramPath = "notepad.exe",
            };

            IReadOnlyList<int> orphanedByUrl = ValidationHelper.GetOrphanedKeysCausedBy(
                new[] { CreateKeyRemap(VkA, VkB) },
                CreateKeyRemap(VkB, VkA),
                openUrlReplacement);
            IReadOnlyList<int> orphanedByApp = ValidationHelper.GetOrphanedKeysCausedBy(
                new[] { CreateKeyRemap(VkA, VkB) },
                CreateKeyRemap(VkB, VkA),
                openAppReplacement);

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedByUrl));
            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedByApp));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldReturnNewlyOrphanedKey_WhenEditingAloneTargetProviderIntoNonSingleKey()
        {
            ShortcutKeyMapping multiKeyReplacement = CreateKeyRemap(VkCapsLock, VkA);
            multiKeyReplacement.OriginalKeys = string.Join(";", VkControl, VkCapsLock);

            // CapsLock -> A (Alone) previously provided A; editing it into a shortcut leaves A orphaned.
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new[] { CreateKeyRemap(VkA, VkB) },
                CreateKeyRemap(VkCapsLock, VkA, SingleKeyRemapCondition.Alone),
                multiKeyReplacement);

            CollectionAssert.AreEqual(new List<int> { VkA }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldReturnNewlyOrphanedKey_WhenEditingAloneShadowIntoNonSingleKey()
        {
            ShortcutKeyMapping openUrlReplacement = new()
            {
                OperationType = ShortcutOperationType.OpenUri,
                OriginalKeys = VkCapsLock.ToString(CultureInfo.InvariantCulture),
                UriToOpen = "https://example.com",
            };

            // Removing CapsLock -> B (Alone) exposes the shadowed CapsLock -> A (Always), leaving CapsLock orphaned.
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new[] { CreateKeyRemap(VkCapsLock, VkA, SingleKeyRemapCondition.Always) },
                CreateKeyRemap(VkCapsLock, VkB, SingleKeyRemapCondition.Alone),
                openUrlReplacement);

            CollectionAssert.AreEqual(new List<int> { VkCapsLock }, new List<int>(orphanedKeys));
        }

        [TestMethod]
        public void GetOrphanedKeysCausedBy_ShouldNotReportPreExistingOrphans_WhenEditingSingleKeyIntoNonSingleKey()
        {
            ShortcutKeyMapping openUrlReplacement = new()
            {
                OperationType = ShortcutOperationType.OpenUri,
                OriginalKeys = VkB.ToString(CultureInfo.InvariantCulture),
                UriToOpen = "https://example.com",
            };

            // A is already orphaned before the edit; editing B -> C into OpenUrl should not report A or B.
            IReadOnlyList<int> orphanedKeys = ValidationHelper.GetOrphanedKeysCausedBy(
                new[] { CreateKeyRemap(VkA, VkC) },
                CreateKeyRemap(VkB, VkC),
                openUrlReplacement);

            Assert.AreEqual(0, orphanedKeys.Count);
        }

        private static ShortcutKeyMapping CreateKeyRemap(int originalKey, int targetKey, SingleKeyRemapCondition condition = SingleKeyRemapCondition.Always) =>
            new()
            {
                OperationType = ShortcutOperationType.RemapShortcut,
                OriginalKeys = originalKey.ToString(CultureInfo.InvariantCulture),
                TargetKeys = targetKey.ToString(CultureInfo.InvariantCulture),
                Condition = condition,
            };

        private static ShortcutKeyMapping CreateShortcutRemap(int originalKey, params int[] targetKeys) =>
            new()
            {
                OperationType = ShortcutOperationType.RemapShortcut,
                OriginalKeys = originalKey.ToString(CultureInfo.InvariantCulture),
                TargetKeys = string.Join(";", targetKeys),
            };

        private static ShortcutKeyMapping CreateTextRemap(int originalKey, string text) =>
            new()
            {
                OperationType = ShortcutOperationType.RemapText,
                OriginalKeys = originalKey.ToString(CultureInfo.InvariantCulture),
                TargetText = text,
            };
    }
}
