// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Settings.UI.UnitTests.Settings;

[TestClass]
public class ICmdReprParsableTests
{
    [TestMethod]
    public void KeyboardKeysPropertyParsing()
    {
        {
            Assert.IsTrue(KeyboardKeysProperty.TryParseFromCmd("win+ctrl+Alt+sHifT+Q", out var hotkey));

            Assert.AreEqual(new KeyboardKeysProperty { Value = new HotkeySettings(true, true, true, true, 0x51) }, hotkey);
        }

        {
            Assert.IsTrue(KeyboardKeysProperty.TryParseFromCmd("CTRL+z", out var hotkey));
            Assert.AreEqual(new KeyboardKeysProperty { Value = new HotkeySettings(false, true, false, false, 0x5A) }, hotkey);
        }

        {
            Assert.IsTrue(KeyboardKeysProperty.TryParseFromCmd("shift+ALT+0x59", out var hotkey));
            Assert.AreEqual(new KeyboardKeysProperty { Value = new HotkeySettings(false, false, true, true, 0x59) }, hotkey);
        }

        {
            Assert.IsTrue(KeyboardKeysProperty.TryParseFromCmd("alt+Space", out var hotkey));
            Assert.AreEqual(new KeyboardKeysProperty { Value = new HotkeySettings(false, false, true, false, 0x20) }, hotkey);
        }
    }

    [TestMethod]
    public void KeyboardKeysPropertyNumpadMultiply_RoundTripsThroughCommandLine()
    {
        var expected = new KeyboardKeysProperty { Value = new HotkeySettings(false, true, false, false, 0x6A) };

        Assert.AreEqual("Ctrl + * (Numpad)", expected.Value.ToString());
        Assert.IsTrue(expected.TryToCmdRepresentable(out var command));
        Assert.AreEqual("Ctrl+0x6A", command);
        Assert.IsTrue(KeyboardKeysProperty.TryParseFromCmd(command, out var parsed));
        Assert.AreEqual(expected, parsed);
    }

    [TestMethod]
    public void KeyboardKeysPropertyNumpadMultiply_ParsesLegacyAsteriskAlias()
    {
        Assert.IsTrue(KeyboardKeysProperty.TryParseFromCmd("Ctrl+*", out var parsed));
        Assert.AreEqual(
            new KeyboardKeysProperty { Value = new HotkeySettings(false, true, false, false, 0x6A) },
            parsed);
    }

    [TestMethod]
    public void KeyboardKeysPropertyNumpadAdd_RoundTripsThroughCommandLine()
    {
        // Unlike numpad multiply, there is no legacy "+" alias: '+' is also the
        // modifier separator in the command-line grammar, so a bare "+" key token
        // could never have round-tripped. Only the stable VK code form is supported.
        var expected = new KeyboardKeysProperty { Value = new HotkeySettings(false, true, false, false, 0x6B) };

        Assert.AreEqual("Ctrl + + (Numpad)", expected.Value.ToString());
        Assert.IsTrue(expected.TryToCmdRepresentable(out var command));
        Assert.AreEqual("Ctrl+0x6B", command);
        Assert.IsTrue(KeyboardKeysProperty.TryParseFromCmd(command, out var parsed));
        Assert.AreEqual(expected, parsed);
    }

    [TestMethod]
    public void BoolPropertyParsing()
    {
        {
            Assert.IsTrue(BoolProperty.TryParseFromCmd("True", out var result));
            Assert.AreEqual(new BoolProperty(true), result);
        }

        {
            Assert.IsTrue(BoolProperty.TryParseFromCmd("false", out var result));
            Assert.AreEqual(new BoolProperty(false), result);
        }
    }

    [TestMethod]
    public void IntPropertyParsing()
    {
        {
            Assert.IsTrue(IntProperty.TryParseFromCmd("123", out var result));
            Assert.AreEqual(new IntProperty(123), result);
        }

        {
            Assert.IsTrue(IntProperty.TryParseFromCmd("1500", out var result));
            Assert.AreEqual(new IntProperty(1500), result);
            Assert.AreNotEqual(new IntProperty(15), result);
        }
    }

    [TestMethod]
    public void MouseJumpThumbnailSizeParsing()
    {
        {
            Assert.IsTrue(MouseJumpThumbnailSize.TryParseFromCmd("1920x1080", out var result));
            Assert.AreEqual(new MouseJumpThumbnailSize { Width = 1920, Height = 1080 }, result);
        }
    }
}
