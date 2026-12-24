// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Tracing;
using Microsoft.PowerToys.Telemetry;
using Microsoft.PowerToys.Telemetry.Events;

namespace KeyboardManagerEditorUI.Telemetry
{
    [EventData]
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
    public class OSLevelShortcutRemapCountEvent : EventBase, IEvent
    {
        public OSLevelShortcutRemapCountEvent()
        {
            EventName = "KeyboardManager_OSLevelShortcutRemapCount";
        }

        public uint OSLevelShortcutRemapCount { get; set; }

        public uint OSLevelShortcutToShortcutRemapCount { get; set; }

        public uint OSLevelShortcutToKeyRemapCount { get; set; }

        public PartA_PrivTags PartA_PrivTags => PartA_PrivTags.ProductAndServicePerformance;
    }
}
