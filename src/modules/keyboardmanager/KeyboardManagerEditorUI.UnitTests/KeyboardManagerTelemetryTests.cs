// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using KeyboardManagerEditorUI.Interop;
using KeyboardManagerEditorUI.Settings;
using KeyboardManagerEditorUI.Telemetry;
using Microsoft.PowerToys.Telemetry;
using Microsoft.PowerToys.Telemetry.Events;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public class KeyboardManagerTelemetryTests
    {
        [TestMethod]
        public void CreateRemapCountEvents_ShouldClassifySingleKeysShortcutsAndIgnoreInvalidEntries()
        {
            var activeMappings = new List<ShortcutKeyMapping>
            {
                // Single-key -> key (regular, dual-key "Alone", and disabled VK_DISABLED "256")
                new() { OriginalKeys = "65", TargetKeys = "66", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Always },
                new() { OriginalKeys = "20", TargetKeys = "27", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Alone },
                new() { OriginalKeys = "45", TargetKeys = "256", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Always },

                // Single-key -> shortcut (regular and "Alone")
                new() { OriginalKeys = "67", TargetKeys = "17;86", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Always },
                new() { OriginalKeys = "68", TargetKeys = "17;67", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Alone },

                // Single-key -> text
                new() { OriginalKeys = "69", TargetText = "hello", OperationType = ShortcutOperationType.RemapText },

                // OS-level: shortcut -> single key
                new() { OriginalKeys = "17;65", TargetKeys = "66", TargetApp = string.Empty, OperationType = ShortcutOperationType.RemapShortcut },

                // OS-level: shortcut -> multi-key shortcut
                new() { OriginalKeys = "17;67", TargetKeys = "17;86", TargetApp = string.Empty, OperationType = ShortcutOperationType.RemapShortcut },

                // OS-level: shortcut -> text / program / URI (counted in ShortcutToShortcut matching Classic LoadingAndSavingRemappingHelper.cpp)
                new() { OriginalKeys = "17;68", TargetText = "text", TargetApp = string.Empty, OperationType = ShortcutOperationType.RemapText },
                new() { OriginalKeys = "17;69", ProgramPath = "notepad.exe", TargetApp = string.Empty, OperationType = ShortcutOperationType.RunProgram },
                new() { OriginalKeys = "17;70", UriToOpen = "https://example.com", TargetApp = string.Empty, OperationType = ShortcutOperationType.OpenUri },

                // App-specific: shortcut -> single key
                new() { OriginalKeys = "17;71", TargetKeys = "72", TargetApp = "notepad", OperationType = ShortcutOperationType.RemapShortcut },

                // App-specific: shortcut -> multi-key shortcut
                new() { OriginalKeys = "17;73", TargetKeys = "18;115", TargetApp = "msedge", OperationType = ShortcutOperationType.RemapShortcut },

                // Invalid empty OriginalKeys must be ignored safely
                new() { OriginalKeys = string.Empty, TargetKeys = "66", OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = ";;;", TargetKeys = "66", OperationType = ShortcutOperationType.RemapShortcut },
            };

            var (keyRemapEvent, osLevelEvent, appSpecificEvent) = KeyboardManagerTelemetryHelper.CreateRemapCountEvents(activeMappings);

            // Verify EventBase.EventName directly (it is non-virtual and read via EventBase by PowerToysTelemetry).
            EventBase keyBase = keyRemapEvent;
            Assert.AreEqual("KeyboardManager_KeyRemapCount", keyBase.EventName);
            Assert.AreEqual(PartA_PrivTags.ProductAndServicePerformance, keyRemapEvent.PartA_PrivTags);
            Assert.AreEqual(3u, keyRemapEvent.KeyToKeyRemapCount);
            Assert.AreEqual(2u, keyRemapEvent.KeyToShortcutRemapCount);
            Assert.AreEqual(1u, keyRemapEvent.KeyToTextRemapCount);
            Assert.AreEqual(5u, keyRemapEvent.KeyRemapCount);

            EventBase osBase = osLevelEvent;
            Assert.AreEqual("KeyboardManager_OSLevelShortcutRemapCount", osBase.EventName);
            Assert.AreEqual(PartA_PrivTags.ProductAndServicePerformance, osLevelEvent.PartA_PrivTags);
            Assert.AreEqual(1u, osLevelEvent.OSLevelShortcutToKeyRemapCount);
            Assert.AreEqual(4u, osLevelEvent.OSLevelShortcutToShortcutRemapCount);
            Assert.AreEqual(5u, osLevelEvent.OSLevelShortcutRemapCount);

            EventBase appBase = appSpecificEvent;
            Assert.AreEqual("KeyboardManager_AppSpecificShortcutRemapCount", appBase.EventName);
            Assert.AreEqual(PartA_PrivTags.ProductAndServicePerformance, appSpecificEvent.PartA_PrivTags);
            Assert.AreEqual(1u, appSpecificEvent.AppSpecificShortcutToKeyRemapCount);
            Assert.AreEqual(1u, appSpecificEvent.AppSpecificShortcutToShortcutRemapCount);
            Assert.AreEqual(2u, appSpecificEvent.AppSpecificShortcutRemapCount);
        }

        [TestMethod]
        public void IsSingleKeyMapping_ShouldClassifyByOperationTypeAndTriggerCount()
        {
            Assert.IsFalse(KeyboardManagerTelemetryHelper.IsSingleKeyMapping(null));

            Assert.IsFalse(KeyboardManagerTelemetryHelper.IsSingleKeyMapping(new ShortcutKeyMapping
            {
                OriginalKeys = string.Empty,
                TargetKeys = "66",
                OperationType = ShortcutOperationType.RemapShortcut,
            }));

            Assert.IsTrue(KeyboardManagerTelemetryHelper.IsSingleKeyMapping(new ShortcutKeyMapping
            {
                OriginalKeys = "65",
                TargetKeys = "66",
                OperationType = ShortcutOperationType.RemapShortcut,
            }));

            Assert.IsTrue(KeyboardManagerTelemetryHelper.IsSingleKeyMapping(new ShortcutKeyMapping
            {
                OriginalKeys = "65",
                TargetText = "hello",
                OperationType = ShortcutOperationType.RemapText,
            }));

            Assert.IsFalse(KeyboardManagerTelemetryHelper.IsSingleKeyMapping(new ShortcutKeyMapping
            {
                OriginalKeys = "17;65",
                TargetKeys = "66",
                OperationType = ShortcutOperationType.RemapShortcut,
            }));

            Assert.IsFalse(KeyboardManagerTelemetryHelper.IsSingleKeyMapping(new ShortcutKeyMapping
            {
                OriginalKeys = "65",
                ProgramPath = "notepad.exe",
                OperationType = ShortcutOperationType.RunProgram,
            }));

            Assert.IsFalse(KeyboardManagerTelemetryHelper.IsSingleKeyMapping(new ShortcutKeyMapping
            {
                OriginalKeys = "65",
                UriToOpen = "https://example.com",
                OperationType = ShortcutOperationType.OpenUri,
            }));
        }

        [TestMethod]
        public void KeyboardManagerErrorEvent_ShouldEmitNonPiiReasonOrExceptionTypeAndHResult()
        {
            var exception = new InvalidOperationException(@"C:\Users\alice\secret\file.json failed");

            var errorEvent = new KeyboardManagerErrorEvent("MainPage.TryInitializeMappingService", exception);
            EventBase baseEvent = errorEvent;
            Assert.AreEqual("KeyboardManager_Error", baseEvent.EventName);
            Assert.AreEqual(PartA_PrivTags.ProductAndServicePerformance, errorEvent.PartA_PrivTags);
            Assert.AreEqual("MainPage.TryInitializeMappingService", errorEvent.MethodName);
            Assert.AreEqual(unchecked((uint)exception.HResult), errorEvent.ErrorCode);
            Assert.AreEqual(nameof(InvalidOperationException), errorEvent.ErrorMessage);
            Assert.IsFalse(errorEvent.ErrorMessage.Contains("alice", StringComparison.OrdinalIgnoreCase));

            var nullExEvent = new KeyboardManagerErrorEvent("App.UnhandledException", null);
            Assert.AreEqual(0u, nullExEvent.ErrorCode);
            Assert.AreEqual("UnknownException", nullExEvent.ErrorMessage);

            var reasonEvent = new KeyboardManagerErrorEvent("MainPage.TryInitializeMappingService", 0u, "CorrelationFailed");
            EventBase reasonBase = reasonEvent;
            Assert.AreEqual("KeyboardManager_Error", reasonBase.EventName);
            Assert.AreEqual(0u, reasonEvent.ErrorCode);
            Assert.AreEqual("CorrelationFailed", reasonEvent.ErrorMessage);
        }

        [TestMethod]
        public void IsMappingInProfile_ShouldPreferCapturedProfileAndMatchCaseInsensitively()
        {
            var defaultProfileEntry = new ShortcutSettings
            {
                Id = "1",
                Profiles = new List<string> { "default" },
                Shortcut = new ShortcutKeyMapping { OriginalKeys = "65", TargetKeys = "66" },
            };
            var workProfileEntry = new ShortcutSettings
            {
                Id = "2",
                Profiles = new List<string> { "work" },
                Shortcut = new ShortcutKeyMapping { OriginalKeys = "67", TargetKeys = "68" },
            };
            var legacyEntryWithoutProfiles = new ShortcutSettings
            {
                Id = "3",
                Shortcut = new ShortcutKeyMapping { OriginalKeys = "69", TargetKeys = "70" },
            };

            Assert.IsTrue(SettingsManager.IsMappingInProfile(defaultProfileEntry, "DEFAULT", "work"));
            Assert.IsFalse(SettingsManager.IsMappingInProfile(workProfileEntry, "default", "work"));
            Assert.IsTrue(SettingsManager.IsMappingInProfile(workProfileEntry, null, "WORK"));
            Assert.IsTrue(SettingsManager.IsMappingInProfile(legacyEntryWithoutProfiles, "work", "default"));
        }
    }
}
