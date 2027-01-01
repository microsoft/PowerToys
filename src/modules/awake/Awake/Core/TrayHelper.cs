// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.User32;
using Awake.Properties;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;

namespace Awake.Core
{
    /// <summary>
    /// Helper class used to manage the system tray.
    /// </summary>
    /// <remarks>
    /// Because Awake is a console application, there is no built-in
    /// way to embed UI components so we have to heavily rely on the native Windows API.
    /// </remarks>
    internal static unsafe class TrayHelper
    {
        private static bool _isMenuOpen;

        private static IntPtr TrayMenu { get; set; }

        internal static void ShowContextMenu(int x, int y)
        {
            // The click that opened the menu goes on to report WM_CONTEXTMENU.
            if (_isMenuOpen)
            {
                return;
            }

            ClearExistingTrayMenu();
            CreateNewTrayMenu(Manager.IsOwnedByPowerToys, Manager.Settings.KeepDisplayOn, Manager.Settings.AllowDisplayOffWhileLocked, Manager.Settings.Mode);
            InsertAwakeModeMenuItems(Manager.Settings.Mode);
            CreateAwakeTimeSubMenu(Manager.TrayTimes, Manager.Settings.Mode == AwakeMode.TIMED);

            Bridge.SetForegroundWindow(MessageLoop.Window);

            // Set menu information
            MenuInfo menuInfo = new()
            {
                CbSize = (uint)sizeof(MenuInfo),
                FMask = Native.Constants.MIM_STYLE,
                DwStyle = Native.Constants.MNS_AUTO_DISMISS,
            };
            Bridge.SetMenuInfo(TrayMenu, menuInfo);

            _isMenuOpen = true;
            Bridge.TrackPopupMenuEx(
                  TrayMenu,
                  Native.Constants.TPM_LEFT_ALIGN | Native.Constants.TPM_BOTTOMALIGN | Native.Constants.TPM_LEFT_BUTTON,
                  x,
                  y,
                  MessageLoop.Window,
                  IntPtr.Zero);
            _isMenuOpen = false;

            // Who closed the menu with a key goes on with the keyboard, at the icon. With GetKeyState, the next menu
            // would ignore the keyboard after a click elsewhere has closed this one.
            if (Bridge.GetAsyncKeyState(Native.Constants.VK_ESCAPE) < 0 || Bridge.GetAsyncKeyState(Native.Constants.VK_RETURN) < 0)
            {
                TrayIcon.ReturnFocus();
            }
        }

        private static void ClearExistingTrayMenu()
        {
            if (TrayMenu != IntPtr.Zero && !Bridge.DestroyMenu(TrayMenu))
            {
                int errorCode = Marshal.GetLastWin32Error();
                Logger.LogError($"Failed to destroy menu: {errorCode}");
            }
        }

        private static void CreateNewTrayMenu(bool startedFromPowerToys, bool keepDisplayOn, bool allowDisplayOffWhileLocked, AwakeMode mode)
        {
            TrayMenu = Bridge.CreatePopupMenu();

            if (TrayMenu == IntPtr.Zero)
            {
                return;
            }

            if (!startedFromPowerToys)
            {
                InsertMenuItem(0, TrayCommands.TC_EXIT, Resources.AWAKE_EXIT);
            }

            InsertMenuItem(0, TrayCommands.TC_DISPLAY_SETTING, Resources.AWAKE_KEEP_SCREEN_ON, keepDisplayOn, mode == AwakeMode.PASSIVE);
            InsertMenuItem(1, TrayCommands.TC_ALLOW_DISPLAY_OFF_LOCKED, Resources.AWAKE_ALLOW_DISPLAY_OFF_LOCKED, allowDisplayOffWhileLocked, mode == AwakeMode.PASSIVE || !keepDisplayOn);

            if (!startedFromPowerToys)
            {
                InsertSeparator(2);
            }
        }

        private static void InsertMenuItem(int position, TrayCommands command, string text, bool checkedState = false, bool disabled = false)
        {
            uint state = Native.Constants.MF_BYPOSITION | Native.Constants.MF_STRING;
            state |= checkedState ? Native.Constants.MF_CHECKED : Native.Constants.MF_UNCHECKED;
            state |= disabled ? Native.Constants.MF_DISABLED : Native.Constants.MF_ENABLED;

            Bridge.InsertMenuW(TrayMenu, (uint)position, state, (uint)command, text);
        }

        private static void InsertSeparator(int position)
        {
            Bridge.InsertMenuW(TrayMenu, (uint)position, Native.Constants.MF_BYPOSITION | Native.Constants.MF_SEPARATOR, 0, string.Empty);
        }

        private static void CreateAwakeTimeSubMenu(Dictionary<string, uint> trayTimeShortcuts, bool isChecked = false)
        {
            nint awakeTimeMenu = Bridge.CreatePopupMenu();
            int i = 0;
            foreach (var shortcut in trayTimeShortcuts)
            {
                Bridge.InsertMenuW(awakeTimeMenu, (uint)i, Native.Constants.MF_BYPOSITION | Native.Constants.MF_STRING, (uint)TrayCommands.TC_TIME + (uint)i, shortcut.Key);
                i++;
            }

            Bridge.InsertMenuW(TrayMenu, 0, Native.Constants.MF_BYPOSITION | Native.Constants.MF_POPUP | (isChecked ? Native.Constants.MF_CHECKED : Native.Constants.MF_UNCHECKED), (nuint)awakeTimeMenu, Resources.AWAKE_KEEP_ON_INTERVAL);
        }

        private static void InsertAwakeModeMenuItems(AwakeMode mode)
        {
            InsertSeparator(0);

            InsertMenuItem(0, TrayCommands.TC_MODE_PASSIVE, Resources.AWAKE_OFF, mode == AwakeMode.PASSIVE);
            InsertMenuItem(0, TrayCommands.TC_MODE_INDEFINITE, Resources.AWAKE_KEEP_INDEFINITELY, mode == AwakeMode.INDEFINITE);
            InsertMenuItem(0, TrayCommands.TC_MODE_EXPIRABLE, Resources.AWAKE_KEEP_UNTIL_EXPIRATION, mode == AwakeMode.EXPIRABLE, true);
        }
    }
}
