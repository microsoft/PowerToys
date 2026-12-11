// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using KeyboardManagerEditorUI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    /// <summary>
    /// A keyboard without a name of its own is shown with a label built from its device path.
    /// The label's wording comes from the two formats passed in (the editor passes its resource
    /// strings), so the tests use formats that are not the English ones.
    /// </summary>
    [TestClass]
    public class KeyboardDisplayNameTests
    {
        private const string VendorProductFormat = "KB [{0}:{1}]";
        private const string DeviceFormat = "KB <{0}>";

        [TestMethod]
        public void Format_UsesTheKeyboardsOwnNameWhenItHasOne()
        {
            Assert.AreEqual("Office Keyboard", Format("Office Keyboard", @"\\?\HID#VID_04FE&PID_0021&MI_00"));
        }

        [DataTestMethod]
        [DataRow(null)]
        [DataRow("")]
        public void Format_BuildsTheLabelFromTheVendorAndProductIds(string name)
        {
            Assert.AreEqual("KB [046D:C52B]", Format(name, @"\\?\HID#VID_046D&PID_C52B&MI_00"));
            Assert.AreEqual("KB [046D:C52B]", Format(name, @"\\?\hid#vid_046d&pid_c52b&mi_00"));
        }

        // Bluetooth paths write the ids as "VID&0002046d": the first four digits are the id source.
        [TestMethod]
        public void Format_ReadsBluetoothIds()
        {
            Assert.AreEqual(
                "KB [046D:B342]",
                Format(string.Empty, @"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0002046d_PID&b342"));
        }

        [TestMethod]
        public void Format_WithoutIds_ShowsTheDevicePartOfThePath()
        {
            Assert.AreEqual("KB <KEYBOARD0>", Format(string.Empty, @"\\?\ROOT#KEYBOARD0"));
            Assert.AreEqual("KB <virtual-keyboard>", Format(string.Empty, "virtual-keyboard"));
        }

        [TestMethod]
        public void Format_WithoutIds_ShortensALongDevicePart()
        {
            string longPart = new string('a', 43);

            Assert.AreEqual("KB <" + new string('a', 40) + "…>", Format(string.Empty, @"\\?\ROOT#" + longPart));
        }

        private static string Format(string name, string devicePath) =>
            KeyboardDisplayName.Format(name, devicePath, VendorProductFormat, DeviceFormat);
    }
}
