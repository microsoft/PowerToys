// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Awake.Core
{
    /// <summary>
    /// Owns the Awake notification-area icon. A hidden Win32 window (no XAML) receives the
    /// Shell_NotifyIcon callbacks, so the tray icon costs nothing until the flyout is first opened.
    /// Left-click, right-click and keyboard activation (Enter/Space, Shift+F10) all toggle the flyout,
    /// as does the activation shortcut, which is registered on the same window.
    /// Must be created and used on the UI thread.
    /// </summary>
    internal sealed unsafe partial class TrayIconService : IDisposable
    {
        private const uint MyNotifyId = 1000;
        private const uint WmTrayIcon = PInvoke.WM_USER + 1;

        // With NOTIFYICON_VERSION_4 the shell reports the event in LOWORD(lParam): NIN_SELECT for a
        // left click, NIN_KEYSELECT for Enter/Space and WM_CONTEXTMENU for a right click/Shift+F10.
        private const uint NinSelect = PInvoke.WM_USER;
        private const uint NinKeySelect = PInvoke.WM_USER + 1;
        private const uint WmContextMenu = 0x007B;
        private const uint NotifyIconVersion4 = 4;

        private const uint WmHotkey = 0x0312;
        private const int ActivationHotkeyId = 1;

        // RegisterHotKey modifiers. MOD_NOREPEAT keeps a held shortcut from toggling repeatedly.
        private const uint ModAlt = 0x0001;
        private const uint ModControl = 0x0002;
        private const uint ModShift = 0x0004;
        private const uint ModWin = 0x0008;
        private const uint ModNoRepeat = 0x4000;

        private const int VkLButton = 0x01;
        private const int VkRButton = 0x02;

        // NOTIFYICONDATAW.szTip holds 128 characters including the terminating NUL.
        private const int MaxTooltipLength = 127;

        // Enter on a focused tray icon can deliver NIN_KEYSELECT twice; ignore repeats this close together.
        private const long ActivationDebounceMs = 250;

        private const string WindowClassName = "PowerToys.Awake.TrayIconWindow";

        private static TrayIconService? _instance;

        private readonly Action _toggleWindow;
        private readonly uint _wmTaskbarRestart;
        private readonly nint _hInstance;
        private nint _hwnd;
        private bool _iconAdded;
        private string _currentTooltip = string.Empty;
        private nint _currentIconHandle;
        private long _lastActivationTicks;
        private (uint Modifiers, uint Key)? _registeredHotkey;
        private volatile bool _disposed;

        public static readonly Icon DefaultIcon = new(Path.Combine(AppContext.BaseDirectory, "Assets", "Awake", "Awake.ico"));
        public static readonly Icon TimedIcon = new(Path.Combine(AppContext.BaseDirectory, "Assets", "Awake", "timed.ico"));
        public static readonly Icon ExpirableIcon = new(Path.Combine(AppContext.BaseDirectory, "Assets", "Awake", "expirable.ico"));
        public static readonly Icon IndefiniteIcon = new(Path.Combine(AppContext.BaseDirectory, "Assets", "Awake", "indefinite.ico"));
        public static readonly Icon DisabledIcon = new(Path.Combine(AppContext.BaseDirectory, "Assets", "Awake", "disabled.ico"));

        public TrayIconService(Action toggleWindow)
        {
            _toggleWindow = toggleWindow ?? throw new ArgumentNullException(nameof(toggleWindow));
            _wmTaskbarRestart = RegisterWindowMessageNative("TaskbarCreated");
            _hInstance = GetModuleHandleNative(null);
            _instance = this;
            _hwnd = CreateHiddenWindow();
        }

        public void SetupTrayIcon(string tooltip, Icon icon)
        {
            _currentTooltip = tooltip;
            _currentIconHandle = icon.Handle;

            if (!AddIcon())
            {
                // The shell can refuse NIM_ADD while Explorer is starting; TaskbarCreated retries it.
                Logger.LogWarning("[Awake] Shell_NotifyIcon(NIM_ADD) failed; will retry when the taskbar is created");
            }
        }

        public void UpdateIcon(Icon icon, string tooltip)
        {
            if (_disposed)
            {
                return;
            }

            _currentIconHandle = icon.Handle;
            _currentTooltip = tooltip;

            if (!_iconAdded)
            {
                AddIcon();
                return;
            }

            var data = CreateIconData();
            Shell_NotifyIconNative((uint)NOTIFY_ICON_MESSAGE.NIM_MODIFY, &data);
        }

        /// <summary>
        /// Registers <paramref name="shortcut"/> as the system-wide shortcut that toggles the flyout,
        /// replacing the previous one; an empty or invalid shortcut just removes it. Registering it
        /// here rather than through the runner lets the flyout take focus when the shortcut is pressed.
        /// </summary>
        public void SetActivationShortcut(HotkeySettings? shortcut)
        {
            if (_disposed || _hwnd == 0)
            {
                return;
            }

            (uint Modifiers, uint Key)? requested = shortcut is not null && shortcut.IsValid()
                ? (ModNoRepeat | (shortcut.Win ? ModWin : 0) | (shortcut.Ctrl ? ModControl : 0) | (shortcut.Alt ? ModAlt : 0) | (shortcut.Shift ? ModShift : 0), (uint)shortcut.Code)
                : null;

            // Settings are re-read on every write to the file; keep an unchanged registration.
            if (requested == _registeredHotkey)
            {
                return;
            }

            UnregisterActivationShortcut();

            if (requested is not { } hotkey)
            {
                return;
            }

            if (RegisterHotKeyNative(_hwnd, ActivationHotkeyId, hotkey.Modifiers, hotkey.Key))
            {
                _registeredHotkey = hotkey;
                Logger.LogInfo($"[Awake] Registered the activation shortcut {shortcut}");
            }
            else
            {
                // Typically another app already owns this shortcut; try again on the next settings change.
                Logger.LogWarning($"[Awake] Could not register the activation shortcut {shortcut}: {Marshal.GetLastPInvokeError()}");
            }
        }

        /// <summary>
        /// Returns true while a mouse button is held down over the tray icon, i.e. the icon is being
        /// clicked. Lets the flyout tell a click on the icon (which should close it) apart from any
        /// other way of losing activation, such as Alt+Tab with the pointer resting on the icon.
        /// </summary>
        public bool IsIconBeingClicked()
        {
            // A fast click or a touchpad/touch tap can be over by the time the flyout hears it lost
            // activation, so also accept the taskbar (or the icon overflow) having become foreground.
            bool buttonDown = (GetAsyncKeyStateNative(VkLButton) & 0x8000) != 0 || (GetAsyncKeyStateNative(VkRButton) & 0x8000) != 0;
            if ((!buttonDown && !IsTaskbarForeground()) || !GetCursorPosNative(out var cursor) || GetIconBounds() is not { } bounds)
            {
                return false;
            }

            return bounds.Contains(cursor.X, cursor.Y);
        }

        /// <summary>
        /// Returns where the icon is on screen, in physical pixels, or null when the shell can't say
        /// (for example while the icon has not been added yet).
        /// </summary>
        public Rectangle? GetIconBounds()
        {
            if (!_iconAdded || _hwnd == 0)
            {
                return null;
            }

            var identifier = new NotifyIconIdentifier
            {
                CbSize = (uint)sizeof(NotifyIconIdentifier),
                HWnd = _hwnd,
                UId = MyNotifyId,
            };

            if (Shell_NotifyIconGetRectNative(&identifier, out var rect) != 0 || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            {
                return null;
            }

            return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        }

        /// <summary>
        /// Removes the icon from the notification area. Unlike <see cref="Dispose"/> this may be
        /// called from any thread (e.g. on exit when the UI thread does not respond in time).
        /// </summary>
        public void RemoveIcon()
        {
            _disposed = true;
            if (_hwnd == 0)
            {
                return;
            }

            var data = new NOTIFYICONDATAW
            {
                cbSize = (uint)sizeof(NOTIFYICONDATAW),
                hWnd = new HWND(_hwnd),
                uID = MyNotifyId,
            };
            Shell_NotifyIconNative((uint)NOTIFY_ICON_MESSAGE.NIM_DELETE, &data);
            _iconAdded = false;
        }

        /// <summary>
        /// Removes the icon and destroys the hidden window. Must run on the UI thread that created it.
        /// </summary>
        public void Dispose()
        {
            RemoveIcon();
            UnregisterActivationShortcut();

            if (_hwnd != 0)
            {
                DestroyWindowNative(_hwnd);
                _hwnd = 0;
            }

            fixed (char* className = WindowClassName)
            {
                UnregisterClassNative(className, _hInstance);
            }

            if (ReferenceEquals(_instance, this))
            {
                _instance = null;
            }
        }

        private void UnregisterActivationShortcut()
        {
            if (_registeredHotkey is null || _hwnd == 0)
            {
                return;
            }

            UnregisterHotKeyNative(_hwnd, ActivationHotkeyId);
            _registeredHotkey = null;
        }

        private nint CreateHiddenWindow()
        {
            fixed (char* className = WindowClassName)
            {
                var windowClass = new WndClassExW
                {
                    CbSize = (uint)sizeof(WndClassExW),
                    LpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&WindowProc,
                    HInstance = _hInstance,
                    LpszClassName = (nint)className,
                };

                // A second registration (e.g. after a restart within the same process) fails harmlessly.
                RegisterClassExNative(&windowClass);

                // A hidden top-level window rather than HWND_MESSAGE: only top-level windows receive
                // the TaskbarCreated broadcast used to restore the icon after Explorer restarts.
                nint hwnd = CreateWindowExNative(0, className, className, 0, 0, 0, 0, 0, 0, 0, _hInstance, 0);
                if (hwnd == 0)
                {
                    Logger.LogError($"[Awake] Failed to create the tray icon window: {Marshal.GetLastPInvokeError()}");
                }

                return hwnd;
            }
        }

        private NOTIFYICONDATAW CreateIconData()
        {
            var data = new NOTIFYICONDATAW
            {
                cbSize = (uint)sizeof(NOTIFYICONDATAW),
                hWnd = new HWND(_hwnd),
                uID = MyNotifyId,

                // NIF_SHOWTIP keeps the standard tooltip, which NOTIFYICON_VERSION_4 otherwise suppresses.
                uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP | NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP,
                uCallbackMessage = WmTrayIcon,
                hIcon = new HICON(_currentIconHandle),
                szTip = TruncateTooltip(_currentTooltip),
            };
            data.Anonymous.uVersion = NotifyIconVersion4;
            return data;
        }

        private bool AddIcon()
        {
            if (_disposed || _hwnd == 0 || _currentIconHandle == 0)
            {
                return false;
            }

            var data = CreateIconData();
            _iconAdded = Shell_NotifyIconNative((uint)NOTIFY_ICON_MESSAGE.NIM_ADD, &data);
            if (_iconAdded)
            {
                Shell_NotifyIconNative((uint)NOTIFY_ICON_MESSAGE.NIM_SETVERSION, &data);
            }

            return _iconAdded;
        }

        private static string TruncateTooltip(string? tooltip)
        {
            tooltip ??= string.Empty;
            return tooltip.Length <= MaxTooltipLength ? tooltip : string.Concat(tooltip.AsSpan(0, MaxTooltipLength - 1), "\u2026");
        }

        private static bool IsTaskbarForeground()
        {
            nint foreground = GetForegroundWindowNative();
            if (foreground == 0)
            {
                return false;
            }

            char* className = stackalloc char[64];
            int length = GetClassNameNative(foreground, className, 64);
            var name = new ReadOnlySpan<char>(className, Math.Max(0, length));
            return name.SequenceEqual("Shell_TrayWnd") || name.SequenceEqual("Shell_SecondaryTrayWnd")
                || name.SequenceEqual("NotifyIconOverflowWindow") || name.SequenceEqual("TopLevelWindowForOverflowXamlIsland");
        }

        private bool HandleMessage(uint msg, nuint wParam, nint lParam)
        {
            if (msg == Native.Constants.WM_POWERBROADCAST)
            {
                // After resume or an AC/battery change, re-assert the keep-awake request.
                int powerEvent = (int)wParam;
                if (powerEvent is Native.Constants.PBT_APMRESUMEAUTOMATIC or Native.Constants.PBT_APMRESUMESUSPEND or Native.Constants.PBT_APMPOWERSTATUSCHANGE)
                {
                    Manager.ReapplyAwakeState();
                }

                // Let DefWindowProc return TRUE for the broadcast.
                return false;
            }

            if (msg == _wmTaskbarRestart)
            {
                Logger.LogInfo("[Awake] TaskbarCreated received; re-adding tray icon");
                _iconAdded = false;
                AddIcon();
                return true;
            }

            if (msg == WmHotkey)
            {
                if ((int)wParam == ActivationHotkeyId)
                {
                    _toggleWindow();
                }

                return true;
            }

            if (msg != WmTrayIcon)
            {
                return false;
            }

            uint trayEvent = (uint)(lParam & 0xFFFF);
            if (trayEvent is NinSelect or NinKeySelect or WmContextMenu)
            {
                long now = Environment.TickCount64;
                if (now - _lastActivationTicks >= ActivationDebounceMs)
                {
                    _lastActivationTicks = now;
                    _toggleWindow();
                }
            }

            return true;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static nint WindowProc(nint hwnd, uint msg, nuint wParam, nint lParam)
        {
            try
            {
                if (_instance is not null && _instance._hwnd == hwnd && _instance.HandleMessage(msg, wParam, lParam))
                {
                    return 0;
                }
            }
            catch (Exception ex)
            {
                // Exceptions must not cross the native window procedure boundary.
                Logger.LogError($"[Awake] Tray icon message {msg} failed: {ex}");
            }

            return DefWindowProcNative(hwnd, msg, wParam, lParam);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WndClassExW
        {
            public uint CbSize;
            public uint Style;
            public nint LpfnWndProc;
            public int CbClsExtra;
            public int CbWndExtra;
            public nint HInstance;
            public nint HIcon;
            public nint HCursor;
            public nint HbrBackground;
            public nint LpszMenuName;
            public nint LpszClassName;
            public nint HIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NotifyIconIdentifier
        {
            public uint CbSize;
            public nint HWnd;
            public uint UId;
            public Guid GuidItem;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial uint RegisterWindowMessageNative(string lpString);

        [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial nint GetModuleHandleNative(string? lpModuleName);

        [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW")]
        private static partial ushort RegisterClassExNative(WndClassExW* lpwcx);

        [LibraryImport("user32.dll", EntryPoint = "UnregisterClassW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool UnregisterClassNative(char* lpClassName, nint hInstance);

        [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true)]
        private static partial nint CreateWindowExNative(uint dwExStyle, char* lpClassName, char* lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

        [LibraryImport("user32.dll", EntryPoint = "DestroyWindow")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool DestroyWindowNative(nint hWnd);

        [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
        private static partial nint DefWindowProcNative(nint hWnd, uint msg, nuint wParam, nint lParam);

        [LibraryImport("user32.dll", EntryPoint = "GetForegroundWindow")]
        private static partial nint GetForegroundWindowNative();

        [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
        private static partial int GetClassNameNative(nint hWnd, char* lpClassName, int nMaxCount);

        [LibraryImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
        private static partial short GetAsyncKeyStateNative(int vKey);

        [LibraryImport("user32.dll", EntryPoint = "RegisterHotKey", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool RegisterHotKeyNative(nint hWnd, int id, uint fsModifiers, uint vk);

        [LibraryImport("user32.dll", EntryPoint = "UnregisterHotKey")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool UnregisterHotKeyNative(nint hWnd, int id);

        [LibraryImport("user32.dll", EntryPoint = "GetCursorPos")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetCursorPosNative(out NativePoint lpPoint);

        [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool Shell_NotifyIconNative(uint dwMessage, NOTIFYICONDATAW* lpData);

        [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconGetRect")]
        private static partial int Shell_NotifyIconGetRectNative(NotifyIconIdentifier* identifier, out NativeRect iconLocation);
    }
}
