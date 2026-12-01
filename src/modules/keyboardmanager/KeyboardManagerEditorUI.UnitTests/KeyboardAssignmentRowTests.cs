// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using KeyboardManagerEditorUI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    /// <summary>
    /// The row of the keyboard that was typed on is marked with a glyph, which a screen reader
    /// does not read. The row also offers the same as text for assistive technology.
    /// </summary>
    [TestClass]
    public class KeyboardAssignmentRowTests
    {
        [TestMethod]
        public void TypingHelpText_IsTheStatusTextOnlyWhileTheRowIsTheTypedOne()
        {
            var row = new KeyboardAssignmentRow { DisplayName = "Keyboard A", TypedStatusText = "typed here" };
            Assert.AreEqual(string.Empty, row.TypingHelpText);

            row.IsTyping = true;
            Assert.AreEqual("typed here", row.TypingHelpText);

            row.IsTyping = false;
            Assert.AreEqual(string.Empty, row.TypingHelpText);
        }

        // The help text is bound one-way, so the row must report it as changed with IsTyping.
        [TestMethod]
        public void IsTyping_ReportsTheHelpTextAsChanged()
        {
            var row = new KeyboardAssignmentRow { TypedStatusText = "typed here" };
            var changed = new List<string>();
            row.PropertyChanged += (sender, e) => changed.Add(e.PropertyName ?? string.Empty);

            row.IsTyping = true;

            CollectionAssert.Contains(changed, nameof(KeyboardAssignmentRow.IsTyping));
            CollectionAssert.Contains(changed, nameof(KeyboardAssignmentRow.TypingHelpText));
        }
    }
}
