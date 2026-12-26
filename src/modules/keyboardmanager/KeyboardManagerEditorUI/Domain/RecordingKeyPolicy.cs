// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using Windows.System;

namespace KeyboardManagerEditorUI.Domain
{
    internal static class RecordingKeyPolicy
    {
        public static RecordingEventDecision DecideEvent(
            bool hasTarget,
            bool exitRequested,
            VirtualKey key,
            bool isKeyDown,
            IReadOnlyCollection<VirtualKey> pressedKeys,
            IReadOnlyList<VirtualKey> keyPressOrder,
            bool hasCapturedKeys)
        {
            if (!hasTarget || exitRequested)
            {
                return new(false);
            }

            if (isKeyDown && key == VirtualKey.Tab && (pressedKeys.Count == 0 || pressedKeys.All(IsShift)))
            {
                bool backward = pressedKeys.Count > 0;
                bool restore = backward ? keyPressOrder.All(IsShift) : !hasCapturedKeys;
                return new(backward, StopRecording: true, RestorePreviousKeys: restore, MoveFocusBackward: backward);
            }

            return new(true);
        }

        public static RecordingCaptureDecision DecideCapture(VirtualKey key, IReadOnlyCollection<VirtualKey> pressedKeys, Func<VirtualKey, bool> isModifier)
        {
            if (pressedKeys.Contains(key))
            {
                return RecordingCaptureDecision.IgnoreRepeat;
            }

            int modifierCount = pressedKeys.Count(isModifier);
            return (isModifier(key) && modifierCount >= 4) || (!isModifier(key) && pressedKeys.Count >= 5)
                ? RecordingCaptureDecision.InputLimit : RecordingCaptureDecision.Capture;
        }

        private static bool IsShift(VirtualKey key) => key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift;
    }
}
