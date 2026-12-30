// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CommonLibTest
{
    [TestClass]
    public class AdvancedPasteCustomActionTests
    {
        [TestMethod]
        [DataRow(106)]
        [DataRow(107)]
        [DataRow(109)]
        public void CloneAndUpdate_PreserveNumpadOperatorShortcut(int keyCode)
        {
            var action = new AdvancedPasteCustomAction
            {
                Name = "Original",
                Prompt = "Original prompt",
                Shortcut = new HotkeySettings(win: true, ctrl: true, alt: false, shift: true, code: keyCode)
                {
                    Key = "stored key",
                },
            };

            var clone = (AdvancedPasteCustomAction)action.Clone();
            Assert.AreNotSame(action.Shortcut, clone.Shortcut);
            AssertShortcut(clone.Shortcut, keyCode);

            clone.Name = "Edited";
            clone.Prompt = "Edited prompt";
            action.Update(clone);

            Assert.AreEqual("Edited", action.Name);
            Assert.AreEqual("Edited prompt", action.Prompt);
            Assert.AreNotSame(clone.Shortcut, action.Shortcut);
            AssertShortcut(action.Shortcut, keyCode);
        }

        private static void AssertShortcut(HotkeySettings shortcut, int keyCode)
        {
            Assert.IsTrue(shortcut.Win);
            Assert.IsTrue(shortcut.Ctrl);
            Assert.IsFalse(shortcut.Alt);
            Assert.IsTrue(shortcut.Shift);
            Assert.AreEqual(keyCode, shortcut.Code);
            Assert.AreEqual("stored key", shortcut.Key);
        }
    }
}
