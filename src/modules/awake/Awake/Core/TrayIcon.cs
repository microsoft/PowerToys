// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Runtime.InteropServices;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.Shell32;
using Awake.Core.Native.User32;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// The icon of Awake in the notification area.
/// </summary>
internal static unsafe class TrayIcon
{
    internal const uint CallbackMessage = WM_USER;
    internal const uint TimerId = 2;

    private const uint IconId = 1000;
    private const int MaximumAttempts = 10;

    private static bool _isVisible;
    private static string _image = string.Empty;
    private static nint _icon;
    private static bool _isAdded;
    private static int _attempts;

    internal static string Text { get; private set; } = Constants.FullAppName;

    internal static bool IsTooltipOpen { get; private set; }

    /// <summary>
    /// Sets whether there is an icon, which of the pictures in Assets\Awake it has, and its tooltip.
    /// </summary>
    internal static void Update(bool isVisible, string image, string text)
    {
        if ((isVisible, image, text) == (_isVisible, _image, Text))
        {
            return;
        }

        bool isSameImage = image == _image;
        (_isVisible, _image, Text) = (isVisible, image, text);

        if (isSameImage)
        {
            Show();
        }
        else
        {
            Load();
        }
    }

    /// <summary>
    /// Loads the picture in the size for the display that the taskbar is on.
    /// </summary>
    internal static void Load()
    {
        nint previous = _icon;

        int size = Bridge.GetSystemMetricsForDpi(SM_CXSMICON, GetDpi());

        _icon = LoadImage(_image, size);
        if (_icon == 0)
        {
            Logger.LogError($"Could not load the tray icon '{_image}'. Error code: {Marshal.GetLastPInvokeError()}");
        }

        Show();
        Bridge.DestroyIcon(previous);
    }

    internal static nint LoadImage(string name, int size) =>
        Bridge.LoadImageW(0, Path.Combine(AppContext.BaseDirectory, "Assets", "Awake", name + ".ico"), IMAGE_ICON, size, size, LR_LOADFROMFILE);

    internal static uint GetDpi()
    {
        nint display = Bridge.MonitorFromWindow(FindTaskbar(), MONITOR_DEFAULTTOPRIMARY);
        Bridge.GetDpiForMonitor(display, 0, out uint dpi, out _);
        return dpi;
    }

    internal static nint FindTaskbar() => Bridge.FindWindowW("Shell_TrayWnd", null);

    /// <summary>
    /// Shows the current picture and tooltip, if there is to be an icon.
    /// </summary>
    internal static void Show()
    {
        if (!_isVisible)
        {
            Remove();
            return;
        }

        if (!_isAdded)
        {
            Bridge.KillTimer(MessageLoop.Window, TimerId);

            // The name goes first: Windows lists the icon under the tooltip it was added with. An icon
            // that cannot be added may be there already, when Explorer took too long to answer.
            _isAdded = (Notify(NIM_ADD, Constants.FullAppName) || Notify(NIM_MODIFY, Constants.FullAppName)) && Notify(NIM_SETVERSION, Text);
        }

        if (_isAdded && Notify(NIM_MODIFY, Text))
        {
            _attempts = 0;
            return;
        }

        _isAdded = false;

        if (_attempts < MaximumAttempts)
        {
            // Explorer may be busy or still starting: try again after 500 ms, 1 s, 2 s and so on.
            _attempts++;
            Logger.LogError($"Could not show the tray icon. Error code: {Marshal.GetLastPInvokeError()}, attempt: {_attempts}/{MaximumAttempts}");
            Bridge.SetTimer(MessageLoop.Window, TimerId, 250u << _attempts, 0);
        }
    }

    internal static void Remove()
    {
        Bridge.KillTimer(MessageLoop.Window, TimerId);

        // It would outlive the icon.
        ShowNotification(string.Empty, string.Empty);
        Notify(NIM_DELETE, Text);
        _isAdded = false;
    }

    internal static void ReturnFocus() => Notify(NIM_SETFOCUS, Text);

    /// <summary>
    /// Shows a notification from the icon. Windows has signs for it, such as NIIF_WARNING. Without a text, takes
    /// the last one back.
    /// </summary>
    internal static bool ShowNotification(string title, string text, uint sign = 0) => Notify(NIM_MODIFY, Text, title, text, sign);

    /// <summary>
    /// Adds the icon again after Explorer has restarted.
    /// </summary>
    internal static void OnTaskbarCreated()
    {
        Logger.LogInfo("Taskbar re-created");
        _isAdded = false;
        _attempts = 0;
        IsTooltipOpen = false;
        Load();
    }

    /// <summary>
    /// Does what a left-click on the icon does, also for the keyboard shortcut.
    /// </summary>
    internal static void Select(Point? click = null)
    {
        // Without an icon, nothing would show that Awake is on now.
        if (_isVisible && Manager.Settings.ToggleOnLeftClick)
        {
            Manager.Toggle();
        }
        else
        {
            Flyout.Toggle(click);
        }
    }

    internal static void OnNotification(nuint wParam, nint lParam)
    {
        Point point = new() { X = (short)wParam, Y = (short)(wParam >> 16) };

        switch ((uint)lParam & 0xFFFF)
        {
            case WM_LBUTTONDOWN:
                Flyout.OnIconPressed();
                break;

            case NIN_SELECT:
                Select(point);
                break;

            case NIN_KEYSELECT:
                // Windows 10 sends it twice for the Enter key.
                Flyout.Open(point);
                break;

            case WM_RBUTTONDOWN:
            case WM_CONTEXTMENU:
                TrayMenu.Show(point.X, point.Y);
                break;

            case NIN_BALLOONUSERCLICK:
                Manager.OnNotificationSelected();
                break;

            case WM_MOUSEMOVE when Manager.IsOn:
                // The tooltip says how much time is left.
                Manager.Tick();
                break;

            case NIN_POPUPOPEN:
                IsTooltipOpen = true;
                Manager.Tick();
                break;

            case NIN_POPUPCLOSE:
                IsTooltipOpen = false;
                break;
        }
    }

    private static bool Notify(uint message, string tooltip, string? title = null, string? text = null, uint sign = 0)
    {
        NotifyIconData data = new()
        {
            CbSize = (uint)sizeof(NotifyIconData),
            HWnd = MessageLoop.Window,
            UId = IconId,
            UFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP | (text == null ? 0 : NIF_INFO),
            UCallbackMessage = CallbackMessage,
            HIcon = _icon,
            UVersion = NOTIFYICON_VERSION_4,
            DwInfoFlags = sign,
        };

        Copy(tooltip, data.SzTip, NotifyIconData.TipCapacity);
        Copy(title, data.SzInfoTitle, NotifyIconData.InfoTitleCapacity);
        Copy(text, data.SzInfo, NotifyIconData.InfoCapacity);

        return Bridge.Shell_NotifyIconW(message, data);

        // One character less than there is room for: the text ends with a null character.
        static void Copy(string? text, char* field, int capacity) =>
            text.AsSpan(0, Math.Min(text?.Length ?? 0, capacity - 1)).CopyTo(new Span<char>(field, capacity));
    }
}
