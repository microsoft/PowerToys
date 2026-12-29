// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.Shell32;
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
        internal const uint TimerId = 2;

        private const uint TrayIconId = 1000;
        private const int MaximumAttempts = 10;

        private static bool _isIconAdded;
        private static int _attempts;

        private static IntPtr TrayMenu { get; set; }

        internal static readonly Icon DefaultAwakeIcon = new(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets/Awake/awake.ico"));
        internal static readonly Icon TimedIcon = new(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets/Awake/timed.ico"));
        internal static readonly Icon ExpirableIcon = new(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets/Awake/expirable.ico"));
        internal static readonly Icon IndefiniteIcon = new(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets/Awake/indefinite.ico"));
        internal static readonly Icon DisabledIcon = new(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets/Awake/disabled.ico"));

        /// <summary>
        /// Disposes of all icon resources to prevent GDI handle leaks.
        /// </summary>
        internal static void DisposeIcons()
        {
            DefaultAwakeIcon?.Dispose();
            TimedIcon?.Dispose();
            ExpirableIcon?.Dispose();
            IndefiniteIcon?.Dispose();
            DisabledIcon?.Dispose();
        }

        internal static void ShowContextMenu()
        {
            if (TrayMenu == IntPtr.Zero)
            {
                Logger.LogError("Tried to create a context menu while the TrayMenu object is a null pointer. Normal when used in standalone mode.");
                return;
            }

            Bridge.SetForegroundWindow(MessageLoop.Window);

            // Get cursor position in screen coordinates
            Bridge.GetCursorPos(out Native.User32.Point cursorPos);

            // Set menu information
            MenuInfo menuInfo = new()
            {
                CbSize = (uint)sizeof(MenuInfo),
                FMask = Native.Constants.MIM_STYLE,
                DwStyle = Native.Constants.MNS_AUTO_DISMISS,
            };
            Bridge.SetMenuInfo(TrayMenu, menuInfo);

            // Display the context menu at the cursor position
            Bridge.TrackPopupMenuEx(
                  TrayMenu,
                  Native.Constants.TPM_LEFT_ALIGN | Native.Constants.TPM_BOTTOMALIGN | Native.Constants.TPM_LEFT_BUTTON,
                  cursorPos.X,
                  cursorPos.Y,
                  MessageLoop.Window,
                  IntPtr.Zero);
        }

        /// <summary>
        /// Shows the icon, or changes it when it is there already.
        /// </summary>
        internal static void SetShellIcon(string text, Icon icon)
        {
            NotifyIconData data = CreateIconData();
            data.UFlags = Native.Constants.NIF_ICON | Native.Constants.NIF_TIP | Native.Constants.NIF_MESSAGE;
            data.UCallbackMessage = Native.Constants.WM_USER;
            data.HIcon = icon.Handle;

            // One character less than there is room for: the text ends with a null character.
            text.AsSpan(0, Math.Min(text.Length, NotifyIconData.TipCapacity - 1)).CopyTo(new Span<char>(data.SzTip, NotifyIconData.TipCapacity));

            if (_isIconAdded)
            {
                Bridge.Shell_NotifyIconW(Native.Constants.NIM_MODIFY, data);
                return;
            }

            Bridge.KillTimer(MessageLoop.Window, TimerId);

            // An icon that cannot be added may be there already, when Explorer took too long to answer.
            _isIconAdded = Bridge.Shell_NotifyIconW(Native.Constants.NIM_ADD, data) || Bridge.Shell_NotifyIconW(Native.Constants.NIM_MODIFY, data);
            if (!_isIconAdded)
            {
                OnAddFailed();
            }
        }

        internal static void RemoveShellIcon()
        {
            Bridge.Shell_NotifyIconW(Native.Constants.NIM_DELETE, CreateIconData());
            DisposeIcons();
        }

        /// <summary>
        /// Adds the icon again after Explorer has restarted.
        /// </summary>
        internal static void OnTaskbarCreated()
        {
            Logger.LogInfo("Taskbar re-created");
            _isIconAdded = false;
            _attempts = 0;
            Manager.SetModeShellIcon();
        }

        private static NotifyIconData CreateIconData() => new()
        {
            CbSize = (uint)sizeof(NotifyIconData),
            HWnd = MessageLoop.Window,
            UId = TrayIconId,
        };

        // Explorer may still be starting: try again after 500 ms, 1 s, and then every 2 s.
        private static void OnAddFailed()
        {
            if (_attempts == MaximumAttempts)
            {
                return;
            }

            _attempts++;
            Logger.LogError($"Could not add the tray icon. Error code: {Marshal.GetLastPInvokeError()}, attempt: {_attempts}/{MaximumAttempts}");

            if (_attempts < MaximumAttempts)
            {
                Bridge.SetTimer(MessageLoop.Window, TimerId, (uint)Math.Min(250 << _attempts, 2000), 0);
            }
        }

        internal static void OnCommand(uint targetCommandValue)
        {
            switch (targetCommandValue)
            {
                case (uint)TrayCommands.TC_EXIT:
                    {
                        MessageLoop.Stop("chosen in the menu");
                        break;
                    }

                case (uint)TrayCommands.TC_DISPLAY_SETTING:
                    {
                        Manager.SetDisplay();
                        break;
                    }

                case (uint)TrayCommands.TC_ALLOW_DISPLAY_OFF_LOCKED:
                    {
                        Manager.ToggleAllowDisplayOffWhileLocked();
                        break;
                    }

                case (uint)TrayCommands.TC_MODE_INDEFINITE:
                    {
                        AwakeSettings settings = Manager.ModuleSettings!.GetSettings<AwakeSettings>(Constants.AppName) ?? new AwakeSettings();
                        Manager.SetIndefiniteKeepAwake(keepDisplayOn: settings.Properties.KeepDisplayOn);
                        break;
                    }

                case (uint)TrayCommands.TC_MODE_PASSIVE:
                    {
                        Manager.SetPassiveKeepAwake();
                        break;
                    }

                default:
                    {
                        // Custom tray time commands start at TC_TIME and increment by 1 for each entry.
                        // Check if this command falls within the custom time range.
                        if (targetCommandValue >= (uint)TrayCommands.TC_TIME)
                        {
                            AwakeSettings settings = Manager.ModuleSettings!.GetSettings<AwakeSettings>(Constants.AppName) ?? new AwakeSettings();
                            if (settings.Properties.CustomTrayTimes.Count == 0)
                            {
                                settings.Properties.CustomTrayTimes.AddRange(Manager.GetDefaultTrayOptions());
                            }

                            int index = (int)targetCommandValue - (int)TrayCommands.TC_TIME;

                            if (index >= 0 && index < settings.Properties.CustomTrayTimes.Count)
                            {
                                uint targetTime = settings.Properties.CustomTrayTimes.Values.Skip(index).First();
                                Manager.SetTimedKeepAwake(targetTime, keepDisplayOn: settings.Properties.KeepDisplayOn);
                            }
                            else
                            {
                                Logger.LogError($"Custom tray time index {index} is out of range. Available entries: {settings.Properties.CustomTrayTimes.Count}");
                            }
                        }

                        break;
                    }
            }
        }

        internal static void SetTray(AwakeSettings settings, bool startedFromPowerToys)
        {
            SetTray(
                settings.Properties.KeepDisplayOn,
                settings.Properties.AllowDisplayOffWhileLocked,
                settings.Properties.Mode,
                settings.Properties.CustomTrayTimes,
                startedFromPowerToys);
        }

        public static void SetTray(bool keepDisplayOn, bool allowDisplayOffWhileLocked, AwakeMode mode, Dictionary<string, uint> trayTimeShortcuts, bool startedFromPowerToys)
        {
            ClearExistingTrayMenu();
            CreateNewTrayMenu(startedFromPowerToys, keepDisplayOn, allowDisplayOffWhileLocked, mode);

            InsertAwakeModeMenuItems(mode);

            EnsureDefaultTrayTimeShortcuts(trayTimeShortcuts);
            CreateAwakeTimeSubMenu(trayTimeShortcuts, mode == AwakeMode.TIMED);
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

        private static void EnsureDefaultTrayTimeShortcuts(Dictionary<string, uint> trayTimeShortcuts)
        {
            if (trayTimeShortcuts.Count == 0)
            {
                trayTimeShortcuts.AddRange(Manager.GetDefaultTrayOptions());
            }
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
