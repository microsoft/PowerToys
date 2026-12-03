// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.InputEngine.UnitTests;

[TestClass]
public sealed class NativeInputTests
{
    private static readonly ushort[] ExtendedVirtualKeys =
    [
        0x03, // VK_CANCEL
        0x21, // VK_PRIOR
        0x22, // VK_NEXT
        0x23, // VK_END
        0x24, // VK_HOME
        0x25, // VK_LEFT
        0x26, // VK_UP
        0x27, // VK_RIGHT
        0x28, // VK_DOWN
        0x2C, // VK_SNAPSHOT
        0x2D, // VK_INSERT
        0x2E, // VK_DELETE
        0x5B, // VK_LWIN
        0x5C, // VK_RWIN
        0x5D, // VK_APPS
        0x5F, // VK_SLEEP
        0x6F, // VK_DIVIDE
        0x90, // VK_NUMLOCK
        0xA3, // VK_RCONTROL
        0xA5, // VK_RMENU
        0xA6, // VK_BROWSER_BACK
        0xA7, // VK_BROWSER_FORWARD
        0xA8, // VK_BROWSER_REFRESH
        0xA9, // VK_BROWSER_STOP
        0xAA, // VK_BROWSER_SEARCH
        0xAB, // VK_BROWSER_FAVORITES
        0xAC, // VK_BROWSER_HOME
        0xAD, // VK_VOLUME_MUTE
        0xAE, // VK_VOLUME_DOWN
        0xAF, // VK_VOLUME_UP
        0xB0, // VK_MEDIA_NEXT_TRACK
        0xB1, // VK_MEDIA_PREV_TRACK
        0xB2, // VK_MEDIA_STOP
        0xB3, // VK_MEDIA_PLAY_PAUSE
        0xB4, // VK_LAUNCH_MAIL
        0xB5, // VK_LAUNCH_MEDIA_SELECT
        0xB6, // VK_LAUNCH_APP1
        0xB7, // VK_LAUNCH_APP2
    ];

    private static readonly ushort[] NonExtendedVirtualKeys =
    [
        0x00,
        0x08, // VK_BACK
        0x09, // VK_TAB
        0x0D, // VK_RETURN
        0x10, // VK_SHIFT
        0x11, // VK_CONTROL
        0x12, // VK_MENU
        0x20, // VK_SPACE
        0x41, // 'A'
        0x60, // VK_NUMPAD0
        0xA0, // VK_LSHIFT
        0xA1, // VK_RSHIFT
        0xA2, // VK_LCONTROL
        0xA4, // VK_LMENU
    ];

    private static readonly string[] EditControlClasses =
    [
        "Edit",
        "EDIT",
        "RichEdit",
        "RichEdit20A",
        "RichEdit20W",
        "RICHEDIT50W",
        "RichEditD2DPT",
        "WindowsForms10.EDIT.app.0.141b42a_r8_ad1",
        "WindowsForms10.RichEdit20W.app.0.141b42a_r8_ad1",
        "WindowsForms10.RICHEDIT50W.app.0.141b42a_r8_ad1",
    ];

    private static readonly string?[] NonEditControlClasses =
    [
        null,
        string.Empty,
        "EditBox",
        "MyEdit",
        "Button",
        "Notepad",
        "WindowsForms10.Window.8.app.0.141b42a_r8_ad1",
    ];

    private static readonly string[] TerminalClasses =
    [
        "CASCADIA_HOSTING_WINDOW_CLASS",
        "cascadia_hosting_window_class",
        "ConsoleWindowClass",
        "consolewindowclass",
    ];

    private static readonly string?[] NonTerminalClasses =
    [
        null,
        string.Empty,
        "Notepad",
        "Edit",
        "CASCADIA_HOSTING_WINDOW_CLASS_EXTRA",
        "ConsoleWindowClass2",
    ];

    [TestMethod]
    public void IsExtendedKeyMatchesFullWindowsAndKbmExtendedKeySet()
    {
        foreach (ushort vk in ExtendedVirtualKeys)
        {
            Assert.IsTrue(NativeInput.IsExtendedKey(vk), $"Expected VK 0x{vk:X2} to be extended.");
        }
    }

    [TestMethod]
    public void IsExtendedKeyReturnsFalseForNonExtendedKeys()
    {
        foreach (ushort vk in NonExtendedVirtualKeys)
        {
            Assert.IsFalse(NativeInput.IsExtendedKey(vk), $"Expected VK 0x{vk:X2} not to be extended.");
        }
    }

    [TestMethod]
    public void MapVirtualKeyToScanCodeMapsKnownKeysAndReturnsZeroForUnmapped()
    {
        Assert.AreNotEqual((ushort)0, NativeInput.MapVirtualKeyToScanCode(0x25)); // VK_LEFT
        Assert.AreEqual((ushort)0, NativeInput.MapVirtualKeyToScanCode(0));
    }

    [TestMethod]
    public void IsEditControlClassNameMatchesEditRichEditAndWinFormsControls()
    {
        foreach (string className in EditControlClasses)
        {
            Assert.IsTrue(NativeInput.IsEditControlClassName(className), $"Expected '{className}' to match.");
        }

        foreach (string? className in NonEditControlClasses)
        {
            Assert.IsFalse(NativeInput.IsEditControlClassName(className), $"Expected '{className ?? "<null>"}' not to match.");
        }
    }

    [TestMethod]
    public void IsTerminalWindowClassNameMatchesWindowsTerminalAndConsole()
    {
        foreach (string className in TerminalClasses)
        {
            Assert.IsTrue(NativeInput.IsTerminalWindowClassName(className), $"Expected '{className}' to match.");
        }

        foreach (string? className in NonTerminalClasses)
        {
            Assert.IsFalse(NativeInput.IsTerminalWindowClassName(className), $"Expected '{className ?? "<null>"}' not to match.");
        }
    }

    [TestMethod]
    public void IsWindows11NotepadWindowReturnsFalseForZeroHandle()
    {
        Assert.IsFalse(NativeInput.IsWindows11NotepadWindow(IntPtr.Zero));
        Assert.IsNull(NativeInput.TryGetWindowClassName(IntPtr.Zero));
    }
}
