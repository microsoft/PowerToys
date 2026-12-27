// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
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
        internal KeyboardManagerErrorEvent(string methodName, uint errorCode, string errorReason)
        {
            EventName = "KeyboardManager_Error";
            MethodName = methodName ?? string.Empty;
            ErrorCode = errorCode;
            ErrorMessage = errorReason ?? string.Empty;
        }

        public KeyboardManagerErrorEvent(string methodName, Exception? ex)
            : this(
                methodName,
                ex is null ? 0u : unchecked((uint)ex.HResult),
                ex?.GetType().Name ?? "UnknownException")
        {
        }

        public string MethodName { get; }

        public uint ErrorCode { get; }

        public string ErrorMessage { get; }

        public PartA_PrivTags PartA_PrivTags => PartA_PrivTags.ProductAndServicePerformance;
    }
}
