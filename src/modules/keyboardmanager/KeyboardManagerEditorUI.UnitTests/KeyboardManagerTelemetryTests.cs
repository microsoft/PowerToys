// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using KeyboardManagerEditorUI.Interop;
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
        public void CreateKeyRemapCountEvent_ShouldSetEventNamePrivacyTagAndTotals()
        {
            var singleKeyMappings = new List<KeyMapping>
            {
                new() { OriginalKey = 0x41, TargetKey = "66", IsShortcut = false, IsAlone = false },
                new() { OriginalKey = 0x14, TargetKey = "27", IsShortcut = false, IsAlone = true },
                new() { OriginalKey = 0x43, TargetKey = "17;86", IsShortcut = true, IsAlone = false },
                new() { OriginalKey = 0x44, TargetKey = "17;67", IsShortcut = true, IsAlone = true },
            };
            var keyToTextMappings = new List<KeyToTextMapping>
            {
                new() { OriginalKey = 0x45, TargetText = "hello" },
            };

            KeyRemapCountEvent telemetryEvent = KeyboardManagerTelemetryHelper.CreateKeyRemapCountEvent(
                singleKeyMappings,
                keyToTextMappings);

            // Verify EventBase.EventName directly (it is non-virtual and read via EventBase by PowerToysTelemetry).
            EventBase baseEvent = telemetryEvent;
            Assert.AreEqual("KeyboardManager_KeyRemapCount", baseEvent.EventName);
            Assert.AreEqual(PartA_PrivTags.ProductAndServicePerformance, telemetryEvent.PartA_PrivTags);
            Assert.AreEqual(2u, telemetryEvent.KeyToKeyRemapCount);
            Assert.AreEqual(2u, telemetryEvent.KeyToShortcutRemapCount);
            Assert.AreEqual(1u, telemetryEvent.KeyToTextRemapCount);
            Assert.AreEqual(4u, telemetryEvent.KeyRemapCount);
        }

        [TestMethod]
        public void CreateShortcutRemapCountEvents_ShouldPartitionOsLevelAndAppSpecificAndClassifyTargets()
        {
            var shortcuts = new List<ShortcutKeyMapping>
            {
                // OS-level: shortcut -> single key
                new() { OriginalKeys = "17;65", TargetKeys = "66", TargetApp = string.Empty, OperationType = ShortcutOperationType.RemapShortcut },

                // OS-level: shortcut -> multi-key shortcut
                new() { OriginalKeys = "17;67", TargetKeys = "17;86", TargetApp = string.Empty, OperationType = ShortcutOperationType.RemapShortcut },

                // OS-level: shortcut -> text / program / URI (counted in ShortcutToShortcut matching Classic trace.cpp)
                new() { OriginalKeys = "17;68", TargetText = "text", TargetApp = string.Empty, OperationType = ShortcutOperationType.RemapText },
                new() { OriginalKeys = "17;69", ProgramPath = "notepad.exe", TargetApp = string.Empty, OperationType = ShortcutOperationType.RunProgram },
                new() { OriginalKeys = "17;70", UriToOpen = "https://example.com", TargetApp = string.Empty, OperationType = ShortcutOperationType.OpenUri },

                // App-specific: shortcut -> single key
                new() { OriginalKeys = "17;71", TargetKeys = "72", TargetApp = "notepad", OperationType = ShortcutOperationType.RemapShortcut },

                // App-specific: shortcut -> multi-key shortcut
                new() { OriginalKeys = "17;73", TargetKeys = "18;115", TargetApp = "msedge", OperationType = ShortcutOperationType.RemapShortcut },
            };

            var (osLevelEvent, appSpecificEvent) = KeyboardManagerTelemetryHelper.CreateShortcutRemapCountEvents(shortcuts);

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
        public void CreateErrorEvent_ShouldEmitNonPiiExceptionTypeAndHResult()
        {
            var exception = new InvalidOperationException(@"C:\Users\alice\secret\file.json failed");

            KeyboardManagerErrorEvent errorEvent = KeyboardManagerTelemetryHelper.CreateErrorEvent(
                "MainPage.TryInitializeMappingService",
                exception);

            EventBase baseEvent = errorEvent;
            Assert.AreEqual("KeyboardManager_Error", baseEvent.EventName);
            Assert.AreEqual(PartA_PrivTags.ProductAndServicePerformance, errorEvent.PartA_PrivTags);
            Assert.AreEqual("MainPage.TryInitializeMappingService", errorEvent.MethodName);
            Assert.AreEqual(unchecked((uint)exception.HResult), errorEvent.ErrorCode);
            Assert.AreEqual(nameof(InvalidOperationException), errorEvent.ErrorMessage);
            Assert.IsFalse(errorEvent.ErrorMessage.Contains("alice", StringComparison.OrdinalIgnoreCase));

            KeyboardManagerErrorEvent nullExEvent = KeyboardManagerTelemetryHelper.CreateErrorEvent(
                "App.UnhandledException",
                null);
            Assert.AreEqual(0u, nullExEvent.ErrorCode);
            Assert.AreEqual("UnknownException", nullExEvent.ErrorMessage);
        }
    }
}
