// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.User32;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// The menu of the tray icon.
/// </summary>
internal static unsafe class TrayMenu
{
    private const int AllowDarkMode = 1;

    private static bool _isOpen;

    /// <summary>
    /// Shows the menu until something is chosen or the menu is closed. A choice arrives as WM_COMMAND.
    /// </summary>
    internal static void Show(int x, int y)
    {
        // The click that opened the menu goes on to report WM_CONTEXTMENU.
        if (_isOpen)
        {
            return;
        }

        FollowSystemTheme();
        nint menu = Create();
        uint alignment = Bridge.GetSystemMetrics(SM_MENUDROPALIGNMENT) == 0 ? 0 : TPM_RIGHTALIGN;

        // Only a menu of the foreground window closes when somebody clicks elsewhere.
        Bridge.SetForegroundWindow(MessageLoop.Window);
        _isOpen = true;
        Bridge.TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_WORKAREA | alignment, x, y, MessageLoop.Window, 0);
        _isOpen = false;
        Bridge.DestroyMenu(menu);

        // Who closed the menu with a key goes on with the keyboard, at the icon. With GetKeyState, the next menu
        // would ignore the keyboard after a click elsewhere has closed this one.
        if (Bridge.GetAsyncKeyState(VK_ESCAPE) < 0 || Bridge.GetAsyncKeyState(VK_RETURN) < 0)
        {
            TrayIcon.ReturnFocus();
        }
    }

    private static nint Create()
    {
        nint menu = Bridge.CreatePopupMenu();
        Choice[][] groups = Manager.Choices;

        if (Manager.Remaining != null)
        {
            Bridge.AppendMenuW(menu, MF_GRAYED, 0, Manager.State);
            Bridge.AppendMenuW(menu, MF_SEPARATOR, 0, null);
        }

        Append(menu, groups[0]);

        foreach (Choice[] group in groups[1..])
        {
            Bridge.AppendMenuW(menu, MF_SEPARATOR, 0, null);
            Append(menu, group);
        }

        Bridge.SetMenuInfo(menu, new MenuInfo { CbSize = (uint)sizeof(MenuInfo), FMask = MIM_STYLE, DwStyle = MNS_AUTO_DISMISS });
        return menu;
    }

    private static void Append(nint menu, Choice[] choices)
    {
        foreach (Choice choice in choices)
        {
            uint flags = (choice.IsChecked == true ? MF_CHECKED : 0) | (choice.IsSwitch ? 0 : MFT_RADIOCHECK) | (choice.IsEnabled ? 0 : MF_GRAYED);
            nuint target = (nuint)choice.Command;

            if (choice.Choices.Length > 0)
            {
                nint submenu = Bridge.CreatePopupMenu();
                Append(submenu, choice.Choices);
                flags |= MF_POPUP;
                target = (nuint)submenu;
            }

            Bridge.AppendMenuW(menu, flags, target, choice.Text);
        }
    }

    // Menus are light unless the application asks for the colors Windows uses.
    private static void FollowSystemTheme()
    {
        try
        {
            Bridge.SetPreferredAppMode(AllowDarkMode);
            Bridge.RefreshImmersiveColorPolicyState();
            Bridge.FlushMenuThemes();
        }
        catch (Exception)
        {
            // These functions are not documented. Without them the menu is light.
        }
    }
}
