// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.Comctl32;
using Awake.Core.Native.User32;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// The window at the tray icon: how things stand, and the choices of the tray menu within a click or two.
/// </summary>
internal static unsafe class Flyout
{
    private const string ClassName = "Awake.Flyout";

    // Between the flyout and the taskbar.
    private const int Distance = 12;

    private static readonly List<nint> Controls = [];

    private static nint _window;
    private static Style _style = null!;
    private static int _height;
    private static Page _page;
    private static FlyoutItem[] _items = [];

    // The tooltip of all controls.
    private static nint _tooltip;

    // The light in the header: how far it goes to both sides, and how strong it is. Now, and before and after it moves.
    private static Vector2 _light;
    private static Vector2 _lightBefore;
    private static Vector2 _lightAfter;
    private static long _moved;

    // The window that had the focus before the shortcut opened the flyout. It gets the focus back.
    private static nint _previous;

    // The row of the first page that led to another one. It gets the focus back.
    private static uint _row;

    private static TimeWheel[] _wheels = [];
    private static TimeSpan _time;
    private static string _typed = string.Empty;
    private static int _typedInto = -1;
    private static int _scrolled;
    private static int _hotRow;

    // What the wheels were used for last.
    private static TimeSpan _duration = TimeSpan.FromHours(1);
    private static TimeSpan? _timeOfDay;

    private static List<RunningApp> _apps = [];
    private static int _firstApp;
    private static Point _click;
    private static long _changed;
    private static long _closed;
    private static bool _wasOpen;

    private enum Page
    {
        Main,
        Duration,
        TimeOfDay,
        Apps,
        EndAction,
    }

    internal static bool IsOpen => _window != 0;

    /// <summary>
    /// Notes whether the click is to close the flyout. That may have lost the focus and closed by now: Windows 11
    /// reports the press only when the button is released.
    /// </summary>
    internal static void OnIconPressed() => _wasOpen = IsOpen || Environment.TickCount64 - _closed < Bridge.GetDoubleClickTime();

    /// <summary>
    /// Opens or closes the flyout: for a click on the tray icon, or without one for the keyboard shortcut.
    /// </summary>
    internal static void Toggle(Point? click)
    {
        if (IsOpen)
        {
            Leave();
        }
        else if (click == null || !_wasOpen)
        {
            Open(click);
        }

        _wasOpen = false;
    }

    /// <summary>
    /// Lets Windows handle the keyboard the way it does in dialogs.
    /// </summary>
    internal static bool HandleInput(in Msg message)
    {
        // The second half of a double-click, or a key that is still held down, is not meant for what has come up since.
        bool isLeftover = message.Message switch
        {
            WM_LBUTTONDOWN or WM_LBUTTONDBLCLK => IsAgainAt(message.Pt) && Environment.TickCount64 - _changed < Bridge.GetDoubleClickTime(),
            WM_KEYDOWN => message.WParam is VK_RETURN or VK_ESCAPE or VK_SPACE && ((message.LParam >> 16) & KF_REPEAT) != 0,
            _ => false,
        };

        return IsOpen && (isLeftover || TurnWheel(message) || Bridge.IsDialogMessageW(_window, message));

        static bool IsAgainAt(Point click)
        {
            Point last = _click;
            _click = click;
            return Math.Abs(click.X - last.X) + Math.Abs(click.Y - last.Y) < 8;
        }
    }

    /// <summary>
    /// Handles a message for the window. Returns null for what Windows is to handle.
    /// </summary>
    internal static nint? HandleMessage(uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_NCCALCSIZE:
                // Only a window with a title bar gets a backdrop. This one covers it.
                return 0;

            case WM_ERASEBKGND:
                // The buttons ask for what is behind them, but then draw that themselves.
                if (Bridge.WindowFromDC((nint)wParam) == _window)
                {
                    _ = Bridge.GetClipBox((nint)wParam, out Rect area);
                    using Canvas canvas = new((nint)wParam, area, _style);
                    DrawBackground(canvas, default);
                }

                return 1;

            case WM_DRAWITEM:
                DrawItem* text = (DrawItem*)lParam;
                DrawControl(text->HwndItem, text->HDC, text->RcItem, 0);
                return 1;

            // The tooltip asks as well, but draws itself.
            case WM_NOTIFY when ((NmHdr*)lParam)->Code == NM_CUSTOMDRAW && ((NmHdr*)lParam)->HwndFrom != _tooltip:
                NmCustomDraw* button = (NmCustomDraw*)lParam;
                DrawControl(button->Hdr.HwndFrom, button->Hdc, button->Rc, button->UItemState);
                return CDRF_SKIPDEFAULT;

            case WM_TIMER:
                MoveLight();
                return 0;

            case WM_COMMAND when lParam != 0:
                // The button is still busy with the click, and may be gone after it.
                Bridge.PostMessageW(_window, WM_COMMAND, _items[Controls.IndexOf(lParam)].Command, 0);
                return 0;

            case WM_COMMAND:
                OnCommand((uint)wParam & 0xFFFF);
                return 0;

            case WM_ACTIVATE when ((uint)wParam & 0xFFFF) == WA_INACTIVE:
            case WM_DPICHANGED:
                Bridge.PostMessageW(_window, WM_CLOSE, 0, 0);
                break;

            case WM_CLOSE:
                Close();
                return 0;
        }

        return null;
    }

    /// <summary>
    /// Shows how things stand now.
    /// </summary>
    internal static void Refresh()
    {
        FlyoutItem[] previous = _items;
        _items = [.. GetItems()];
        MoveLight();

        if (!_items.Select(item => item.Command).SequenceEqual(previous.Select(item => item.Command)))
        {
            _changed = Environment.TickCount64;
        }

        if (!_items.Select(item => item.Area).SequenceEqual(previous.Select(item => item.Area)))
        {
            Controls.ForEach(control => Bridge.DestroyWindow(control));
            Controls.Clear();
            Bridge.DestroyWindow(_tooltip);
            _tooltip = CreateTooltip();
            Controls.AddRange(_items.Select(CreateControl));
            Bridge.RedrawWindow(_window, 0, 0, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN);

            if (Bridge.IsWindowVisible(_window))
            {
                SetFocus();
            }

            return;
        }

        for (int i = 0; i < _items.Length; i++)
        {
            FlyoutItem item = _items[i];

            if (item != previous[i])
            {
                // Otherwise, every change would draw it.
                Bridge.SendMessageW(Controls[i], WM_SETREDRAW, 0, 0);
                Bridge.SetWindowTextW(Controls[i], GetName(item));
                Bridge.EnableWindow(Controls[i], item.IsEnabled);
                Bridge.SendMessageW(Controls[i], WM_SETREDRAW, 1, 0);

                // Screen readers only hear of this while the button can be seen.
                SetChecked(Controls[i], item);
                SetHint(TTM_UPDATETIPTEXTW, Controls[i], item);

                // A warning has all of the footer in its color.
                Bridge.RedrawWindow(item.Look == FlyoutLook.Warning ? _window : Controls[i], 0, 0, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN);
            }
        }

        if (Bridge.GetFocus() == 0)
        {
            // It was on something that can no longer be used.
            SetFocus();
        }
    }

    internal static void Open(Point? click)
    {
        if (IsOpen)
        {
            return;
        }

        MessageLoop.RegisterClass(ClassName);

        _page = Page.Main;
        _row = 0;
        _items = [];
        _light = _lightBefore = _lightAfter = GetLight();

        _previous = click == null ? Bridge.GetForegroundWindow() : 0;

        // The second half of a double-click on the icon may end up in the flyout.
        _click = click ?? default;

        // A small screen makes everything smaller instead of cutting it off.
        float limit = (float)Bridge.GetSystemMetrics(SM_CYFULLSCREEN) / (FlyoutPages.GetHeight() + Distance);
        _style = new Style(Math.Min(TrayIcon.GetDpi() / 96f * Style.TextScale, limit));

        _height = FlyoutPages.GetHeight(_style);

        Rect place = FindPlace(click, _style.ToPixels(FlyoutPages.Width), _style.ToPixels(_height), _style.ToPixels(Distance));

        // A composited window shows all of its controls at once, not one after the other.
        _window = Bridge.CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_COMPOSITED, ClassName, Constants.FullAppName, WS_POPUP | WS_CAPTION | WS_CLIPCHILDREN, place.Left, place.Top, place.Width, place.Height, MessageLoop.Window, 0, NativeLibrary.GetMainProgramHandle(), 0);

        _style.ApplyTo(_window);

        // Nobody sees it before everything is drawn.
        Bridge.DwmSetWindowAttribute(_window, DWMWA_CLOAK, 1, sizeof(int));
        Refresh();
        Bridge.ShowWindow(_window, SW_SHOWNA);
        Bridge.SetForegroundWindow(_window);
        SetFocus();

        // Shows where the focus is to those who use the keyboard.
        Bridge.SendMessageW(_window, WM_CHANGEUISTATE, UIS_INITIALIZE, 0);
        Bridge.RedrawWindow(_window, 0, 0, RDW_ALLCHILDREN | RDW_UPDATENOW);
        Bridge.DwmSetWindowAttribute(_window, DWMWA_CLOAK, 0, sizeof(int));

        // The time that is left now changes every second.
        Manager.Tick();
    }

    // There is none while the computer may sleep. Then it goes back to the button.
    private static Vector2 GetLight() => Manager.IsWorking ? new(FlyoutPages.GetLight(Manager.RemainingShare ?? 1), 1) : new(100, 0);

    // The light comes and goes like a breath: it starts softly, and takes its time at the end.
    private static void MoveLight()
    {
        Vector2 light = GetLight();

        // While the time runs, it sinks in steps that nobody sees.
        if (light.Y != _lightAfter.Y || Math.Abs(light.X - _lightAfter.X) > 32)
        {
            _lightBefore = _light;
            _moved = _style.HasAnimations ? Stopwatch.GetTimestamp() : 0;
        }

        _lightAfter = light;

        if (_light == light)
        {
            Bridge.KillTimer(_window, 1);
            return;
        }

        float rest = Math.Max(1 - ((float)Stopwatch.GetElapsedTime(_moved).TotalSeconds / 1.5f), 0);
        _light = Vector2.Lerp(light, _lightBefore, rest * rest * rest * (4 - (3 * rest)));
        Rect header = _style.ToPixels(new Rect(0, 0, FlyoutPages.Width, FlyoutPages.HeaderHeight));
        Bridge.RedrawWindow(_window, (nint)(&header), 0, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN);
        Bridge.SetTimer(_window, 1, 10, 0);
    }

    // Gives the focus back to where it was: in an app, or at the tray icon. After a click in the tray menu, Awake's
    // hidden window has it.
    private static void Leave()
    {
        if (_previous != 0 && _previous != MessageLoop.Window)
        {
            Bridge.SetForegroundWindow(_previous);
        }
        else
        {
            TrayIcon.ReturnFocus();
        }

        Close();
    }

    private static void Close()
    {
        nint window = _window;
        _window = _tooltip = 0;
        Controls.Clear();
        Bridge.DestroyWindow(window);
        _style.Dispose();
        ReleaseApps();
        _closed = Environment.TickCount64;
    }

    // Next to the taskbar, also when the icon is among the hidden ones.
    private static Rect FindPlace(Point? click, int width, int height, int distance)
    {
        Bridge.GetWindowRect(TrayIcon.FindTaskbar(), out Rect taskbar);

        // The shortcut opens it where Windows opens its own flyouts. A taskbar that hides itself is below the edge of
        // the screen, where another screen may be.
        int end = Program.WindowsLanguage.TextInfo.IsRightToLeft ? taskbar.Left : taskbar.Right - 1;
        Point icon = click ?? new() { X = end, Y = Math.Min(taskbar.Bottom, Bridge.GetSystemMetrics(SM_CYSCREEN)) - 1 };
        Point anchor = new() { X = Math.Clamp(icon.X, taskbar.Left, taskbar.Right), Y = Math.Clamp(icon.Y, taskbar.Top, taskbar.Bottom) };
        Point size = new() { X = width + (2 * distance), Y = height + (2 * distance) };

        Bridge.CalculatePopupWindowPosition(anchor, size, TPM_CENTERALIGN | TPM_BOTTOMALIGN | TPM_VERTICAL | TPM_WORKAREA, taskbar, out Rect place);
        return new(place.Left + distance, place.Top + distance, place.Right - distance, place.Bottom - distance);
    }

    private static IEnumerable<FlyoutItem> GetItems() => _page switch
    {
        Page.Duration => FlyoutPages.GetDurationPage(_wheels, _time, _height),
        Page.TimeOfDay => FlyoutPages.GetTimeOfDayPage(_wheels, _time, _height),
        Page.Apps => FlyoutPages.GetAppsPage(_apps, _firstApp, _height),
        Page.EndAction => FlyoutPages.GetEndActionPage(),
        _ => FlyoutPages.GetMainPage(_style),
    };

    private static nint CreateControl(FlyoutItem item)
    {
        (string type, uint style) = item switch
        {
            { Command: 0 } => ("STATIC", SS_OWNERDRAW),
            { Look: FlyoutLook.Toggle } => ("BUTTON", BS_CHECKBOX | WS_TABSTOP),
            _ => ("BUTTON", (item.IsChecked == null ? 0 : BS_RADIOBUTTON) | WS_TABSTOP),
        };

        Rect area = _style.ToPixels(item.Area);
        style |= WS_CHILD | WS_VISIBLE | (item.IsEnabled ? 0 : WS_DISABLED);
        nint control = Bridge.CreateWindowExW(0, type, GetName(item), style, area.Left, area.Top, area.Width, area.Height, _window, (nint)item.Command, 0, 0);

        // A radio button would otherwise choose itself when it gets the focus.
        Bridge.SendMessageW(control, BM_SETDONTCLICK, 1, 0);
        SetChecked(control, item);
        SetHint(TTM_ADDTOOLW, control, item);
        return control;
    }

    private static nint CreateTooltip()
    {
        nint tooltip = Bridge.CreateWindowExW(0, "tooltips_class32", string.Empty, WS_POPUP | TTS_NOPREFIX, 0, 0, 0, 0, _window, 0, 0, 0);
        _ = Bridge.SetWindowTheme(tooltip, _style.IsDark ? "DarkMode_Explorer" : null, null);
        Bridge.DwmSetWindowAttribute(tooltip, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUNDSMALL, sizeof(int));
        Bridge.SendMessageW(tooltip, WM_SETFONT, (nuint)_style.SmallFont, 0);

        // Windows scales the width.
        Bridge.SendMessageW(tooltip, TTM_SETMAXTIPWIDTH, 0, 280);
        return tooltip;
    }

    // An icon alone does not say what it is for.
    private static void SetHint(uint message, nint control, FlyoutItem item)
    {
        fixed (char* text = item.Look is FlyoutLook.Icon or FlyoutLook.Sun ? item.Text : item.Hint)
        {
            uint flags = TTF_IDISHWND | TTF_CENTERTIP | TTF_SUBCLASS | (Style.IsRightToLeft ? TTF_RTLREADING : 0);
            ToolInfo tool = new() { CbSize = (uint)sizeof(ToolInfo), UFlags = flags, Hwnd = _window, UId = control, LpszText = text };
            Bridge.SendMessageW(_tooltip, message, 0, (nint)(&tool));
        }
    }

    // For screen readers. Windows takes a single ampersand for a shortcut.
    private static string GetName(FlyoutItem item) => item.FullName.Replace("&", "&&", StringComparison.Ordinal);

    private static void SetChecked(nint control, FlyoutItem item)
    {
        if (item.IsChecked is bool isChecked)
        {
            Bridge.SendMessageW(control, BM_SETCHECK, isChecked ? 1u : 0, 0);

            // Windows takes radio buttons that are not chosen out of the tab order.
            Bridge.SetWindowLongPtrW(control, GWL_STYLE, Bridge.GetWindowLongPtrW(control, GWL_STYLE) | (nint)WS_TABSTOP);
        }
    }

    // Windows' buttons only know clicks. A wheel needs more of the mouse and the keyboard.
    private static bool TurnWheel(in Msg message)
    {
        int index = Controls.IndexOf(message.HWnd);

        if (index < 0 || _items[index].Wheel is not TimeWheel wheel)
        {
            return false;
        }

        // Where the pointer is, from the row in the middle, for the messages that say so.
        int count = _items[index].Text.Split('\n').Length;
        int row = ((short)(message.LParam >> 16) * count / _style.ToPixels(_items[index].Area).Height) - (count / 2);

        switch (message.Message)
        {
            case WM_MOUSEMOVE when row != _hotRow:
                _hotRow = row;
                Bridge.RedrawWindow(message.HWnd, 0, 0, RDW_INVALIDATE);
                break;

            case WM_LBUTTONDOWN or WM_LBUTTONDBLCLK:
                Bridge.SetFocus(message.HWnd);
                Turn(row);
                return true;

            case WM_KEYDOWN when message.WParam is VK_UP or VK_DOWN:
                Turn(message.WParam == VK_UP ? -1 : 1);
                return true;

            case WM_MOUSEWHEEL:
                // A touchpad scrolls by less than a row at a time.
                _scrolled += (short)(message.WParam >> 16);

                if (Math.Abs(_scrolled) >= WHEEL_DELTA)
                {
                    Turn(-Math.Sign(_scrolled));
                    _scrolled = 0;
                }

                return true;

            case WM_CHAR when message.WParam > ' ':
                Type(index, (char)message.WParam);
                return true;

            case WM_KEYDOWN when message.WParam == VK_SPACE && index == _typedInto:
                // Otherwise the space in "6:30 PM" would press the button.
                Type(index, ' ');
                return true;
        }

        return false;

        void Turn(int rows)
        {
            _time = wheel.Turn(_time, rows) ?? _time;
            _typedInto = -1;
            Refresh();
        }
    }

    private static void Type(int index, char character)
    {
        int first = Array.FindIndex(_items, item => item.Wheel != null);
        string typed = index == _typedInto ? _typed : string.Empty;

        (_time, int wheel, _typed) = TimeWheel.Type(_wheels, _time, index - first, typed, character);
        _typedInto = first + wheel;
        Bridge.SetFocus(Controls[_typedInto]);
        Refresh();
    }

    // On the way back to the first page, the row that led away gets the focus again.
    private static void SetFocus()
    {
        int row = Array.FindIndex(_items, item => _row != 0 && item.Command == _row);
        int first = Array.FindIndex(_items, item => item.Command != 0 && item.Look != FlyoutLook.Icon);
        int back = Array.FindIndex(_items, item => item.Command == IDCANCEL);
        Bridge.SetFocus(Controls[row >= 0 ? row : first >= 0 ? first : back]);
    }

    private static void Show(Page page)
    {
        _page = page;
        _typedInto = -1;
        Refresh();
    }

    private static void OnCommand(uint command)
    {
        switch (command)
        {
            case IDCANCEL when _page == Page.Main:
                Leave();
                break;

            case IDCANCEL:
                Show(Page.Main);
                break;

            case IDOK:
                // Enter does the same as the space bar.
                Bridge.SendMessageW(Bridge.GetFocus(), BM_CLICK, 0, 0);
                break;

            case (uint)TrayCommands.TC_SETTINGS:
                Manager.OnTrayCommand(TrayCommands.TC_SETTINGS);
                Close();
                break;

            case (uint)TrayCommands.TC_TURN_SCREEN_OFF:
                Manager.OnTrayCommand(TrayCommands.TC_TURN_SCREEN_OFF);
                Leave();
                break;

            case (uint)TrayCommands.TC_MODE_TIMED:
                _row = command;
                _wheels = TimeWheel.ForDuration;
                _time = _duration;
                Show(Page.Duration);
                break;

            case FlyoutPages.Start when _page == Page.Duration && _time > TimeSpan.Zero:
                _duration = _time;
                _page = Page.Main;
                Manager.OnTrayCommand(TrayCommands.TC_MODE_TIMED, (long)_time.TotalSeconds);
                break;

            case (uint)TrayCommands.TC_MODE_EXPIRABLE:
                _row = command;
                _wheels = TimeWheel.GetForTimeOfDay();
                _time = _timeOfDay ?? TimeSpan.FromHours((DateTime.Now.Hour + 1) % 24);
                Show(Page.TimeOfDay);
                break;

            case FlyoutPages.Start when _page == Page.TimeOfDay:
                _timeOfDay = _time;
                _page = Page.Main;
                Manager.OnTrayCommand(TrayCommands.TC_MODE_EXPIRABLE, Manager.GetNext(_time, DateTimeOffset.Now).ToUnixTimeSeconds());
                break;

            case FlyoutPages.Start:
                break;

            case (uint)TrayCommands.TC_END_ACTION:
                _row = command;
                Show(Page.EndAction);
                break;

            case FlyoutPages.ShowApps:
                ReleaseApps();
                _apps = RunningApps.Get();
                _firstApp = 0;
                _row = command;
                Show(Page.Apps);
                break;

            case FlyoutPages.ShowMoreApps:
                int next = _firstApp + FlyoutPages.GetAppsPerPage(_height);
                _firstApp = next < _apps.Count ? next : 0;
                Refresh();

                // It is at the same place on every page. It keeps the focus, and a quick second click counts.
                Bridge.SetFocus(Controls[^1]);
                _changed = 0;
                break;

            case >= FlyoutPages.FirstApp:
                // Awake now needs this one longer than the flyout.
                RunningApp app = _apps[(int)(command - FlyoutPages.FirstApp)];
                _apps.Remove(app);
                _page = Page.Main;
                Manager.ChooseApp(app);
                break;

            default:
                // That shows how things stand then, on the first page.
                _page = Page.Main;
                Manager.OnTrayCommand((TrayCommands)command);
                break;
        }
    }

    private static void ReleaseApps()
    {
        _apps.ForEach(app => app.Dispose());
        _apps.Clear();
    }

    // The control lies in front of a part of it.
    private static void DrawBackground(Canvas canvas, Rect control)
    {
        Bridge.GetClientRect(_window, out Rect page);
        Rect area = new(-control.Left, -control.Top, page.Width - control.Left, page.Height - control.Top);
        new FlyoutPainter(_style, canvas).DrawBackground(area, _page == Page.Main, _light);
    }

    private static void DrawControl(nint control, nint device, Rect area, uint state)
    {
        int index = Controls.IndexOf(control);

        // While it is being created, a control is not in the list yet.
        if (index >= 0)
        {
            using Canvas canvas = new(device, area, _style);
            DrawBackground(canvas, _style.ToPixels(_items[index].Area));
            new FlyoutPainter(_style, canvas).DrawItem(_items[index], area, state, _hotRow);
        }
    }
}
