// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace KeyboardManagerEditorUI.Domain
{
    internal readonly record struct RecordingEventDecision(bool HandleEvent, bool StopRecording = false, bool RestorePreviousKeys = false, bool MoveFocusBackward = false);
}
