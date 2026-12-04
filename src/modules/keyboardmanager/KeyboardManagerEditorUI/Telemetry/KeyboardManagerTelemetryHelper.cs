// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Interop;
using ManagedCommon;
using Microsoft.PowerToys.Telemetry;

namespace KeyboardManagerEditorUI.Telemetry
{
    internal static class KeyboardManagerTelemetryHelper
    {
        internal static bool IsSingleKeyMapping(ShortcutKeyMapping mapping)
        {
            ArgumentNullException.ThrowIfNull(mapping);

            return mapping.OperationType is ShortcutOperationType.RemapShortcut or ShortcutOperationType.RemapText &&
                   mapping.OriginalKeys.Split(';', StringSplitOptions.RemoveEmptyEntries).Length == 1;
        }

        internal static KeyRemapCountEvent CreateKeyRemapCountEvent(
            IEnumerable<KeyMapping> singleKeyMappings,
            IEnumerable<KeyToTextMapping> keyToTextMappings)
        {
            ArgumentNullException.ThrowIfNull(singleKeyMappings);
            ArgumentNullException.ThrowIfNull(keyToTextMappings);

            uint keyToKeyCount = 0;
            uint keyToShortcutCount = 0;

            foreach (KeyMapping mapping in singleKeyMappings)
            {
                if (mapping.IsShortcut)
                {
                    keyToShortcutCount++;
                }
                else
                {
                    keyToKeyCount++;
                }
            }

            uint keyToTextCount = checked((uint)keyToTextMappings.Count());

            return new KeyRemapCountEvent
            {
                KeyRemapCount = keyToKeyCount + keyToShortcutCount,
                KeyToKeyRemapCount = keyToKeyCount,
                KeyToShortcutRemapCount = keyToShortcutCount,
                KeyToTextRemapCount = keyToTextCount,
            };
        }

        internal static (OSLevelShortcutRemapCountEvent OsLevel, AppSpecificShortcutRemapCountEvent AppSpecific) CreateShortcutRemapCountEvents(
            IEnumerable<ShortcutKeyMapping> shortcutMappings)
        {
            ArgumentNullException.ThrowIfNull(shortcutMappings);

            uint osLevelShortcutToShortcutCount = 0;
            uint osLevelShortcutToKeyCount = 0;
            uint appSpecificShortcutToShortcutCount = 0;
            uint appSpecificShortcutToKeyCount = 0;

            foreach (ShortcutKeyMapping mapping in shortcutMappings)
            {
                bool isShortcutToKey = mapping.OperationType == ShortcutOperationType.RemapShortcut &&
                                       !string.IsNullOrEmpty(mapping.TargetKeys) &&
                                       !mapping.TargetKeys.Contains(';');

                if (string.IsNullOrEmpty(mapping.TargetApp))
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

            return (osLevelEvent, appSpecificEvent);
        }

        internal static KeyboardManagerErrorEvent CreateErrorEvent(string methodName, Exception? ex)
        {
            return new KeyboardManagerErrorEvent
            {
                MethodName = methodName ?? string.Empty,
                ErrorCode = ex is null ? 0u : unchecked((uint)ex.HResult),
                ErrorMessage = ex?.GetType().Name ?? "UnknownException",
            };
        }

        internal static void LogRemapCounts(KeyboardMappingService? mappingService, bool logKeyCounts, bool logShortcutCounts)
        {
            if (mappingService is null || (!logKeyCounts && !logShortcutCounts))
            {
                return;
            }

            try
            {
                if (logKeyCounts)
                {
                    KeyRemapCountEvent keyEvent = CreateKeyRemapCountEvent(
                        mappingService.GetSingleKeyMappings(),
                        mappingService.GetKeyToTextMappings());
                    PowerToysTelemetry.Log.WriteEvent(keyEvent);
                }

                if (logShortcutCounts)
                {
                    var (osLevelEvent, appSpecificEvent) = CreateShortcutRemapCountEvents(
                        mappingService.GetShortcutMappings());
                    PowerToysTelemetry.Log.WriteEvent(osLevelEvent);
                    PowerToysTelemetry.Log.WriteEvent(appSpecificEvent);
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to log Keyboard Manager remap count telemetry: {ex.Message}");
            }
        }

        internal static void LogError(string methodName, Exception? ex)
        {
            try
            {
                PowerToysTelemetry.Log.WriteEvent(CreateErrorEvent(methodName, ex));
            }
            catch (Exception telemetryEx)
            {
                Logger.LogWarning($"Failed to log Keyboard Manager error telemetry: {telemetryEx.Message}");
            }
        }
    }
}
