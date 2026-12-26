// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using KeyboardManagerEditorUI.Domain;
using KeyboardManagerEditorUI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public sealed class MappingEditorPolicyTests
    {
        private static readonly string[] TriggerKeys = { "A" };

        [TestMethod]
        [DataRow(true, "A", 0, true)]
        [DataRow(true, "A", 5, true)]
        [DataRow(true, "A", 1, false)]
        [DataRow(true, "A", 2, false)]
        [DataRow(true, "A", 3, false)]
        [DataRow(true, "A", 4, false)]
        [DataRow(false, "A", 0, false)]
        [DataRow(false, "A", 5, false)]
        [DataRow(true, "", 0, false)]
        [DataRow(true, ";", 5, false)]
        [DataRow(true, "Ctrl;", 0, true)]
        [DataRow(true, "Ctrl;;", 5, true)]
        [DataRow(true, "Ctrl;A", 0, false)]
        [DataRow(true, " ;", 0, true)]
        public void ConditionEligibilityCountsRealSlotsAndRequiresKeyboardKeyOrDisableAction(bool keyboardTrigger, string keys, int action, bool expected)
        {
            Assert.AreEqual(
                expected,
                MappingEditorPolicy.IsConditionEligible(keyboardTrigger, keys.Split(';'), (MappingAction)action));
        }

        [TestMethod]
        [DataRow(1, null, true, true, ValidationErrorType.EmptyTargetText)]
        [DataRow(1, "", true, true, ValidationErrorType.EmptyTargetText)]
        [DataRow(1, " \t ", true, true, ValidationErrorType.EmptyTargetText)]
        [DataRow(1, " text ", true, true, ValidationErrorType.NoError)]
        [DataRow(1, "", false, true, ValidationErrorType.NoError)]
        [DataRow(1, "", true, false, ValidationErrorType.NoError)]
        [DataRow(2, null, true, true, ValidationErrorType.EmptyUrl)]
        [DataRow(2, "", true, true, ValidationErrorType.EmptyUrl)]
        [DataRow(2, " \t ", true, true, ValidationErrorType.EmptyUrl)]
        [DataRow(2, " https://example.com ", true, true, ValidationErrorType.NoError)]
        [DataRow(2, "", false, true, ValidationErrorType.NoError)]
        [DataRow(2, "", true, false, ValidationErrorType.NoError)]
        [DataRow(3, null, true, true, ValidationErrorType.EmptyProgramPath)]
        [DataRow(3, "", true, true, ValidationErrorType.EmptyProgramPath)]
        [DataRow(3, " \t ", true, true, ValidationErrorType.EmptyProgramPath)]
        [DataRow(3, " notepad.exe ", true, true, ValidationErrorType.NoError)]
        [DataRow(3, "", false, true, ValidationErrorType.NoError)]
        [DataRow(3, "", true, false, ValidationErrorType.NoError)]
        [DataRow(0, "", true, true, ValidationErrorType.NoError)]
        [DataRow(4, "", true, true, ValidationErrorType.NoError)]
        [DataRow(5, "", true, true, ValidationErrorType.NoError)]
        public void InlineErrorsRequireDirtyAvailableActiveFieldAndPreserveWhitespaceRules(
            int action,
            string value,
            bool available,
            bool dirty,
            ValidationErrorType expected)
        {
            var active = new InlineFieldState(available, dirty, value);
            var other = new InlineFieldState(true, true, string.Empty);
            MappingAction mappingAction = (MappingAction)action;
            Assert.AreEqual(
                expected,
                MappingEditorPolicy.InlineError(
                    mappingAction,
                    mappingAction == MappingAction.Text ? active : other,
                    mappingAction == MappingAction.OpenUrl ? active : other,
                    mappingAction == MappingAction.OpenApp ? active : other));
        }

        [TestMethod]
        public void SwitchingActionsUsesOnlyCurrentOutputDirtyState()
        {
            var text = new InlineFieldState(true, true, string.Empty);
            var url = new InlineFieldState(true, true, "https://example.com");
            var program = new InlineFieldState(true, false, string.Empty);
            Assert.AreEqual(ValidationErrorType.EmptyTargetText, MappingEditorPolicy.InlineError(MappingAction.Text, text, url, program));
            Assert.AreEqual(ValidationErrorType.NoError, MappingEditorPolicy.InlineError(MappingAction.OpenUrl, text, url, program));
            Assert.AreEqual(ValidationErrorType.NoError, MappingEditorPolicy.InlineError(MappingAction.OpenApp, text, url, program));
            Assert.AreEqual(
                ValidationErrorType.EmptyProgramPath,
                MappingEditorPolicy.InlineError(MappingAction.OpenApp, text, url, program with { IsDirty = true }));
        }

        [TestMethod]
        public void InlineWhitespaceErrorDoesNotChangeAcceptedTextCompletenessSemantics()
        {
            var draft = new MappingDraft(TriggerKeys, Array.Empty<string>()) { Action = MappingAction.Text, Text = " \t " };
            Assert.IsTrue(draft.IsInputComplete);
            Assert.AreEqual(
                ValidationErrorType.EmptyTargetText,
                MappingEditorPolicy.InlineError(
                    draft.Action,
                    new InlineFieldState(true, true, draft.Text),
                    default,
                    default));
        }
    }
}
