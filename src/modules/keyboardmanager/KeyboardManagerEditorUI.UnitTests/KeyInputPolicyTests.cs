// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using KeyboardManagerEditorUI.Domain;
using KeyboardManagerEditorUI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.System;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public sealed class KeyInputPolicyTests
    {
        private static readonly string[] TrailingKeys = { "Shift", "A", "B" };
        private static readonly string[] TrimmedKeys = { "Ctrl", "A" };

        [TestMethod]
        [DataRow("Ctrl;A", 0, "B", 1)]
        [DataRow("Ctrl;", 0, "B", 0)]
        [DataRow("Ctrl;A", 1, "RightCtrl", 2)]
        [DataRow("Ctrl;", 0, "RightCtrl", 0)]
        [DataRow("Ctrl;;A", 1, "Shift", 0)]
        [DataRow("Ctrl;A;B;C;D", 4, "Shift", 3)]
        [DataRow("Ctrl;A;B;;D", 4, "Shift", 0)]
        [DataRow("Ctrl;A;B;C;D", 4, "RightCtrl", 2)]
        [DataRow("Ctrl;A;B", 1, "A", 0)]
        public void PickerPreservesActionOrderModifierFamilyPlaceholderAndMaximumRules(string existing, int index, string selected, int expected)
        {
            string[] keys = existing.Split(';');
            KeyPickerError error = KeyPickerPolicy.Validate(keys, index, Code(selected), Type, Code);
            Assert.AreEqual((KeyPickerError)expected, error);
            CollectionAssert.AreEqual(existing.Split(';'), keys, "Validation must not modify the selection before acceptance.");
        }

        [TestMethod]
        public void PickerGrowsOnlyLastModifierAndActionTrimsTrailingSlots()
        {
            var keys = new List<string> { "Ctrl" };
            KeyPickerPolicy.GrowOrTrim(keys, 0, Code("Ctrl"), Type);
            CollectionAssert.AreEqual(new[] { "Ctrl", string.Empty }, keys);
            KeyPickerPolicy.GrowOrTrim(keys, 0, Code("RightCtrl"), Type);
            Assert.AreEqual(2, keys.Count, "Editing a non-last modifier must not add another slot.");
            keys.AddRange(TrailingKeys);
            KeyPickerPolicy.GrowOrTrim(keys, 4, Code("Shift"), Type);
            Assert.AreEqual(5, keys.Count, "Auto-grow must not exceed the existing five-slot cap.");
            keys[1] = "A";
            KeyPickerPolicy.GrowOrTrim(keys, 1, Code("A"), Type);
            CollectionAssert.AreEqual(TrimmedKeys, keys);
        }

        [TestMethod]
        [DataRow(false, false)]
        [DataRow(true, true)]
        public void InactiveOrAlreadyExitingRecordingDoesNotHandleKeyboardInput(bool hasTarget, bool exiting)
        {
            var decision = RecordingKeyPolicy.DecideEvent(hasTarget, exiting, VirtualKey.A, true, Array.Empty<VirtualKey>(), Array.Empty<VirtualKey>(), false);
            Assert.IsFalse(decision.HandleEvent);
            Assert.IsFalse(decision.StopRecording);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void PlainTabExitsOnPressRestoringOnlyWhenNothingWasCaptured(bool captured)
        {
            var decision = RecordingKeyPolicy.DecideEvent(true, false, VirtualKey.Tab, true, Array.Empty<VirtualKey>(), new[] { VirtualKey.A }, captured);
            Assert.IsTrue(decision.StopRecording);
            Assert.IsFalse(decision.HandleEvent, "Plain Tab must reach the window for forward navigation.");
            Assert.IsFalse(decision.MoveFocusBackward);
            Assert.AreEqual(!captured, decision.RestorePreviousKeys);
        }

        [TestMethod]
        [DataRow((int)VirtualKey.Shift)]
        [DataRow((int)VirtualKey.LeftShift)]
        [DataRow((int)VirtualKey.RightShift)]
        public void ShiftTabSwallowsTabRequestsBackwardFocusAndRestoresShiftOnlyCapture(int shift)
        {
            var keys = new[] { (VirtualKey)shift };
            var decision = RecordingKeyPolicy.DecideEvent(true, false, VirtualKey.Tab, true, keys, keys, true);
            Assert.IsTrue(decision.StopRecording);
            Assert.IsTrue(decision.HandleEvent);
            Assert.IsTrue(decision.MoveFocusBackward);
            Assert.IsTrue(decision.RestorePreviousKeys);
        }

        [TestMethod]
        public void ShiftTabAfterRealCaptureKeepsRecordedKeys()
        {
            var decision = RecordingKeyPolicy.DecideEvent(
                true,
                false,
                VirtualKey.Tab,
                true,
                new[] { VirtualKey.LeftShift },
                new[] { VirtualKey.A, VirtualKey.LeftShift },
                true);
            Assert.IsTrue(decision.StopRecording);
            Assert.IsTrue(decision.MoveFocusBackward);
            Assert.IsFalse(decision.RestorePreviousKeys);
        }

        [TestMethod]
        [DataRow(false, (int)VirtualKey.LeftShift)]
        [DataRow(false, (int)VirtualKey.Control)]
        [DataRow(true, (int)VirtualKey.Control)]
        [DataRow(true, (int)VirtualKey.A)]
        public void TabReleaseOrModifiedTabThatIsNotShiftNavigationContinuesRecording(bool keyDown, int pressed)
        {
            var keys = new[] { (VirtualKey)pressed };
            var decision = RecordingKeyPolicy.DecideEvent(true, false, VirtualKey.Tab, keyDown, keys, keys, true);
            Assert.IsTrue(decision.HandleEvent);
            Assert.IsFalse(decision.StopRecording);
        }

        [TestMethod]
        public void TabReleaseWhosePressPredatesRecordingDoesNotExit()
        {
            var decision = RecordingKeyPolicy.DecideEvent(true, false, VirtualKey.Tab, false, Array.Empty<VirtualKey>(), Array.Empty<VirtualKey>(), false);
            Assert.IsTrue(decision.HandleEvent);
            Assert.IsFalse(decision.StopRecording);
        }

        [TestMethod]
        public void CaptureIgnoresRepeatBeforeLimitAndChecksModifierLimitBeforeVariantReplacement()
        {
            var pressed = new[] { VirtualKey.LeftWindows, VirtualKey.LeftControl, VirtualKey.LeftMenu, VirtualKey.LeftShift };
            Assert.AreEqual(RecordingCaptureDecision.IgnoreRepeat, RecordingKeyPolicy.DecideCapture(VirtualKey.LeftControl, pressed, RemappingHelper.IsModifierKey));
            Assert.AreEqual(RecordingCaptureDecision.InputLimit, RecordingKeyPolicy.DecideCapture(VirtualKey.RightControl, pressed, RemappingHelper.IsModifierKey));
            Assert.AreEqual(RecordingCaptureDecision.Capture, RecordingKeyPolicy.DecideCapture(VirtualKey.A, pressed, RemappingHelper.IsModifierKey));
            Assert.AreEqual(RecordingCaptureDecision.InputLimit, RecordingKeyPolicy.DecideCapture(VirtualKey.B, pressed.Append(VirtualKey.A).ToArray(), RemappingHelper.IsModifierKey));
        }

        private static int Code(string key) => key switch
        {
            "Ctrl" => 162,
            "RightCtrl" => 163,
            "Shift" => 160,
            "A" => 65,
            "B" => 66,
            "C" => 67,
            "D" => 68,
            _ => throw new InvalidOperationException("The policy must not classify empty placeholders."),
        };

        // A boundary fixture, not a replacement for the native key classifier used in production.
        private static int Type(int code) => code is 162 or 163 ? 1 : code == 160 ? 3 : 4;
    }
}
