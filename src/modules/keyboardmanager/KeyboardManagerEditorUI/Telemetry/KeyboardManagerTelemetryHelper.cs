// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using KeyboardManagerEditorUI.Interop;
using KeyboardManagerEditorUI.Settings;
using ManagedCommon;
using Microsoft.PowerToys.Telemetry;
using Microsoft.PowerToys.Telemetry.Events;

namespace KeyboardManagerEditorUI.Telemetry
{
    internal static class KeyboardManagerTelemetryHelper
    {
        internal static bool IsSingleKeyMapping(ShortcutKeyMapping? mapping)
        {
            return mapping is not null &&
                   mapping.OperationType is ShortcutOperationType.RemapShortcut or ShortcutOperationType.RemapText &&
                   !string.IsNullOrWhiteSpace(mapping.OriginalKeys) &&
                   mapping.OriginalKeys.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length == 1;
        }

        internal static IEnumerable<ShortcutKeyMapping> GetActiveProfileMappings(
            EditorSettings settingsSnapshot,
            string? activeProfile)
        {
            ArgumentNullException.ThrowIfNull(settingsSnapshot);

            if (settingsSnapshot.ShortcutSettingsDictionary is null)
            {
                return Enumerable.Empty<ShortcutKeyMapping>();
            }

            return settingsSnapshot.ShortcutSettingsDictionary.Values
                .Where(entry => entry is { IsActive: true, Shortcut: not null } &&
                                SettingsManager.IsMappingInProfile(entry, activeProfile, settingsSnapshot.ActiveProfile))
                .Select(entry => entry.Shortcut);
        }

        internal static (
            KeyRemapCountEvent KeyRemap,
            OSLevelShortcutRemapCountEvent OsLevel,
            AppSpecificShortcutRemapCountEvent AppSpecific) CreateRemapCountEvents(
            IEnumerable<ShortcutKeyMapping> activeMappings)
        {
            ArgumentNullException.ThrowIfNull(activeMappings);

            uint keyToKeyCount = 0;
            uint keyToShortcutCount = 0;
            uint keyToTextCount = 0;
            uint osLevelShortcutToShortcutCount = 0;
            uint osLevelShortcutToKeyCount = 0;
            uint appSpecificShortcutToShortcutCount = 0;
            uint appSpecificShortcutToKeyCount = 0;

            foreach (ShortcutKeyMapping? mapping in activeMappings)
            {
                if (mapping is null || string.IsNullOrWhiteSpace(mapping.OriginalKeys))
                {
                    continue;
                }

                string[] originalKeys = mapping.OriginalKeys.Split(
                    ';',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (originalKeys.Length == 0)
                {
                    continue;
                }

                string[] targetKeys = string.IsNullOrWhiteSpace(mapping.TargetKeys)
                    ? Array.Empty<string>()
                    : mapping.TargetKeys.Split(
                        ';',
                        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                if (!HasValidTarget(mapping, targetKeys))
                {
                    continue;
                }

                if (mapping.OperationType is ShortcutOperationType.RemapShortcut or ShortcutOperationType.RemapText &&
                    originalKeys.Length == 1)
                {
                    if (mapping.OperationType == ShortcutOperationType.RemapText)
                    {
                        keyToTextCount++;
                    }
                    else if (targetKeys.Length > 1)
                    {
                        keyToShortcutCount++;
                    }
                    else
                    {
                        // Includes regular single-key, dual-key ("Alone"), and disabled ("256") remaps.
                        keyToKeyCount++;
                    }

                    continue;
                }

                // Match Classic LoadingAndSavingRemappingHelper.cpp: single-key RemapShortcut targets
                // count as ShortcutToKey; multi-key shortcuts, text, RunProgram, and OpenUri count as ShortcutToShortcut.
                bool isShortcutToKey = mapping.OperationType == ShortcutOperationType.RemapShortcut &&
                                       targetKeys.Length == 1;

                if (string.IsNullOrWhiteSpace(mapping.TargetApp))
                {
                    if (isShortcutToKey)
                    {
                        osLevelShortcutToKeyCount++;
                    }
                    else
                    {
                        osLevelShortcutToShortcutCount++;
                    }
                }
                else
                {
                    if (isShortcutToKey)
                    {
                        appSpecificShortcutToKeyCount++;
                    }
                    else
                    {
                        appSpecificShortcutToShortcutCount++;
                    }
                }
            }

            // Preserve Classic KeyboardManagerEditorLibrary/trace.cpp Kusto schema: KeyRemapCount = KeyToKey + KeyToShortcut.
            var keyRemapEvent = new KeyRemapCountEvent
            {
                KeyRemapCount = keyToKeyCount + keyToShortcutCount,
                KeyToKeyRemapCount = keyToKeyCount,
                KeyToShortcutRemapCount = keyToShortcutCount,
                KeyToTextRemapCount = keyToTextCount,
            };

            var osLevelEvent = new OSLevelShortcutRemapCountEvent
            {
                OSLevelShortcutRemapCount = osLevelShortcutToShortcutCount + osLevelShortcutToKeyCount,
                OSLevelShortcutToShortcutRemapCount = osLevelShortcutToShortcutCount,
                OSLevelShortcutToKeyRemapCount = osLevelShortcutToKeyCount,
            };

            var appSpecificEvent = new AppSpecificShortcutRemapCountEvent
            {
                AppSpecificShortcutRemapCount = appSpecificShortcutToShortcutCount + appSpecificShortcutToKeyCount,
                AppSpecificShortcutToShortcutRemapCount = appSpecificShortcutToShortcutCount,
                AppSpecificShortcutToKeyRemapCount = appSpecificShortcutToKeyCount,
            };

            return (keyRemapEvent, osLevelEvent, appSpecificEvent);
        }

        internal static void LogRemapCounts(
            EditorSettings? settingsSnapshot,
            string? activeProfile,
            bool logKeyCounts,
            bool logShortcutCounts)
        {
            if (settingsSnapshot is null || (!logKeyCounts && !logShortcutCounts) || !DataDiagnosticsSettings.GetEnabledValue())
            {
                return;
            }

            try
            {
                IEnumerable<ShortcutKeyMapping> activeMappings = GetActiveProfileMappings(settingsSnapshot, activeProfile);
                var (keyRemapEvent, osLevelEvent, appSpecificEvent) = CreateRemapCountEvents(activeMappings);

                if (logKeyCounts)
                {
                    TryWriteEvent(keyRemapEvent);
                }

                if (logShortcutCounts)
                {
                    // Emit OS-level and app-specific counts together to keep Kusto denominators consistent with Classic.
                    TryWriteEvent(osLevelEvent);
                    TryWriteEvent(appSpecificEvent);
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to log Keyboard Manager remap count telemetry: {ex.Message}");
            }
        }

        internal static void TryWriteEvent<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(T telemetryEvent)
            where T : EventBase, IEvent
        {
            ArgumentNullException.ThrowIfNull(telemetryEvent);

            try
            {
                PowerToysTelemetry.Log.WriteEvent(telemetryEvent);
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to log Keyboard Manager telemetry event '{telemetryEvent.EventName}': {ex.Message}");
            }
        }

        private static bool HasValidTarget(ShortcutKeyMapping mapping, string[] targetKeys)
        {
            return mapping.OperationType switch
            {
                ShortcutOperationType.RemapShortcut => targetKeys.Length > 0,
                ShortcutOperationType.RemapText => !string.IsNullOrEmpty(mapping.TargetText),
                ShortcutOperationType.RunProgram => !string.IsNullOrWhiteSpace(mapping.ProgramPath),
                ShortcutOperationType.OpenUri => !string.IsNullOrWhiteSpace(mapping.UriToOpen),
                _ => false,
            };
        }
    }
}
