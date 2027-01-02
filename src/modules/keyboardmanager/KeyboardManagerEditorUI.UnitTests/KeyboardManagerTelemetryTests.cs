// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Interop;
using KeyboardManagerEditorUI.Settings;
using KeyboardManagerEditorUI.Telemetry;
using Microsoft.PowerToys.Telemetry;
using Microsoft.PowerToys.Telemetry.Events;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    [DoNotParallelize]
    public class KeyboardManagerTelemetryTests
    {
        [TestMethod]
        public void CreateRemapCountEvents_ShouldClassifySingleKeyOsLevelAndAppSpecificMappings()
        {
            var activeMappings = new List<ShortcutKeyMapping>
            {
                // Single-key -> key (regular, dual-key "Alone", disabled VK_DISABLED "256", trailing delimiter, and app-tagged single-key)
                new() { OriginalKeys = "65", TargetKeys = "66", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Always },
                new() { OriginalKeys = "20", TargetKeys = "27", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Alone },
                new() { OriginalKeys = "45", TargetKeys = "256", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Always },
                new() { OriginalKeys = "74", TargetKeys = "66;", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Always },
                new() { OriginalKeys = "75", TargetKeys = "76", TargetApp = "notepad", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Always },

                // Single-key -> shortcut (regular and "Alone")
                new() { OriginalKeys = "67", TargetKeys = "17;86", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Always },
                new() { OriginalKeys = "68", TargetKeys = "17;67", OperationType = ShortcutOperationType.RemapShortcut, Condition = SingleKeyRemapCondition.Alone },

                // Single-key -> text (regular text and single-space text; excluded from KeyRemapCount for legacy Kusto parity)
                new() { OriginalKeys = "69", TargetText = "hello", OperationType = ShortcutOperationType.RemapText },
                new() { OriginalKeys = "70", TargetText = " ", OperationType = ShortcutOperationType.RemapText },

                // OS-level: shortcut -> single key (including trailing delimiter and whitespace-only TargetApp)
                new() { OriginalKeys = "17;65", TargetKeys = "66", TargetApp = string.Empty, OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "17;66", TargetKeys = "66;", TargetApp = "   ", OperationType = ShortcutOperationType.RemapShortcut },

                // OS-level: shortcut -> multi-key shortcut, 3-key chord, text, program, URI (including single-key RunProgram/OpenUri)
                new() { OriginalKeys = "17;67", TargetKeys = "17;86", TargetApp = string.Empty, OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "17;75;67", TargetKeys = "17;86", TargetApp = string.Empty, OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "17;68", TargetText = "text", TargetApp = string.Empty, OperationType = ShortcutOperationType.RemapText },
                new() { OriginalKeys = "17;76", TargetText = " ", TargetApp = string.Empty, OperationType = ShortcutOperationType.RemapText },
                new() { OriginalKeys = "17;69", ProgramPath = "notepad.exe", TargetApp = string.Empty, OperationType = ShortcutOperationType.RunProgram },
                new() { OriginalKeys = "17;70", UriToOpen = "https://example.com", TargetApp = string.Empty, OperationType = ShortcutOperationType.OpenUri },
                new() { OriginalKeys = "77", ProgramPath = "calc.exe", TargetApp = string.Empty, OperationType = ShortcutOperationType.RunProgram },
                new() { OriginalKeys = "78", UriToOpen = "https://learn.microsoft.com", TargetApp = string.Empty, OperationType = ShortcutOperationType.OpenUri },

                // App-specific: shortcut -> single key (regular and trailing delimiter)
                new() { OriginalKeys = "17;71", TargetKeys = "72", TargetApp = "notepad", OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "17;79", TargetKeys = "66;", TargetApp = "code", OperationType = ShortcutOperationType.RemapShortcut },

                // App-specific: shortcut -> multi-key shortcut, 3-key chord, text, program, URI
                new() { OriginalKeys = "17;73", TargetKeys = "18;115", TargetApp = "msedge", OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "17;75;74", TargetKeys = "18;115", TargetApp = "devenv", OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "17;80", TargetText = " ", TargetApp = "notepad", OperationType = ShortcutOperationType.RemapText },
                new() { OriginalKeys = "17;81", ProgramPath = "wt.exe", TargetApp = "explorer", OperationType = ShortcutOperationType.RunProgram },
                new() { OriginalKeys = "17;82", UriToOpen = "https://example.org", TargetApp = "msedge", OperationType = ShortcutOperationType.OpenUri },
            };

            var (keyRemapEvent, osLevelEvent, appSpecificEvent) = KeyboardManagerTelemetryHelper.CreateRemapCountEvents(activeMappings);

            // Verify EventBase.EventName directly (it is non-virtual and read via EventBase by PowerToysTelemetry).
            EventBase keyBase = keyRemapEvent;
            Assert.AreEqual("KeyboardManager_KeyRemapCount", keyBase.EventName);
            Assert.AreEqual(PartA_PrivTags.ProductAndServicePerformance, keyRemapEvent.PartA_PrivTags);
            Assert.AreEqual(5u, keyRemapEvent.KeyToKeyRemapCount);
            Assert.AreEqual(2u, keyRemapEvent.KeyToShortcutRemapCount);
            Assert.AreEqual(2u, keyRemapEvent.KeyToTextRemapCount);
            Assert.AreEqual(7u, keyRemapEvent.KeyRemapCount);

            EventBase osBase = osLevelEvent;
            Assert.AreEqual("KeyboardManager_OSLevelShortcutRemapCount", osBase.EventName);
            Assert.AreEqual(PartA_PrivTags.ProductAndServicePerformance, osLevelEvent.PartA_PrivTags);
            Assert.AreEqual(2u, osLevelEvent.OSLevelShortcutToKeyRemapCount);
            Assert.AreEqual(8u, osLevelEvent.OSLevelShortcutToShortcutRemapCount);
            Assert.AreEqual(10u, osLevelEvent.OSLevelShortcutRemapCount);

            EventBase appBase = appSpecificEvent;
            Assert.AreEqual("KeyboardManager_AppSpecificShortcutRemapCount", appBase.EventName);
            Assert.AreEqual(PartA_PrivTags.ProductAndServicePerformance, appSpecificEvent.PartA_PrivTags);
            Assert.AreEqual(2u, appSpecificEvent.AppSpecificShortcutToKeyRemapCount);
            Assert.AreEqual(5u, appSpecificEvent.AppSpecificShortcutToShortcutRemapCount);
            Assert.AreEqual(7u, appSpecificEvent.AppSpecificShortcutRemapCount);
        }

        [TestMethod]
        public void CreateRemapCountEvents_ShouldIgnoreInvalidAndCorruptedMappings()
        {
            var invalidMappings = new List<ShortcutKeyMapping>
            {
                null!,
                new() { OriginalKeys = string.Empty, TargetKeys = "66", OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "   ", TargetKeys = "66", OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = ";;;", TargetKeys = "66", OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "; ;", TargetKeys = "66", OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "65", TargetKeys = null!, OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "65", TargetKeys = string.Empty, OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "65", TargetKeys = "   ", OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "65", TargetKeys = ";;;", OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "17;65", TargetKeys = null!, OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "17;65", TargetKeys = string.Empty, OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "17;65", TargetKeys = ";;;", OperationType = ShortcutOperationType.RemapShortcut },
                new() { OriginalKeys = "65", TargetText = null!, OperationType = ShortcutOperationType.RemapText },
                new() { OriginalKeys = "65", TargetText = string.Empty, OperationType = ShortcutOperationType.RemapText },
                new() { OriginalKeys = "17;65", TargetText = string.Empty, OperationType = ShortcutOperationType.RemapText },
                new() { OriginalKeys = "17;65", ProgramPath = null!, OperationType = ShortcutOperationType.RunProgram },
                new() { OriginalKeys = "17;65", ProgramPath = string.Empty, OperationType = ShortcutOperationType.RunProgram },
                new() { OriginalKeys = "17;65", ProgramPath = "   ", OperationType = ShortcutOperationType.RunProgram },
                new() { OriginalKeys = "17;65", UriToOpen = null!, OperationType = ShortcutOperationType.OpenUri },
                new() { OriginalKeys = "17;65", UriToOpen = string.Empty, OperationType = ShortcutOperationType.OpenUri },
                new() { OriginalKeys = "17;65", UriToOpen = "   ", OperationType = ShortcutOperationType.OpenUri },
                new() { OriginalKeys = "65", TargetKeys = "66", OperationType = (ShortcutOperationType)99 },
                new() { OriginalKeys = "17;65", TargetKeys = "17;66", OperationType = (ShortcutOperationType)99 },
            };

            var (keyRemapEvent, osLevelEvent, appSpecificEvent) = KeyboardManagerTelemetryHelper.CreateRemapCountEvents(invalidMappings);

            Assert.AreEqual(0u, keyRemapEvent.KeyRemapCount);
            Assert.AreEqual(0u, keyRemapEvent.KeyToKeyRemapCount);
            Assert.AreEqual(0u, keyRemapEvent.KeyToShortcutRemapCount);
            Assert.AreEqual(0u, keyRemapEvent.KeyToTextRemapCount);
            Assert.AreEqual(0u, osLevelEvent.OSLevelShortcutRemapCount);
            Assert.AreEqual(0u, osLevelEvent.OSLevelShortcutToKeyRemapCount);
            Assert.AreEqual(0u, osLevelEvent.OSLevelShortcutToShortcutRemapCount);
            Assert.AreEqual(0u, appSpecificEvent.AppSpecificShortcutRemapCount);
            Assert.AreEqual(0u, appSpecificEvent.AppSpecificShortcutToKeyRemapCount);
            Assert.AreEqual(0u, appSpecificEvent.AppSpecificShortcutToShortcutRemapCount);
        }

        [TestMethod]
        public void CreateRemapCountEvents_ShouldTreatWhitespaceTargetAppAsOsLevel()
        {
            var mappings = new List<ShortcutKeyMapping>
            {
                new() { OriginalKeys = "17;65", TargetKeys = "17;66", TargetApp = " \t ", OperationType = ShortcutOperationType.RemapShortcut },
            };

            var (_, osLevelEvent, appSpecificEvent) = KeyboardManagerTelemetryHelper.CreateRemapCountEvents(mappings);

            Assert.AreEqual(1u, osLevelEvent.OSLevelShortcutRemapCount);
            Assert.AreEqual(1u, osLevelEvent.OSLevelShortcutToShortcutRemapCount);
            Assert.AreEqual(0u, osLevelEvent.OSLevelShortcutToKeyRemapCount);
            Assert.AreEqual(0u, appSpecificEvent.AppSpecificShortcutRemapCount);
        }

        [TestMethod]
        public void CreateRemapCountEvents_ShouldReturnZeroCounts_WhenEmpty()
        {
            var (keyRemapEvent, osLevelEvent, appSpecificEvent) = KeyboardManagerTelemetryHelper.CreateRemapCountEvents(
                Array.Empty<ShortcutKeyMapping>());

            Assert.AreEqual(0u, keyRemapEvent.KeyRemapCount);
            Assert.AreEqual(0u, keyRemapEvent.KeyToKeyRemapCount);
            Assert.AreEqual(0u, keyRemapEvent.KeyToShortcutRemapCount);
            Assert.AreEqual(0u, keyRemapEvent.KeyToTextRemapCount);
            Assert.AreEqual(0u, osLevelEvent.OSLevelShortcutRemapCount);
            Assert.AreEqual(0u, osLevelEvent.OSLevelShortcutToKeyRemapCount);
            Assert.AreEqual(0u, osLevelEvent.OSLevelShortcutToShortcutRemapCount);
            Assert.AreEqual(0u, appSpecificEvent.AppSpecificShortcutRemapCount);
            Assert.AreEqual(0u, appSpecificEvent.AppSpecificShortcutToKeyRemapCount);
            Assert.AreEqual(0u, appSpecificEvent.AppSpecificShortcutToShortcutRemapCount);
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

            Assert.IsFalse(KeyboardManagerTelemetryHelper.IsSingleKeyMapping(new ShortcutKeyMapping
            {
                OriginalKeys = " ; ; ",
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
                OriginalKeys = " 65 ; ",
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
                OriginalKeys = "17;75;65",
                TargetKeys = "66",
                OperationType = ShortcutOperationType.RemapShortcut,
            }));

            Assert.IsFalse(KeyboardManagerTelemetryHelper.IsSingleKeyMapping(new ShortcutKeyMapping
            {
                OriginalKeys = "17;65",
                TargetText = "hello",
                OperationType = ShortcutOperationType.RemapText,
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

            Assert.IsFalse(KeyboardManagerTelemetryHelper.IsSingleKeyMapping(new ShortcutKeyMapping
            {
                OriginalKeys = "65",
                TargetKeys = "66",
                OperationType = (ShortcutOperationType)99,
            }));
        }

        [TestMethod]
        public void GetActiveProfileMappings_ShouldFilterByActiveStateProfileAndHandleNullDictionary()
        {
            var activeDefault = new ShortcutKeyMapping
            {
                OriginalKeys = "65",
                TargetKeys = "66",
                OperationType = ShortcutOperationType.RemapShortcut,
            };
            var inactiveDefault = new ShortcutKeyMapping
            {
                OriginalKeys = "67",
                TargetKeys = "68",
                OperationType = ShortcutOperationType.RemapShortcut,
            };
            var activeOtherProfile = new ShortcutKeyMapping
            {
                OriginalKeys = "69",
                TargetKeys = "70",
                OperationType = ShortcutOperationType.RemapShortcut,
            };
            var activeProfileless = new ShortcutKeyMapping
            {
                OriginalKeys = "71",
                TargetKeys = "72",
                OperationType = ShortcutOperationType.RemapShortcut,
            };
            var activeNullProfiles = new ShortcutKeyMapping
            {
                OriginalKeys = "73",
                TargetKeys = "74",
                OperationType = ShortcutOperationType.RemapShortcut,
            };

            var settings = new EditorSettings
            {
                ActiveProfile = "work",
                ShortcutSettingsDictionary = new Dictionary<string, ShortcutSettings>
                {
                    ["1"] = new ShortcutSettings { Id = "1", IsActive = true, Profiles = new List<string> { "default" }, Shortcut = activeDefault },
                    ["2"] = new ShortcutSettings { Id = "2", IsActive = false, Profiles = new List<string> { "default" }, Shortcut = inactiveDefault },
                    ["3"] = new ShortcutSettings { Id = "3", IsActive = true, Profiles = new List<string> { "work" }, Shortcut = activeOtherProfile },
                    ["4"] = new ShortcutSettings { Id = "4", IsActive = true, Profiles = new List<string>(), Shortcut = activeProfileless },
                    ["5"] = new ShortcutSettings { Id = "5", IsActive = true, Profiles = null!, Shortcut = activeNullProfiles },
                    ["6"] = new ShortcutSettings { Id = "6", IsActive = true, Profiles = new List<string> { "default" }, Shortcut = null! },
                    ["7"] = null!,
                },
            };

            List<ShortcutKeyMapping> result = KeyboardManagerTelemetryHelper
                .GetActiveProfileMappings(settings, "DEFAULT")
                .ToList();

            Assert.AreEqual(3, result.Count);
            CollectionAssert.Contains(result, activeDefault);
            CollectionAssert.Contains(result, activeProfileless);
            CollectionAssert.Contains(result, activeNullProfiles);
            CollectionAssert.DoesNotContain(result, inactiveDefault);
            CollectionAssert.DoesNotContain(result, activeOtherProfile);

            var nullDictionarySettings = new EditorSettings
            {
                ShortcutSettingsDictionary = null!,
            };

            List<ShortcutKeyMapping> nullDictionaryResult = KeyboardManagerTelemetryHelper
                .GetActiveProfileMappings(nullDictionarySettings, "default")
                .ToList();
            Assert.AreEqual(0, nullDictionaryResult.Count);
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
            var nullProfilesEntry = new ShortcutSettings
            {
                Id = "4",
                Profiles = null!,
                Shortcut = new ShortcutKeyMapping { OriginalKeys = "71", TargetKeys = "72" },
            };

            Assert.IsTrue(SettingsManager.IsMappingInProfile(defaultProfileEntry, "DEFAULT", "work"));
            Assert.IsFalse(SettingsManager.IsMappingInProfile(workProfileEntry, "default", "work"));
            Assert.IsTrue(SettingsManager.IsMappingInProfile(workProfileEntry, null, "WORK"));
            Assert.IsTrue(SettingsManager.IsMappingInProfile(workProfileEntry, "   ", "work"));
            Assert.IsTrue(SettingsManager.IsMappingInProfile(legacyEntryWithoutProfiles, "work", "default"));
            Assert.IsTrue(SettingsManager.IsMappingInProfile(nullProfilesEntry, "work", "default"));
            Assert.IsTrue(SettingsManager.IsMappingInProfile(workProfileEntry, null, null));
        }

        [TestMethod]
        public void KeyboardManagerErrorEvent_ShouldEmitNonPiiReasonOrExceptionTypeAndHResult()
        {
            var exception = new InvalidOperationException(@"C:\Users\alice\secret\file.json failed");

            var errorEvent = new KeyboardManagerErrorEvent("MainPage.SaveMappingTransaction", exception);
            EventBase baseEvent = errorEvent;
            Assert.AreEqual("KeyboardManager_Error", baseEvent.EventName);
            Assert.AreEqual(PartA_PrivTags.ProductAndServicePerformance, errorEvent.PartA_PrivTags);
            Assert.AreEqual("MainPage.SaveMappingTransaction", errorEvent.MethodName);
            Assert.AreEqual(unchecked((uint)exception.HResult), errorEvent.ErrorCode);
            Assert.AreEqual(nameof(InvalidOperationException), errorEvent.ErrorMessage);
            Assert.IsFalse(errorEvent.ErrorMessage.Contains("alice", StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(errorEvent.ErrorMessage.Contains("secret", StringComparison.OrdinalIgnoreCase));

            var nullExEvent = new KeyboardManagerErrorEvent("App.UnhandledException", null);
            Assert.AreEqual("App.UnhandledException", nullExEvent.MethodName);
            Assert.AreEqual(0u, nullExEvent.ErrorCode);
            Assert.AreEqual("UnknownException", nullExEvent.ErrorMessage);

            var nullMethodExEvent = new KeyboardManagerErrorEvent(null!, null);
            Assert.AreEqual(string.Empty, nullMethodExEvent.MethodName);
            Assert.AreEqual(0u, nullMethodExEvent.ErrorCode);
            Assert.AreEqual("UnknownException", nullMethodExEvent.ErrorMessage);

            var reasonEvent = new KeyboardManagerErrorEvent("App.CorrelateServiceAndEditorMappings", 0u, "CorrelationFailed");
            EventBase reasonBase = reasonEvent;
            Assert.AreEqual("KeyboardManager_Error", reasonBase.EventName);
            Assert.AreEqual("App.CorrelateServiceAndEditorMappings", reasonEvent.MethodName);
            Assert.AreEqual(0u, reasonEvent.ErrorCode);
            Assert.AreEqual("CorrelationFailed", reasonEvent.ErrorMessage);

            var nullReasonEvent = new KeyboardManagerErrorEvent(null!, 42u, null!);
            Assert.AreEqual(string.Empty, nullReasonEvent.MethodName);
            Assert.AreEqual(42u, nullReasonEvent.ErrorCode);
            Assert.AreEqual(string.Empty, nullReasonEvent.ErrorMessage);
        }

        [TestMethod]
        public void TryWriteEvent_ShouldThrowArgumentNullException_WhenEventIsNull()
        {
            ArgumentNullException exception = Assert.ThrowsExactly<ArgumentNullException>(() =>
                KeyboardManagerTelemetryHelper.TryWriteEvent<KeyRemapCountEvent>(null!));
            Assert.AreEqual("telemetryEvent", exception.ParamName);
        }

        [TestMethod]
        public void TelemetryHelpers_ShouldThrowArgumentNullException_WhenRequiredArgumentsAreNull()
        {
            ArgumentNullException createEventsException = Assert.ThrowsExactly<ArgumentNullException>(() =>
                KeyboardManagerTelemetryHelper.CreateRemapCountEvents(null!));
            Assert.AreEqual("activeMappings", createEventsException.ParamName);

            ArgumentNullException activeMappingsException = Assert.ThrowsExactly<ArgumentNullException>(() =>
                KeyboardManagerTelemetryHelper.GetActiveProfileMappings(null!, "default"));
            Assert.AreEqual("settingsSnapshot", activeMappingsException.ParamName);

            ArgumentNullException mappingInProfileException = Assert.ThrowsExactly<ArgumentNullException>(() =>
                SettingsManager.IsMappingInProfile(null!, "default", "default"));
            Assert.AreEqual("shortcutSettings", mappingInProfileException.ParamName);
        }

        [TestMethod]
        public void LogRemapCounts_ShouldReturnWithoutThrowing_WhenSnapshotIsNullOrNoFlagsAreDirty()
        {
            var settings = new EditorSettings
            {
                ActiveProfile = "default",
                ShortcutSettingsDictionary = new Dictionary<string, ShortcutSettings>
                {
                    ["1"] = new ShortcutSettings
                    {
                        Id = "1",
                        IsActive = true,
                        Profiles = new List<string> { "default" },
                        Shortcut = new ShortcutKeyMapping
                        {
                            OriginalKeys = "65",
                            TargetKeys = "66",
                            OperationType = ShortcutOperationType.RemapShortcut,
                        },
                    },
                },
            };

            KeyboardManagerTelemetryHelper.LogRemapCounts(null, "default", logKeyCounts: true, logShortcutCounts: true);
            KeyboardManagerTelemetryHelper.LogRemapCounts(null, null, logKeyCounts: false, logShortcutCounts: false);
            KeyboardManagerTelemetryHelper.LogRemapCounts(settings, "default", logKeyCounts: false, logShortcutCounts: false);

            Assert.AreEqual(1, settings.ShortcutSettingsDictionary.Count);
        }

        [TestMethod]
        public void CaptureTelemetrySnapshot_ShouldPreserveSnapshotWhenEditorSettingsAreReplaced()
        {
            EditorSettings originalSettings = SettingsManager.EditorSettings;
            try
            {
                var initialSettings = new EditorSettings
                {
                    ActiveProfile = "default",
                    ShortcutSettingsDictionary = new Dictionary<string, ShortcutSettings>
                    {
                        ["1"] = new ShortcutSettings
                        {
                            Id = "1",
                            IsActive = true,
                            Profiles = new List<string> { "default" },
                            Shortcut = new ShortcutKeyMapping
                            {
                                OriginalKeys = "65",
                                TargetKeys = "66",
                                OperationType = ShortcutOperationType.RemapShortcut,
                            },
                        },
                    },
                };

                SettingsManager.EditorSettings = initialSettings;
                var (snapshotSettings, snapshotProfile) = SettingsManager.CaptureTelemetrySnapshot();

                SettingsManager.EditorSettings = new EditorSettings
                {
                    ActiveProfile = "work",
                    ShortcutSettingsDictionary = new Dictionary<string, ShortcutSettings>
                    {
                        ["2"] = new ShortcutSettings
                        {
                            Id = "2",
                            IsActive = true,
                            Profiles = new List<string> { "work" },
                            Shortcut = new ShortcutKeyMapping
                            {
                                OriginalKeys = "17;67",
                                TargetKeys = "17;86",
                                OperationType = ShortcutOperationType.RemapShortcut,
                            },
                        },
                    },
                };

                Assert.AreSame(initialSettings, snapshotSettings);
                Assert.AreNotSame(SettingsManager.EditorSettings, snapshotSettings);

                IEnumerable<ShortcutKeyMapping> activeMappings = KeyboardManagerTelemetryHelper.GetActiveProfileMappings(
                    snapshotSettings,
                    snapshotProfile);
                var (keyRemapEvent, osLevelEvent, appSpecificEvent) = KeyboardManagerTelemetryHelper.CreateRemapCountEvents(activeMappings);

                Assert.AreEqual(1u, keyRemapEvent.KeyRemapCount);
                Assert.AreEqual(1u, keyRemapEvent.KeyToKeyRemapCount);
                Assert.AreEqual(0u, osLevelEvent.OSLevelShortcutRemapCount);
                Assert.AreEqual(0u, appSpecificEvent.AppSpecificShortcutRemapCount);
            }
            finally
            {
                SettingsManager.EditorSettings = originalSettings;
            }
        }
    }
}
