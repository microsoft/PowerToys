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
    public class AppSpecificShortcutRemapCountEvent : EventBase, IEvent
    {
        public AppSpecificShortcutRemapCountEvent()
        {
            EventName = "KeyboardManager_AppSpecificShortcutRemapCount";
        }

        public uint AppSpecificShortcutRemapCount { get; set; }

        public uint AppSpecificShortcutToShortcutRemapCount { get; set; }

        public uint AppSpecificShortcutToKeyRemapCount { get; set; }

        public PartA_PrivTags PartA_PrivTags => PartA_PrivTags.ProductAndServicePerformance;
    }
}
