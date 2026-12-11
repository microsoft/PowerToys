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
    public class KeyRemapCountEvent : EventBase, IEvent
    {
        public KeyRemapCountEvent()
        {
            EventName = "KeyboardManager_KeyRemapCount";
        }

        public uint KeyRemapCount { get; set; }

        public uint KeyToKeyRemapCount { get; set; }

        public uint KeyToShortcutRemapCount { get; set; }

        public uint KeyToTextRemapCount { get; set; }

        public PartA_PrivTags PartA_PrivTags => PartA_PrivTags.ProductAndServicePerformance;
    }
}
