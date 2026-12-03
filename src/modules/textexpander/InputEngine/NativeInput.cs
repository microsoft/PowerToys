// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Microsoft.PowerToys.InputEngine;

/// <summary>
/// Win32 key-classification and target-window inspection helpers used by the input engine.
/// </summary>
public static partial class NativeInput
{
    /// <summary>
    /// Top-level window class name of Windows Terminal (stable, Preview, and Canary).
    /// </summary>
    public const string WindowsTerminalWindowClass = "CASCADIA_HOSTING_WINDOW_CLASS";

    /// <summary>
    /// Top-level window class name of the classic Windows console host (conhost).
    /// </summary>
    public const string ConsoleWindowClass = "ConsoleWindowClass";

    private const uint MapVkToVsc = 0;
    private const uint GaRoot = 2;

    private const string NotepadWindowClass = "Notepad";
    private const string Windows11NotepadTextBoxClass = "NotepadTextBox";
    private const string RichEditD2DClass = "RichEditD2DPT";
    private const string DesktopWindowContentBridgeClass = "Windows.UI.Composition.DesktopWindowContentBridge";
    private const string DesktopChildSiteBridgeClass = "Microsoft.UI.Content.DesktopChildSiteBridge";

    private const ushort VkCancel = 0x03;
    private const ushort VkPrior = 0x21;
    private const ushort VkNext = 0x22;
    private const ushort VkEnd = 0x23;
    private const ushort VkHome = 0x24;
    private const ushort VkLeft = 0x25;
    private const ushort VkUp = 0x26;
    private const ushort VkRight = 0x27;
    private const ushort VkDown = 0x28;
    private const ushort VkSnapshot = 0x2C;
    private const ushort VkInsert = 0x2D;
    private const ushort VkDelete = 0x2E;
    private const ushort VkLWin = 0x5B;
    private const ushort VkRWin = 0x5C;
    private const ushort VkApps = 0x5D;
    private const ushort VkSleep = 0x5F;
    private const ushort VkDivide = 0x6F;
    private const ushort VkNumLock = 0x90;
    private const ushort VkRControl = 0xA3;
    private const ushort VkRMenu = 0xA5;
    private const ushort VkBrowserBack = 0xA6;
    private const ushort VkLaunchApp2 = 0xB7;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="vk"/> is an extended key that requires
    /// <c>KEYEVENTF_EXTENDEDKEY</c> when synthesized via <c>SendInput</c>.
    /// </summary>
    /// <param name="vk">The Win32 virtual-key code.</param>
    /// <returns><see langword="true"/> if <paramref name="vk"/> is an extended virtual key; otherwise <see langword="false"/>.</returns>
    public static bool IsExtendedKey(ushort vk)
    {
        return vk switch
        {
            VkCancel
            or VkPrior
            or VkNext
            or VkEnd
            or VkHome
            or VkLeft
            or VkUp
            or VkRight
            or VkDown
            or VkSnapshot
            or VkInsert
            or VkDelete
            or VkLWin
            or VkRWin
            or VkApps
            or VkSleep
            or VkDivide
            or VkNumLock
            or VkRControl
            or VkRMenu => true,
            >= VkBrowserBack and <= VkLaunchApp2 => true,
            _ => false,
        };
    }

    /// <summary>
    /// Translates a Win32 virtual-key code into its hardware scan code via <c>MapVirtualKeyW</c> (<c>MAPVK_VK_TO_VSC</c>).
    /// </summary>
    /// <param name="vk">The Win32 virtual-key code.</param>
    /// <returns>The mapped scan code, or <c>0</c> if there is no translation.</returns>
    public static ushort MapVirtualKeyToScanCode(ushort vk)
    {
        return (ushort)MapVirtualKeyW(vk, MapVkToVsc);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="hwnd"/> is a Windows 11 Notepad top-level or child window.
    /// Classic Win32 Notepad windows (which host only a plain <c>Edit</c> control) return <see langword="false"/>.
    /// </summary>
    /// <param name="hwnd">The window handle to inspect.</param>
    /// <returns><see langword="true"/> if <paramref name="hwnd"/> belongs to Windows 11 Notepad; otherwise <see langword="false"/>.</returns>
    public static bool IsWindows11NotepadWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        IntPtr root = GetAncestor(hwnd, GaRoot);
        if (root == IntPtr.Zero)
        {
            root = hwnd;
        }

        string? rootClass = TryGetWindowClassName(root);
        if (!string.Equals(rootClass, NotepadWindowClass, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (hwnd != root)
        {
            string? childClass = TryGetWindowClassName(hwnd);
            if (string.Equals(childClass, Windows11NotepadTextBoxClass, StringComparison.OrdinalIgnoreCase)
                || string.Equals(childClass, RichEditD2DClass, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return FindWindowExW(root, IntPtr.Zero, Windows11NotepadTextBoxClass, null) != IntPtr.Zero
            || FindWindowExW(root, IntPtr.Zero, RichEditD2DClass, null) != IntPtr.Zero
            || FindWindowExW(root, IntPtr.Zero, DesktopWindowContentBridgeClass, null) != IntPtr.Zero
            || FindWindowExW(root, IntPtr.Zero, DesktopChildSiteBridgeClass, null) != IntPtr.Zero;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="className"/> identifies a standard Win32 or Windows Forms
    /// Edit or RichEdit control class.
    /// </summary>
    /// <param name="className">The Win32 window class name.</param>
    /// <returns><see langword="true"/> if <paramref name="className"/> is a recognized edit control class; otherwise <see langword="false"/>.</returns>
    public static bool IsEditControlClassName(string? className)
    {
        if (string.IsNullOrEmpty(className))
        {
            return false;
        }

        ReadOnlySpan<char> name = className.AsSpan();
        return name.Equals("Edit", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("WindowsForms10.RichEdit", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="className"/> identifies Windows Terminal or the classic console host.
    /// </summary>
    /// <param name="className">The Win32 window class name.</param>
    /// <returns><see langword="true"/> if <paramref name="className"/> is a terminal window class; otherwise <see langword="false"/>.</returns>
    public static bool IsTerminalWindowClassName(string? className)
    {
        return string.Equals(className, WindowsTerminalWindowClass, StringComparison.OrdinalIgnoreCase)
            || string.Equals(className, ConsoleWindowClass, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads the Win32 class name of <paramref name="hwnd"/>, or returns <see langword="null"/> if unavailable.
    /// </summary>
    /// <param name="hwnd">The window handle to inspect.</param>
    /// <returns>The window class name, or <see langword="null"/>.</returns>
    public static string? TryGetWindowClassName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        // Win32 limits registered window class names to 256 characters including the null terminator.
        unsafe
        {
            char* buffer = stackalloc char[256];
            int length = GetClassNameW(hwnd, buffer, 256);
            return length > 0 ? new string(buffer, 0, length) : null;
        }
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint MapVirtualKeyW(uint uCode, uint uMapType);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial int GetClassNameW(IntPtr hWnd, char* lpClassName, int nMaxCount);

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr FindWindowExW(IntPtr hWndParent, IntPtr hWndChildAfter, string? lpszClass, string? lpszWindow);
}
