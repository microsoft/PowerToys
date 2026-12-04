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
    public class KeyboardManagerErrorEvent : EventBase, IEvent
    {
        public KeyboardManagerErrorEvent()
        {
            EventName = "KeyboardManager_Error";
        }

        public string MethodName { get; set; } = string.Empty;

        public uint ErrorCode { get; set; }

        public string ErrorMessage { get; set; } = string.Empty;

        public PartA_PrivTags PartA_PrivTags => PartA_PrivTags.ProductAndServicePerformance;
    }
}
