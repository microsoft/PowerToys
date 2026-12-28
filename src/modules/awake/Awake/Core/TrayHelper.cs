// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Settings;
using Awake.Properties;

namespace Awake.Core
{
    /// <summary>
    /// Helper class used to manage the system tray.
    /// </summary>
    /// <remarks>
    /// <para>Because Awake is a console application, there is no built-in way to embed UI
    /// components so we have to heavily rely on the native Windows API.</para>
    /// <para>The hidden window created here is where everything Awake reacts to arrives: the tray
    /// icon, its menu, timers, power and session events, and the messages that tell that the
    /// PowerToys runner, the process Awake is bound to or the settings file want attention. One
    /// thread, the main thread, takes them one at a time.</para>
    /// </remarks>
    internal static unsafe class TrayHelper
    {
        /// <summary>Posted when the PowerToys runner signals Awake to exit.</summary>
        internal const uint ExitSignalMessage = Native.Constants.WM_APP + 1;

        /// <summary>Posted when the process Awake is bound to has ended.</summary>
        internal const uint BoundProcessExitedMessage = Native.Constants.WM_APP + 2;

        /// <summary>Posted when something changed in the settings folder.</summary>
        internal const uint SettingsChangedMessage = Native.Constants.WM_APP + 3;

        /// <summary>Posted by Awake to itself for each step of the work it does once it is up.</summary>
        internal const uint DeferredStartupMessage = Native.Constants.WM_APP + 4;

        /// <summary>Posted when the console window is closed or Ctrl+C is pressed in it.</summary>
        internal const uint ConsoleControlMessage = Native.Constants.WM_APP + 5;

        internal const int DefaultTrayTimeCount = 3;

        private const uint FirstApplicationMessage = ExitSignalMessage;
        private const uint LastApplicationMessage = ConsoleControlMessage;

        private const uint TrayIconId = 1000;
        private const uint TrayCallbackMessage = Native.Constants.WM_USER;

        // The functions of uxtheme.dll through which an application says that its menus may be
        // dark, and has them follow when Windows changes between light and dark. They have no
        // names, only these numbers.
        private const int RefreshImmersiveColorPolicyStateOrdinal = 104;
        private const int SetPreferredAppModeOrdinal = 135;
        private const int FlushMenuThemesOrdinal = 136;
        private const int AllowDarkAppMode = 1;

        // What a WM_SETTINGCHANGE message names when the colors of Windows changed.
        private const string ColorSettingName = "ImmersiveColorSet";

        // The name tray commands are logged under, as it always has been.
        private const string TrayCommandCallerName = "WndProc";

        // A popup window that is never shown: no caption, no frame, nothing to draw.
        private const uint WindowStyle = 0x80000000;

        // Showing the icon can fail while Explorer is starting or restarting. It is tried again
        // after 500 ms, then 1000 ms, then every 2000 ms.
        private const int MaximumAddAttempts = 10;
        private const int AddRetryBaseMilliseconds = 500;
        private const int AddRetryMaximumMilliseconds = 2000;

        // The flyout of the hidden icons slides into place when it opens, for a quarter of a
        // second, and Explorer reports its icons where they are on the way. Two answers this
        // far apart that say the same are where the icon stays.
        private const long IconSettleMilliseconds = 100;

        private static nint _window;
        private static uint _taskbarCreatedMessage;

        // What the messages Awake posts to itself carry, for the window to know them by.
        private static nint _messageKey;

        // What the icon is to show, whether the shell was asked for it and whether it has it, and
        // whether showing it is put off because Awake is still working out what to show.
        private static string? _text;
        private static TrayIcon _icon;
        private static bool _iconAnnounced;
        private static bool _iconAdded;
        private static bool _iconHeld = true;
        private static int _addAttempts;

        // The icons loaded so far, the scaling of the display they were loaded for, and the icons
        // that could not be loaded, a bit for each.
        private static nint[]? _icons;
        private static uint _iconDpi;
        private static uint _iconsUnavailable;

        private static bool _menuOpen;

        // The menu and the settings it shows. It is kept for as long as it shows them as they
        // are: see EnsureMenu.
        private static nint _menu;
        private static AwakeSettingsModel? _menuSettings;
        private static int _menuMode;
        private static bool _menuKeepDisplayOn;
        private static bool _menuAllowDisplayOff;

        // Whether what only the first menu of a process waits for has been done ahead of it.
        private static bool _firstMenuPrepared;

        // Where Explorer last said the icon is while it is among the hidden icons, when it was
        // asked, and whether the answer has held.
        private static Rect _hiddenIconArea;
        private static long _iconSoughtAt;
        private static bool _hiddenIconSteady;

        // Whether the menu has been told that it may be dark, whether the colors of Windows have
        // changed since it was last shown, and the functions that make it follow.
        private static bool _menuThemeSet;
        private static bool _menuThemeStale;
        private static delegate* unmanaged<void> _refreshColorPolicy;
        private static delegate* unmanaged<void> _flushMenuThemes;
        private static bool _sessionTracked;

        /// <summary>
        /// Creates the hidden window that receives Awake's messages.
        /// </summary>
        internal static bool CreateWindow()
        {
            // Nobody types anything into Awake. Saying so before the first window exists keeps
            // Windows from setting up text input for it: a library less to load, and a quicker
            // window.
            _ = Bridge.ImmDisableIME(Native.Constants.IME_DISABLE_FOR_PROCESS);

            nint instance = Bridge.GetModuleHandleW(null);

            // Something no other program comes up with: the time, to the tick, and this process.
            long now;
            Bridge.GetSystemTimePreciseAsFileTime(&now);
            _messageKey = (nint)(now ^ ((long)Bridge.GetCurrentProcessId() << 32)) | 1;

            fixed (char* className = Constants.TrayWindowId, title = Constants.FullAppName, taskbarCreated = "TaskbarCreated")
            {
                _taskbarCreatedMessage = Bridge.RegisterWindowMessageW(taskbarCreated);

                WndClassEx windowClass = default;
                windowClass.CbSize = (uint)sizeof(WndClassEx);
                windowClass.LpfnWndProc = &WindowProcedure;
                windowClass.HInstance = instance;
                windowClass.LpszClassName = className;

                Bridge.RegisterClassExW(&windowClass);

                _window = Bridge.CreateWindowExW(0, className, title, WindowStyle, 0, 0, 0, 0, 0, 0, instance, null);

                if (_window == 0)
                {
                    int error = Marshal.GetLastSystemError();
                    Logger.LogError("Failed to properly initialize the tray. Failed to create the window. Error code: " + error);
                    return false;
                }
            }

            Logger.LogInfo("Created HWND for the window: " + _window);

            NativeWait.Initialize(_window, _messageKey);
            return true;
        }

        /// <summary>
        /// Posts one of Awake's own messages to its window. May be called from any thread.
        /// </summary>
        /// <returns>false when there is no window, or the message could not be posted.</returns>
        internal static bool PostToSelf(uint message, nuint wParam = 0)
        {
            nint window = _window;
            return window != 0 && Bridge.PostMessageW(window, message, wParam, _messageKey) != 0;
        }

        internal static void RunMessageLoop()
        {
            Msg message;
            while (Bridge.GetMessageW(&message, 0, 0, 0) > 0)
            {
                Bridge.DispatchMessageW(&message);
            }

            Logger.LogInfo("Message loop terminated.");
        }

        /// <summary>
        /// Sets a timer of the message window; setting a timer that is already set starts it
        /// anew. The timers go on until they are stopped.
        /// </summary>
        /// <param name="timer">The timer.</param>
        /// <param name="milliseconds">How long from now, and from then on how often.</param>
        /// <param name="tolerance">How many milliseconds late the system may be in order to do
        /// several things in one go, or zero for the usual precision of a timer.</param>
        internal static void SetTimer(TimerId timer, uint milliseconds, uint tolerance)
        {
            if (_window != 0)
            {
                Bridge.SetCoalescableTimer(_window, (nuint)timer, milliseconds, null, tolerance);
            }
        }

        internal static void KillTimer(TimerId timer)
        {
            if (_window != 0)
            {
                _ = Bridge.KillTimer(_window, (nuint)timer);
            }
        }

        /// <summary>
        /// Sets what the tray icon shows.
        /// </summary>
        internal static void SetShellIcon(string text, TrayIcon icon, bool forceAdd = false)
        {
            _text = text;
            _icon = icon;

            if (_iconHeld || _window == 0)
            {
                return;
            }

            if (forceAdd)
            {
                // Explorer started anew and knows nothing of the icon it had.
                _iconAdded = false;
                _addAttempts = 0;
            }

            UpdateShellIcon();
        }

        /// <summary>
        /// Shows the tray icon. Until this is called the icon is only described, so that it
        /// appears once, with its final picture and text.
        /// </summary>
        internal static void ShowShellIcon()
        {
            _iconHeld = false;
            _text ??= Constants.FullAppName;
            UpdateShellIcon();
        }

        /// <summary>
        /// Asks to be told when the session is locked and unlocked.
        /// </summary>
        internal static bool TrackSession()
        {
            if (_window == 0)
            {
                return false;
            }

            if (!_sessionTracked)
            {
                _sessionTracked = Bridge.WTSRegisterSessionNotification(_window, Native.Constants.NOTIFY_FOR_THIS_SESSION) != 0;
            }

            return _sessionTracked;
        }

        /// <summary>
        /// Removes the tray icon and closes the window.
        /// </summary>
        internal static void Close()
        {
            nint window = _window;
            if (window == 0)
            {
                return;
            }

            if (_iconAnnounced)
            {
                // Also when the shell never said that it has the icon: an answer that did not
                // come in time is not a no.
                NotifyIconData data = default;
                data.CbSize = (uint)sizeof(NotifyIconData);
                data.HWnd = window;
                data.UId = TrayIconId;
                _ = Bridge.Shell_NotifyIconW(Native.Constants.NIM_DELETE, &data);
                _iconAnnounced = false;
                _iconAdded = false;
            }

            if (_sessionTracked)
            {
                _ = Bridge.WTSUnRegisterSessionNotification(window);
                _sessionTracked = false;
            }

            // From here on timers and icon updates have nowhere to go.
            _window = 0;
            _ = Bridge.DestroyWindow(window);
        }

        internal static uint GetDefaultTrayTime(int index)
        {
            return index switch
            {
                0 => 1800,
                1 => 3600,
                _ => 7200,
            };
        }

        [UnmanagedCallersOnly]
        private static nint WindowProcedure(nint hWnd, uint message, nuint wParam, nint lParam)
        {
            nint result;

            try
            {
                result = WndProc(hWnd, message, wParam, lParam);
            }
            catch (Exception e)
            {
                Logger.LogError("Error in tray thread execution: " + e);
                result = 0;
            }

            // Once Awake is up, what a message caused to be logged is written when the message
            // has been dealt with.
            Logger.FlushUnlessHeld();

            return result;
        }

        private static nint WndProc(nint hWnd, uint message, nuint wParam, nint lParam)
        {
            switch (message)
            {
                case TrayCallbackMessage:
                    OnTrayNotification(hWnd, wParam, lParam);
                    return 0;

                case Native.Constants.WM_TIMER:
                    OnTimer((TimerId)(uint)wParam);
                    return 0;

                case Native.Constants.WM_COMMAND:
                    OnCommand((uint)wParam & 0xFFFF);
                    return 0;

                case Native.Constants.WM_POWERBROADCAST:
                    int eventType = (int)wParam;
                    if (eventType == Native.Constants.PBT_APMRESUMEAUTOMATIC ||
                        eventType == Native.Constants.PBT_APMRESUMESUSPEND ||
                        eventType == Native.Constants.PBT_APMPOWERSTATUSCHANGE)
                    {
                        Manager.ReapplyAwakeState();
                    }

                    break;

                case Native.Constants.WM_WTSSESSION_CHANGE:
                    Manager.OnSessionChange((int)wParam);
                    return 0;

                case Native.Constants.WM_TIMECHANGE:
                    Manager.OnTimeChanged();
                    break;

                case Native.Constants.WM_DISPLAYCHANGE:
                    // The resolution or the scaling of a display changed, or the displays were
                    // arranged differently.
                    _hiddenIconSteady = false;
                    RefreshIconSize();
                    break;

                case Native.Constants.WM_SETTINGCHANGE:
                    // Whatever changed, the icon may no longer be where it was.
                    _hiddenIconSteady = false;

                    if ((uint)wParam == Native.Constants.SPI_SETWORKAREA)
                    {
                        // The taskbar changed its size or went to another display.
                        RefreshIconSize();
                    }
                    else if (_flushMenuThemes != null && lParam != 0 &&
                             MemoryMarshal.CreateReadOnlySpanFromNullTerminated((char*)lParam).SequenceEqual(ColorSettingName))
                    {
                        // Windows went from light to dark or back. The menu follows the next
                        // time it is shown.
                        _menuThemeStale = true;
                    }

                    break;

                case Native.Constants.WM_SYSCOMMAND:
                    if (((uint)wParam & 0xFFF0) == Native.Constants.SC_CLOSE)
                    {
                        // Alt+F4 while the window still has the focus the tray menu gave it. That
                        // is not a request to quit Awake.
                        return 0;
                    }

                    break;

                case Native.Constants.WM_CLOSE:
                    // Something asks Awake to close, the polite way.
                    Program.Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_MESSAGE)), Environment.ExitCode);
                    return 0;

                case Native.Constants.WM_ENDSESSION:
                    if (wParam != 0)
                    {
                        if (((ulong)lParam & Native.Constants.ENDSESSION_CLOSEAPP) == 0)
                        {
                            // The user signs out, or Windows shuts down. Explorer and the session
                            // go as well and take the icon and the session notifications with
                            // them; asking for either to be taken back would only make everybody
                            // wait for an Explorer that is busy leaving. When it is just Awake
                            // that is asked to close, for an update, both are taken back as always.
                            _iconAnnounced = false;
                            _sessionTracked = false;
                        }

                        // Leave in good order while there is time: what is in the log gets written.
                        Program.Exit(Strings.Get(nameof(Resources.AWAKE_EXIT_MESSAGE)), Environment.ExitCode);
                    }

                    break;

                case Native.Constants.WM_DESTROY:
                    if (hWnd == _window)
                    {
                        // Not Awake's doing. Without the window there is nothing left to do.
                        _window = 0;
                        Bridge.PostQuitMessage(0);
                    }

                    break;

                default:
                    if (message >= FirstApplicationMessage && message <= LastApplicationMessage)
                    {
                        // Awake's messages to itself carry its key. A message with one of these
                        // numbers and without the key comes from a program that sends its own
                        // messages to every window there is, and means nothing here.
                        if (lParam == _messageKey)
                        {
                            Program.OnApplicationMessage(message, wParam);
                        }

                        return 0;
                    }

                    if (message == _taskbarCreatedMessage && message != 0)
                    {
                        Logger.LogInfo("Taskbar re-created");

                        _hiddenIconSteady = false;

                        // The new taskbar may be on a display with another scaling.
                        if (GetTrayDpi() != _iconDpi)
                        {
                            DiscardIcons();
                        }

                        Manager.SetModeShellIcon(forceAdd: true);
                    }

                    break;
            }

            return Bridge.DefWindowProcW(hWnd, message, wParam, lParam);
        }

        private static void OnTimer(TimerId timer)
        {
            switch (timer)
            {
                case TimerId.Expiry:
                case TimerId.Tooltip:
                    Manager.OnTimer(timer);
                    break;

                case TimerId.SettingsRetry:
                case TimerId.SettingsSave:
                case TimerId.SettingsWatch:
                    SettingsController.OnTimer(timer);
                    break;

                case TimerId.TrayIcon:
                    KillTimer(timer);
                    if (!_iconAdded)
                    {
                        UpdateShellIcon();
                    }

                    break;

                case TimerId.LogCleanup:
                    Program.OnLogCleanupTimer();
                    break;

                default:
                    KillTimer(timer);
                    break;
            }
        }

        // The shell tells what happens to the icon. With version 4 of that interface, which Awake
        // asks for, the low word of lParam is what happened and the high word is the icon; wParam
        // holds where on the screen. A message that only carries what happened, the older form,
        // is understood as well.
        private static void OnTrayNotification(nint hWnd, nuint wParam, nint lParam)
        {
            // Either form names the icon. A message that does not is not the shell's.
            if ((((ulong)lParam >> 16) & 0xFFFF) != TrayIconId && (ulong)wParam != TrayIconId)
            {
                return;
            }

            switch ((uint)lParam & 0xFFFF)
            {
                case Native.Constants.WM_MOUSEMOVE:
                    Manager.OnTrayHover();
                    PrepareForClick(hWnd, wParam, lParam);
                    break;

                case Native.Constants.NIN_POPUPOPEN:
                    Manager.OnTooltipVisibilityChanged(true);
                    break;

                case Native.Constants.NIN_POPUPCLOSE:
                    Manager.OnTooltipVisibilityChanged(false);
                    break;

                case Native.Constants.WM_LBUTTONDOWN:
                case Native.Constants.WM_RBUTTONDOWN:
                case Native.Constants.NIN_KEYSELECT:
                case Native.Constants.WM_CONTEXTMENU:
                    // Show the context menu associated with the tray icon: at a click with either
                    // mouse button, and at Enter, the space bar, the menu key or Shift+F10 while
                    // the icon has the focus. The taskbar of Windows 11 reports those keys as
                    // clicks; older ones report them as what they are.
                    ShowContextMenu(hWnd, wParam, lParam);
                    break;
            }
        }

        // A command chosen in the tray menu. Awake reads the settings again when a command comes
        // in, and they may no longer be what the menu showed when it opened. A click means what
        // the menu said: the entry that showed a setting as on turns it off, and an interval
        // lasts as long as its entry said.
        private static void OnMenuCommand(uint command)
        {
            switch ((TrayCommands)command)
            {
                case TrayCommands.TC_DISPLAY_SETTING:
                    SettingsController.ToggleDisplay(_menuKeepDisplayOn, TrayCommandCallerName);
                    break;

                case TrayCommands.TC_ALLOW_DISPLAY_OFF_LOCKED:
                    SettingsController.ToggleAllowDisplayOffWhileLocked(_menuAllowDisplayOff, TrayCommandCallerName);
                    break;

                default:
                    if (command < (uint)TrayCommands.TC_TIME || !Manager.IsUsingPowerToysConfig)
                    {
                        OnCommand(command);
                        break;
                    }

                    // The intervals are numbered from TC_TIME on, in the order of the menu.
                    AwakeSettingsModel? shown = _menuSettings;
                    int trayTimeCount = shown?.TrayTimeCount ?? 0;
                    uint index = command - (uint)TrayCommands.TC_TIME;

                    if (trayTimeCount == 0 && index < DefaultTrayTimeCount)
                    {
                        SettingsController.SetTimed(GetDefaultTrayTime((int)index), TrayCommandCallerName);
                    }
                    else if (index < (uint)trayTimeCount)
                    {
                        SettingsController.SetTimed(shown!.TrayTimeSeconds[index], TrayCommandCallerName);
                    }

                    break;
            }
        }

        // A command that reaches the window as a message, from the menu or from another program.
        private static void OnCommand(uint command)
        {
            switch ((TrayCommands)command)
            {
                case TrayCommands.TC_EXIT:
                    Manager.CompleteExit(Environment.ExitCode);
                    break;

                case TrayCommands.TC_DISPLAY_SETTING:
                    SettingsController.ToggleDisplay(null, TrayCommandCallerName);
                    break;

                case TrayCommands.TC_ALLOW_DISPLAY_OFF_LOCKED:
                    SettingsController.ToggleAllowDisplayOffWhileLocked(null, TrayCommandCallerName);
                    break;

                case TrayCommands.TC_MODE_INDEFINITE:
                    if (Manager.IsUsingPowerToysConfig)
                    {
                        SettingsController.SetIndefinite(TrayCommandCallerName);
                    }

                    break;

                case TrayCommands.TC_MODE_PASSIVE:
                    if (Manager.IsUsingPowerToysConfig)
                    {
                        SettingsController.SetPassive(TrayCommandCallerName);
                    }
                    else
                    {
                        Manager.SetPassiveKeepAwake(TrayCommandCallerName);
                    }

                    break;

                default:
                    // Custom tray time commands start at TC_TIME and increment by 1 for each entry.
                    // Check if this command falls within the custom time range.
                    if (command >= (uint)TrayCommands.TC_TIME && Manager.IsUsingPowerToysConfig)
                    {
                        SettingsController.SetTimedByIndex((int)(command - (uint)TrayCommands.TC_TIME), TrayCommandCallerName);
                    }

                    break;
            }
        }

        private static void ShowContextMenu(nint hWnd, nuint wParam, nint lParam)
        {
            if (_menuOpen)
            {
                // The shell reports a click in more than one way.
                return;
            }

            // Taken before anything else is done: the second report of a click can arrive while
            // the first is still being acted on, and it must find the menu spoken for.
            _menuOpen = true;

            uint command;
            try
            {
                command = TrackContextMenu(hWnd, wParam, lParam);
            }
            finally
            {
                _menuOpen = false;
            }

            if (command != 0)
            {
                OnMenuCommand(command);
            }
        }

        // Shows the menu and returns the command that was chosen in it, or zero.
        private static uint TrackContextMenu(nint hWnd, nuint wParam, nint lParam)
        {
            if (!Manager.IsUsingPowerToysConfig || !SettingsController.EnsureCurrent())
            {
                Logger.LogError("Tried to create a context menu while the TrayMenu object is a null pointer. Normal when used in standalone mode.");
                return 0;
            }

            // Whatever follows up to the menu was done when the pointer came to the icon, as
            // far as it can be done ahead: see PrepareForClick. What remains is to see that it
            // still holds.
            nint menu = EnsureMenu(SettingsController.Current!);
            if (menu == 0)
            {
                return 0;
            }

            UpdateMenuTheme();

            Point position = GetPosition(wParam, lParam);

            // The menu opens next to the icon it belongs to, not on top of it.
            TrackPopupMenuParameters parameters = default;
            parameters.CbSize = (uint)sizeof(TrackPopupMenuParameters);

            bool iconLocated = LocateIcon(hWnd, position, &parameters.Exclude);

            // Menus open to the right of where they are asked for, or to the left for people who
            // have chosen that. Either mouse button picks an entry.
            uint flags = Native.Constants.TPM_BOTTOMALIGN | Native.Constants.TPM_VERTICAL | Native.Constants.TPM_RIGHTBUTTON | Native.Constants.TPM_RETURNCMD;
            flags |= Bridge.GetSystemMetrics(Native.Constants.SM_MENUDROPALIGNMENT) != 0 ? Native.Constants.TPM_RIGHTALIGN : Native.Constants.TPM_LEFTALIGN;

            // A menu only goes away at a click elsewhere when its window is the foreground window.
            _ = Bridge.SetForegroundWindow(hWnd);

            // The menu is open for as long as its user likes.
            Logger.FlushUnlessHeld();

            // Display the context menu. This returns when the menu has closed, with the command
            // that was chosen or zero.
            uint command = (uint)Bridge.TrackPopupMenuEx(menu, flags, position.X, position.Y, hWnd, iconLocated ? &parameters : null);

            // A key that closed the menu is still down, as far as this thread has heard.
            bool closedWithKeyboard = IsKeyDown();

            // Lets the menu go away for good when it was dismissed by a click elsewhere.
            _ = Bridge.PostMessageW(hWnd, Native.Constants.WM_NULL, 0, 0);

            // Somebody who works with the keyboard goes on where they were, on the icon in the
            // notification area: whoever closed the menu with a key, be it Escape or Enter on
            // one of the entries. Awake's window, which nobody can see, would keep the keyboard
            // otherwise. Nothing is done for the mouse, where it would only keep a taskbar that
            // hides itself from doing so, and nothing when a click elsewhere closed the menu:
            // that made another window the one that is worked in.
            if (closedWithKeyboard && Bridge.GetForegroundWindow() == hWnd)
            {
                NotifyIconData data = default;
                data.CbSize = (uint)sizeof(NotifyIconData);
                data.HWnd = hWnd;
                data.UId = TrayIconId;
                _ = Bridge.Shell_NotifyIconW(Native.Constants.NIM_SETFOCUS, &data);
            }

            return command;
        }

        // Where the click was, or where the icon is when the keyboard was used. A message in the
        // older form does not say; the pointer then stands for it.
        private static Point GetPosition(nuint wParam, nint lParam)
        {
            Point position;
            if ((((ulong)lParam >> 16) & 0xFFFF) == TrayIconId)
            {
                position.X = (short)((ulong)wParam & 0xFFFF);
                position.Y = (short)(((ulong)wParam >> 16) & 0xFFFF);
            }
            else
            {
                _ = Bridge.GetCursorPos(&position);
            }

            return position;
        }

        // The pointer is on the icon, so a click may follow. What the menu would have to wait
        // for when the click comes is done now, while nobody waits for anything: the menu is put
        // together, it is told whether to be dark, and the icon is found. The first time, what
        // only the first menu of a process waits for is done as well.
        private static void PrepareForClick(nint hWnd, nuint wParam, nint lParam)
        {
            if (_menuOpen || !Manager.IsUsingPowerToysConfig || !SettingsController.EnsureCurrent())
            {
                // The menu is there already, or there is none to show.
                return;
            }

            nint menu = EnsureMenu(SettingsController.Current!);
            UpdateMenuTheme();

            if (!_firstMenuPrepared && menu != 0)
            {
                _firstMenuPrepared = true;
                RehearseMenuText(menu);
            }

            // Where the icon is. Nothing is asked while the answer holds, and nothing more than
            // once in a while.
            Point position = GetPosition(wParam, lParam);

            if ((_hiddenIconSteady && Contains(_hiddenIconArea, position)) ||
                Environment.TickCount64 - _iconSoughtAt < IconSettleMilliseconds)
            {
                return;
            }

            Rect area;
            _ = LocateIcon(hWnd, position, &area);
        }

        // Returns the menu for these settings. A click finds it ready: it was put together when
        // the pointer came to the icon, or for an earlier click, and what it shows has not
        // changed since. Of what it shows, the mode and the two settings below it change while
        // Awake runs, and are compared. The intervals are those of the settings as they were
        // read, which stay as they are; a file that is read again gives other settings.
        private static nint EnsureMenu(AwakeSettingsModel settings)
        {
            if (_menu != 0 &&
                ReferenceEquals(_menuSettings, settings) &&
                _menuMode == settings.Mode &&
                _menuKeepDisplayOn == settings.KeepDisplayOn &&
                _menuAllowDisplayOff == settings.AllowDisplayOffWhileLocked)
            {
                return _menu;
            }

            if (_menu != 0)
            {
                _ = Bridge.DestroyMenu(_menu);
            }

            // What the menu shows is also what its entries act on: see OnMenuCommand. Nothing
            // here changes while a menu is open.
            _menu = CreateTrayMenu(settings, Program.StartedFromPowerToys);
            _menuSettings = settings;
            _menuMode = settings.Mode;
            _menuKeepDisplayOn = settings.KeepDisplayOn;
            _menuAllowDisplayOff = settings.AllowDisplayOffWhileLocked;

            return _menu;
        }

        // The first menu of a process takes longer than the ones after it: six milliseconds
        // more, where a menu takes eight, on the machine this was measured on. They go into the
        // first text the process draws, for which Windows loads what it shapes text with and
        // sets up the font. Drawing the entries of the menu once, in the font of the menus and
        // where nobody sees them, has that done before the click.
        private static void RehearseMenuText(nint menu)
        {
            const int Width = 512;
            const int Height = 64;
            const int MaximumLength = 128;

            NonClientMetrics metrics = default;
            metrics.CbSize = (uint)sizeof(NonClientMetrics);

            // The font of the menus on the display with the notification area, where the menu opens.
            nint font = Bridge.SystemParametersInfoForDpi(Native.Constants.SPI_GETNONCLIENTMETRICS, metrics.CbSize, &metrics, 0, GetTrayDpi()) != 0
                ? Bridge.CreateFontIndirectW(&metrics.LfMenuFont)
                : 0;

            nint screen = Bridge.GetDC(0);
            nint canvas = Bridge.CreateCompatibleDC(screen);
            nint bitmap = Bridge.CreateCompatibleBitmap(screen, Width, Height);
            _ = Bridge.ReleaseDC(0, screen);

            if (font != 0 && canvas != 0 && bitmap != 0)
            {
                nint bitmapBefore = Bridge.SelectObject(canvas, bitmap);
                nint fontBefore = Bridge.SelectObject(canvas, font);

                char* text = stackalloc char[MaximumLength];
                int count = Bridge.GetMenuItemCount(menu);

                for (int i = 0; i < count; i++)
                {
                    int length = Bridge.GetMenuStringW(menu, (uint)i, text, MaximumLength, Native.Constants.MF_BYPOSITION);
                    if (length > 0)
                    {
                        Rect area = default;
                        area.Right = Width;
                        area.Bottom = Height;
                        _ = Bridge.DrawTextW(canvas, text, length, &area, Native.Constants.DT_SINGLELINE);
                    }
                }

                _ = Bridge.SelectObject(canvas, fontBefore);
                _ = Bridge.SelectObject(canvas, bitmapBefore);
            }

            if (font != 0)
            {
                _ = Bridge.DeleteObject(font);
            }

            if (bitmap != 0)
            {
                _ = Bridge.DeleteObject(bitmap);
            }

            if (canvas != 0)
            {
                _ = Bridge.DeleteDC(canvas);
            }
        }

        // Tells what the menu is to stay clear of: the taskbar for an icon on the taskbar, the
        // icon for one among the hidden icons.
        private static bool LocateIcon(nint hWnd, Point position, Rect* area)
        {
            long now = Environment.TickCount64;

            // Where the taskbar is costs nothing to find out.
            if (IsOnTaskbar(position, area))
            {
                _iconSoughtAt = now;
                return true;
            }

            // An icon among the hidden ones sits in a window of Explorer's, and where it sits
            // there only Explorer knows. Asking takes the better part of a millisecond. So the
            // answer is kept, and it is good for as long as the icon is clicked where the answer
            // says it is.
            if (_hiddenIconSteady && Contains(_hiddenIconArea, position))
            {
                *area = _hiddenIconArea;
                return true;
            }

            NotifyIconIdentifier identifier = default;
            identifier.CbSize = (uint)sizeof(NotifyIconIdentifier);
            identifier.HWnd = hWnd;
            identifier.UId = TrayIconId;

            bool located = Bridge.Shell_NotifyIconGetRect(&identifier, area) == 0;

            // An answer counts as the place where the icon stays once a later answer says the
            // same: see IconSettleMilliseconds.
            _hiddenIconSteady = located &&
                                Contains(*area, position) &&
                                now - _iconSoughtAt >= IconSettleMilliseconds &&
                                area->Left == _hiddenIconArea.Left && area->Top == _hiddenIconArea.Top &&
                                area->Right == _hiddenIconArea.Right && area->Bottom == _hiddenIconArea.Bottom;

            _hiddenIconArea = located ? *area : default;
            _iconSoughtAt = now;

            return located;
        }

        private static bool Contains(in Rect area, Point place)
        {
            return place.X >= area.Left && place.X < area.Right &&
                   place.Y >= area.Top && place.Y < area.Bottom;
        }

        // Tells whether a place on the screen is on the taskbar, and where the taskbar is.
        private static bool IsOnTaskbar(Point place, Rect* taskbarArea)
        {
            nint taskbar = FindTaskbar();

            return taskbar != 0 &&
                   Bridge.GetWindowRect(taskbar, taskbarArea) != 0 &&
                   Contains(*taskbarArea, place);
        }

        // The taskbar that has the notification area.
        private static nint FindTaskbar()
        {
            fixed (char* className = "Shell_TrayWnd")
            {
                return Bridge.FindWindowW(className, null);
            }
        }

        // Whether a key of the keyboard is down, going by the input this thread has taken so far.
        private static bool IsKeyDown()
        {
            const int KeyCount = 256;
            byte* keys = stackalloc byte[KeyCount];

            if (Bridge.GetKeyboardState(keys) != 0)
            {
                for (int key = Native.Constants.VK_BACK; key < KeyCount; key++)
                {
                    if ((keys[key] & 0x80) != 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // Lets the menu be dark when Windows is. A menu is light unless its application has said
        // that it can be dark as well, which Awake does the first time it shows its menu. When
        // Windows has changed between light and dark since the menu was last shown, Awake has
        // it look again, and drop what it remembers about the look of menus.
        private static void UpdateMenuTheme()
        {
            if (!_menuThemeSet)
            {
                _menuThemeSet = true;

                nint theme;
                fixed (char* name = "uxtheme.dll")
                {
                    theme = Bridge.LoadLibraryExW(name, 0, Native.Constants.LOAD_LIBRARY_SEARCH_SYSTEM32);
                }

                if (theme != 0)
                {
                    delegate* unmanaged<void> refreshColorPolicy = (delegate* unmanaged<void>)Bridge.GetProcAddress(theme, (byte*)RefreshImmersiveColorPolicyStateOrdinal);
                    delegate* unmanaged<int, int> setPreferredAppMode = (delegate* unmanaged<int, int>)Bridge.GetProcAddress(theme, (byte*)SetPreferredAppModeOrdinal);
                    delegate* unmanaged<void> flushMenuThemes = (delegate* unmanaged<void>)Bridge.GetProcAddress(theme, (byte*)FlushMenuThemesOrdinal);

                    if (refreshColorPolicy != null && setPreferredAppMode != null && flushMenuThemes != null)
                    {
                        _ = setPreferredAppMode(AllowDarkAppMode);
                        flushMenuThemes();

                        _refreshColorPolicy = refreshColorPolicy;
                        _flushMenuThemes = flushMenuThemes;
                    }
                }
            }
            else if (_menuThemeStale)
            {
                _menuThemeStale = false;

                _refreshColorPolicy();
                _flushMenuThemes();
            }
        }

        // Puts the tray menu together. That happens when the pointer comes to the icon, or at
        // the latest when the menu is asked for: Awake spends nothing on a menu nobody goes near.
        private static nint CreateTrayMenu(AwakeSettingsModel settings, bool startedFromPowerToys)
        {
            nint menu = Bridge.CreatePopupMenu();
            if (menu == 0)
            {
                return 0;
            }

            // The menu closes by itself some time after the pointer has left it.
            MenuInfo menuInfo = default;
            menuInfo.CbSize = (uint)sizeof(MenuInfo);
            menuInfo.FMask = Native.Constants.MIM_STYLE;
            menuInfo.DwStyle = Native.Constants.MNS_AUTO_DISMISS;
            _ = Bridge.SetMenuInfo(menu, &menuInfo);

            AwakeMode mode = (AwakeMode)settings.Mode;

            nint intervals = Bridge.CreatePopupMenu();
            if (settings.TrayTimeCount == 0)
            {
                AppendMenuItem(intervals, (uint)TrayCommands.TC_TIME, string.Format(CultureInfo.InvariantCulture, Strings.Get(nameof(Resources.AWAKE_MINUTES)), 30));
                AppendMenuItem(intervals, (uint)TrayCommands.TC_TIME + 1, string.Format(CultureInfo.InvariantCulture, Strings.Get(nameof(Resources.AWAKE_HOUR)), 1));
                AppendMenuItem(intervals, (uint)TrayCommands.TC_TIME + 2, string.Format(CultureInfo.InvariantCulture, Strings.Get(nameof(Resources.AWAKE_HOURS)), 2));
            }
            else
            {
                for (int i = 0; i < settings.TrayTimeCount; i++)
                {
                    AppendMenuItem(intervals, (uint)TrayCommands.TC_TIME + (uint)i, settings.TrayTimeNames[i]);
                }
            }

            // Awake is in one mode at a time. The one it is in is marked the way one choice out
            // of several is marked; the two settings below the line are each on or off.
            AppendMenuItem(menu, 0, Strings.Get(nameof(Resources.AWAKE_KEEP_ON_INTERVAL)), Native.Constants.MFT_RADIOCHECK, mode == AwakeMode.TIMED, submenu: intervals);
            AppendMenuItem(menu, (uint)TrayCommands.TC_MODE_EXPIRABLE, Strings.Get(nameof(Resources.AWAKE_KEEP_UNTIL_EXPIRATION)), Native.Constants.MFT_RADIOCHECK, mode == AwakeMode.EXPIRABLE, disabled: true);
            AppendMenuItem(menu, (uint)TrayCommands.TC_MODE_INDEFINITE, Strings.Get(nameof(Resources.AWAKE_KEEP_INDEFINITELY)), Native.Constants.MFT_RADIOCHECK, mode == AwakeMode.INDEFINITE);
            AppendMenuItem(menu, (uint)TrayCommands.TC_MODE_PASSIVE, Strings.Get(nameof(Resources.AWAKE_OFF)), Native.Constants.MFT_RADIOCHECK, mode == AwakeMode.PASSIVE);

            AppendMenuSeparator(menu);

            AppendMenuItem(menu, (uint)TrayCommands.TC_DISPLAY_SETTING, Strings.Get(nameof(Resources.AWAKE_KEEP_SCREEN_ON)), isChecked: settings.KeepDisplayOn, disabled: mode == AwakeMode.PASSIVE);
            AppendMenuItem(menu, (uint)TrayCommands.TC_ALLOW_DISPLAY_OFF_LOCKED, Strings.Get(nameof(Resources.AWAKE_ALLOW_DISPLAY_OFF_LOCKED)), isChecked: settings.AllowDisplayOffWhileLocked, disabled: mode == AwakeMode.PASSIVE || !settings.KeepDisplayOn);

            if (!startedFromPowerToys)
            {
                AppendMenuSeparator(menu);
                AppendMenuItem(menu, (uint)TrayCommands.TC_EXIT, Strings.Get(nameof(Resources.AWAKE_EXIT)));
            }

            return menu;
        }

        private static void AppendMenuItem(nint menu, uint command, string text, uint type = Native.Constants.MFT_STRING, bool isChecked = false, bool disabled = false, nint submenu = 0)
        {
            MenuItemInfo item = default;
            item.CbSize = (uint)sizeof(MenuItemInfo);
            item.FMask = Native.Constants.MIIM_FTYPE | Native.Constants.MIIM_STATE | Native.Constants.MIIM_ID | Native.Constants.MIIM_STRING;
            item.FType = type;
            item.FState = (isChecked ? Native.Constants.MFS_CHECKED : 0) | (disabled ? Native.Constants.MFS_DISABLED : 0);
            item.WID = command;

            if (submenu != 0)
            {
                item.FMask |= Native.Constants.MIIM_SUBMENU;
                item.HSubMenu = submenu;
            }

            fixed (char* textChars = text)
            {
                item.DwTypeData = textChars;
                _ = Bridge.InsertMenuItemW(menu, uint.MaxValue, 1, &item);
            }
        }

        private static void AppendMenuSeparator(nint menu)
        {
            MenuItemInfo item = default;
            item.CbSize = (uint)sizeof(MenuItemInfo);
            item.FMask = Native.Constants.MIIM_FTYPE;
            item.FType = Native.Constants.MFT_SEPARATOR;

            _ = Bridge.InsertMenuItemW(menu, uint.MaxValue, 1, &item);
        }

        // Tells the shell about the icon: adds it when the shell does not have it, changes it
        // when it does.
        private static void UpdateShellIcon()
        {
            nint window = _window;
            if (window == 0)
            {
                return;
            }

            nint icon = GetIcon(_icon);

            NotifyIconData data = default;
            data.CbSize = (uint)sizeof(NotifyIconData);
            data.HWnd = window;
            data.UId = TrayIconId;
            data.UFlags = Native.Constants.NIF_ICON | Native.Constants.NIF_TIP | Native.Constants.NIF_MESSAGE | Native.Constants.NIF_SHOWTIP;
            data.UCallbackMessage = TrayCallbackMessage;
            data.HIcon = icon;

            string text = _text ?? Constants.FullAppName;
            SetTip(&data, text);

            // The shell is another program, and it can keep Awake waiting.
            Logger.FlushUnlessHeld();

            if (_iconAdded && Bridge.Shell_NotifyIconW(Native.Constants.NIM_MODIFY, &data) != 0)
            {
                return;
            }

            // Not there yet, or no longer: Explorer may have started anew without Awake hearing
            // of it yet.
            //
            // The text an icon is added with is the name Windows knows the icon by from then on:
            // the taskbar settings list the icon under it, and a screen reader says it before the
            // tooltip. So the icon is added under the name of Awake and gets its tooltip, which
            // tells the mode of the moment, right after.
            bool named = text != Constants.FullAppName;
            if (named)
            {
                SetTip(&data, Constants.FullAppName);
            }

            _iconAnnounced = true;

            bool added = Bridge.Shell_NotifyIconW(Native.Constants.NIM_ADD, &data) != 0;
            int errorCode = added ? 0 : Marshal.GetLastSystemError();

            if (named)
            {
                SetTip(&data, text);
            }

            if (!added && !_iconAdded)
            {
                // An earlier attempt may have got through after all although it was reported
                // as failed. In that case the icon is there and can be changed.
                added = Bridge.Shell_NotifyIconW(Native.Constants.NIM_MODIFY, &data) != 0;
                named = false;
            }

            if (added)
            {
                // Ask for the current notification interface: where a click happened, keyboard
                // use, and word of the tooltip opening and closing.
                data.UVersion = Native.Constants.NOTIFYICON_VERSION_4;
                _ = Bridge.Shell_NotifyIconW(Native.Constants.NIM_SETVERSION, &data);

                if (named)
                {
                    data.UFlags = Native.Constants.NIF_TIP | Native.Constants.NIF_SHOWTIP;
                    _ = Bridge.Shell_NotifyIconW(Native.Constants.NIM_MODIFY, &data);
                }

                if (_addAttempts > 0)
                {
                    Logger.LogInfo("Successfully set shell icon on attempt " + (_addAttempts + 1) + ". Action: Add");
                }

                _iconAdded = true;
                _addAttempts = 0;
                KillTimer(TimerId.TrayIcon);
                return;
            }

            _iconAdded = false;
            _addAttempts++;

            Logger.LogInfo("Could not set the shell icon. Action: Add, error code: " + errorCode + ", attempt: " + _addAttempts + "/" + MaximumAddAttempts + ". HIcon handle is " + icon + " and HWnd is " + window + ".");

            if (_addAttempts >= MaximumAddAttempts)
            {
                // Give up for now. The icon is added when Explorer announces its taskbar, or
                // the next time there is something new to show.
                Logger.LogError("Failed to change tray icon after " + MaximumAddAttempts + " attempts. Action: Add and error code: " + errorCode + ".");
                _addAttempts = 0;
                KillTimer(TimerId.TrayIcon);
                return;
            }

            int delay = Math.Min(AddRetryBaseMilliseconds * (1 << (_addAttempts - 1)), AddRetryMaximumMilliseconds);
            SetTimer(TimerId.TrayIcon, (uint)delay, Native.Constants.TIMERV_DEFAULT_COALESCING);
        }

        private static void SetTip(NotifyIconData* data, string text)
        {
            int length = Math.Min(text.Length, NotifyIconData.TipCapacity - 1);
            for (int i = 0; i < length; i++)
            {
                data->SzTip[i] = text[i];
            }

            data->SzTip[length] = '\0';
        }

        // Icons are loaded when they are first shown, at the size the notification area uses,
        // and kept: Awake normally shows one or two of the five.
        private static nint GetIcon(TrayIcon icon)
        {
            nint[] icons = _icons ??= new nint[(int)TrayIcon.Count];

            nint handle = icons[(int)icon];
            if (handle != 0 || (_iconsUnavailable & (1u << (int)icon)) != 0)
            {
                return handle;
            }

            if (_iconDpi == 0)
            {
                _iconDpi = GetTrayDpi();
            }

            int width = Bridge.GetSystemMetricsForDpi(Native.Constants.SM_CXSMICON, _iconDpi);
            int height = Bridge.GetSystemMetricsForDpi(Native.Constants.SM_CYSMICON, _iconDpi);

            string fileName = icon switch
            {
                TrayIcon.Disabled => "disabled.ico",
                TrayIcon.Indefinite => "indefinite.ico",
                TrayIcon.Timed => "timed.ico",
                TrayIcon.Expirable => "expirable.ico",
                _ => "awake.ico",
            };

            int error = 0;
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", "Awake", fileName);
            fixed (char* pathChars = path)
            {
                if (IsTrayIconPictureSize(width) && width == height)
                {
                    // The file holds a picture of this very size, which is taken as it is.
                    handle = Bridge.LoadImageW(0, pathChars, Native.Constants.IMAGE_ICON, width, height, Native.Constants.LR_LOADFROMFILE);
                    if (handle == 0)
                    {
                        error = Marshal.GetLastSystemError();
                    }
                }
                else
                {
                    // At a scaling such as 125 % there is no picture of the right size. The next
                    // larger one made smaller looks better than a smaller one made larger. Making
                    // it smaller is the business of the common controls library, which is only
                    // loaded when this is needed.
                    error = LoadScaledIcon(pathChars, width, height, &handle);
                }
            }

            if (handle == 0)
            {
                Logger.LogError("Could not load the tray icon " + path + ". Error code: " + error);

                // The icon of the application itself, which is part of the executable.
                handle = Bridge.LoadImageW(Bridge.GetModuleHandleW(null), (char*)Native.Constants.IDI_APPLICATION, Native.Constants.IMAGE_ICON, width, height, 0);

                if (handle == 0)
                {
                    // Said once. Awake looks again when the icons are needed in another size.
                    _iconsUnavailable |= 1u << (int)icon;
                }
            }

            icons[(int)icon] = handle;
            return handle;
        }

        /// <summary>
        /// Returns whether the icon files of the tray hold a picture that is this many pixels
        /// wide and high. A unit test compares this with the files.
        /// </summary>
        internal static bool IsTrayIconPictureSize(int size)
        {
            return size is 16 or 24 or 32 or 48;
        }

        private static int LoadScaledIcon(char* path, int width, int height, nint* handle)
        {
            try
            {
                int result = Bridge.LoadIconWithScaleDown(0, path, width, height, handle);
                if (result >= 0 && *handle != 0)
                {
                    return 0;
                }

                *handle = 0;
                return result;
            }
            catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
            {
                // Not the version of the library that can do this. The picture closest in size,
                // stretched or squeezed, is better than none.
                *handle = Bridge.LoadImageW(0, path, Native.Constants.IMAGE_ICON, width, height, Native.Constants.LR_LOADFROMFILE);
                return *handle != 0 ? 0 : Marshal.GetLastSystemError();
            }
        }

        // The scaling of the display the notification area is on, in dots per inch. That is the
        // display with the taskbar; without a taskbar, the main display. The display is asked
        // and not the taskbar, which takes a moment to follow when the scaling changes.
        private static uint GetTrayDpi()
        {
            uint horizontal = 0;
            uint vertical = 0;
            nint monitor = Bridge.MonitorFromWindow(FindTaskbar(), Native.Constants.MONITOR_DEFAULTTOPRIMARY);

            return Bridge.GetDpiForMonitor(monitor, Native.Constants.MDT_EFFECTIVE_DPI, &horizontal, &vertical) >= 0 && horizontal != 0
                ? horizontal
                : Native.Constants.USER_DEFAULT_SCREEN_DPI;
        }

        // Shows the icon in its new size when the display with the notification area has changed
        // its scaling. The icon Explorer has is of the old size, and Explorer would stretch or
        // squeeze that one.
        private static void RefreshIconSize()
        {
            if (_iconDpi == 0 || GetTrayDpi() == _iconDpi)
            {
                return;
            }

            DiscardIcons();

            if (!_iconHeld)
            {
                UpdateShellIcon();
            }
        }

        // Forgets the icons loaded so far. They are loaded again, at the size that is right
        // by then, when they are next shown.
        private static void DiscardIcons()
        {
            _iconDpi = 0;
            _iconsUnavailable = 0;

            nint[]? icons = _icons;
            if (icons == null)
            {
                return;
            }

            for (int i = 0; i < icons.Length; i++)
            {
                if (icons[i] != 0)
                {
                    _ = Bridge.DestroyIcon(icons[i]);
                    icons[i] = 0;
                }
            }
        }
    }
}
