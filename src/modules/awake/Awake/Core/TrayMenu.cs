// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.User32;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// The menu of the tray icon. Windows runs it like any other menu, and Awake draws it like those of File Explorer.
/// </summary>
internal static unsafe class TrayMenu
{
    // In pixels at a scaling of 100%.
    private const int RowHeight = 32;
    private const int LineHeight = 9;
    private const int Edge = 4;
    private const int IconLeft = 43;
    private const int TextLeft = 71;
    private const int ArrowWidth = 36;

    // Windows gets the number of the item here.
    private static readonly List<Item> Items = [];

    private static Style? _style;

    /// <summary>
    /// Shows the menu until something is chosen or the menu is closed. A choice arrives as WM_COMMAND.
    /// </summary>
    internal static void Show(int x, int y)
    {
        // The click that opened the menu goes on to report WM_CONTEXTMENU.
        if (_style != null)
        {
            return;
        }

        _style = new Style(TrayIcon.GetDpi() / 96f * Style.TextScale);

        try
        {
            Open(_style, x, y);
        }
        finally
        {
            Items.ForEach(item => Bridge.DestroyIcon(item.Image));
            Items.Clear();
            _style.Dispose();
            _style = null;
        }

        // Who closed the menu with a key goes on with the keyboard, at the icon. With GetKeyState, the next menu
        // would ignore the keyboard after a click elsewhere has closed this one.
        if (Bridge.GetAsyncKeyState(VK_ESCAPE) < 0 || Bridge.GetAsyncKeyState(VK_RETURN) < 0)
        {
            TrayIcon.ReturnFocus();
        }
    }

    internal static void Measure(ref MeasureItem measured)
    {
        Item item = Items[(int)measured.ItemData];
        int right = item.Choice is not { Choices.Length: > 0 } ? 20 : ArrowWidth + 8;

        measured.ItemWidth = (uint)(_style!.ToPixels(item.TextLeft + right) + Canvas.Measure(item.Choice?.Text ?? string.Empty, _style.TextFont));
        measured.ItemHeight = (uint)_style.ToPixels((item.Choice == null ? LineHeight : RowHeight) + item.Above + item.Below);
    }

    internal static void Draw(in DrawItem drawn)
    {
        Item item = Items[(int)drawn.ItemData];
        Style style = _style!;

        using (Canvas canvas = new(drawn.HDC, drawn.RcItem, style))
        {
            Rect area = drawn.RcItem with { Top = drawn.RcItem.Top + style.ToPixels(item.Above), Bottom = drawn.RcItem.Bottom - style.ToPixels(item.Below) };
            Draw(canvas, style, item, area, (drawn.ItemState & ODS_SELECTED) != 0);
        }

        // Windows would now add its own arrow.
        _ = Bridge.ExcludeClipRect(drawn.HDC, drawn.RcItem.Left, drawn.RcItem.Top, drawn.RcItem.Right, drawn.RcItem.Bottom);
    }

    private static void Open(Style style, int x, int y)
    {
        Choice[][] groups = Manager.Remaining == null && Manager.App == null ? Manager.Choices : [[new(0, Manager.State, IsEnabled: false)], .. Manager.Choices];
        nint menu = Create([.. groups.SelectMany(group => group.Select(choice => (Choice?)choice).Prepend(null)).Skip(1)]);

        // Windows fills the edge of the menu with it. Only a brush made from a picture can be transparent.
        nint picture = Bridge.CreateBitmap(1, 1, 1, 32, Style.Premultiply(style.Background));
        nint brush = Bridge.CreatePatternBrush(picture);
        Bridge.SetMenuInfo(menu, new MenuInfo { CbSize = (uint)sizeof(MenuInfo), FMask = MIM_STYLE | MIM_BACKGROUND | MIM_APPLYTOSUBMENUS, DwStyle = MNS_AUTO_DISMISS | MNS_NOCHECK, HbrBack = brush });
        uint alignment = Bridge.GetSystemMetrics(SM_MENUDROPALIGNMENT) == 0 ? 0 : TPM_RIGHTALIGN;
        nint hook = Bridge.SetWindowsHookExW(WH_CALLWNDPROC, &OnMessage, 0, Bridge.GetWindowThreadProcessId(MessageLoop.Window, out _));

        // Only a menu of the foreground window closes when somebody clicks elsewhere.
        Bridge.SetForegroundWindow(MessageLoop.Window);
        Bridge.TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_WORKAREA | alignment, x, y, MessageLoop.Window, 0);
        Bridge.UnhookWindowsHookEx(hook);
        Bridge.DestroyMenu(menu);
        Bridge.DeleteObject(brush);
        Bridge.DeleteObject(picture);
    }

    // Without a choice, a row is the line between two groups.
    private static nint Create(Choice?[] rows)
    {
        nint menu = Bridge.CreatePopupMenu();
        bool hasIcons = rows.Any(row => row is Choice choice && Style.GetIcon(choice.Command) != '\0');

        foreach ((int index, Choice? row) in rows.Index())
        {
            MenuItemInfo info = new()
            {
                CbSize = (uint)sizeof(MenuItemInfo),
                FMask = MIIM_FTYPE | MIIM_STATE | MIIM_ID | MIIM_SUBMENU | MIIM_DATA | MIIM_STRING,
                FType = MFT_OWNERDRAW | (row == null ? MF_SEPARATOR : 0),
                DwItemData = (nuint)Items.Count,
            };

            Items.Add(new(row, hasIcons ? TextLeft : IconLeft, GetImage(row?.Command), index == 0 ? Edge - 1 : 0, index == rows.Length - 1 ? Edge - 1 : 0));

            if (row is Choice choice)
            {
                info.FState = (choice.IsChecked == true ? MF_CHECKED : 0) | (choice.IsEnabled ? 0 : MF_GRAYED);
                info.WID = (uint)choice.Command;
                info.HSubMenu = choice.Choices.Length == 0 ? 0 : Create([.. choice.Choices]);
            }

            // For screen readers. Windows takes a single ampersand for a shortcut.
            fixed (char* text = row?.Text.Replace("&", "&&", StringComparison.Ordinal))
            {
                info.DwTypeData = text;
                Bridge.InsertMenuItemW(menu, uint.MaxValue, true, info);
            }
        }

        return menu;
    }

    // The modes have the pictures of the tray icon.
    private static nint GetImage(TrayCommands? command)
    {
        string? name = command switch
        {
            TrayCommands.TC_MODE_TIMED => "timed",
            TrayCommands.TC_MODE_EXPIRABLE => "expirable",
            TrayCommands.TC_MODE_INDEFINITE => "indefinite",
            TrayCommands.TC_MODE_PASSIVE => "disabled",
            _ => null,
        };

        return name == null ? 0 : TrayIcon.LoadImage(name, _style!.ToPixels(16));
    }

    // Every menu that opens has a new window. It gets its look before Windows shows it.
    [UnmanagedCallersOnly]
    private static nint OnMessage(int code, nint wParam, nint lParam)
    {
        CwpStruct* message = (CwpStruct*)lParam;

        if (code >= 0 && message->Message == WM_CREATE)
        {
            _style!.ApplyTo(message->HWnd);
        }

        return Bridge.CallNextHookEx(0, code, wParam, lParam);
    }

    private static void Draw(Canvas canvas, Style style, Item item, Rect area, bool isSelected)
    {
        Rect inner = area with { Left = area.Left + style.ToPixels(Edge), Right = area.Right - style.ToPixels(Edge) };

        if (item.Choice is not Choice choice)
        {
            int middle = area.Top + (area.Height / 2);
            canvas.Fill(inner with { Top = middle, Bottom = middle + style.Line }, style.Divider);
            return;
        }

        uint color = choice.IsEnabled ? style.Text : style.DisabledText;
        uint iconColor = choice.IsEnabled ? style.Accent : style.DisabledText;

        if (choice.Command == 0)
        {
            color = iconColor = style.SecondaryText;
        }
        else if (isSelected && choice.IsEnabled)
        {
            canvas.Fill(inner, style.SubtleFill, style.Radius);
            color = style.IsHighContrast ? style.AccentText : color;
        }

        if (style.IsHighContrast)
        {
            iconColor = color;
        }

        if (choice.IsChecked == true)
        {
            canvas.Write(choice.IsSwitch ? "\uE73E" : "\uE915", inner with { Right = area.Left + style.ToPixels(IconLeft - 5) }, style.SmallIconFont, color, DT_CENTER);
        }

        int iconLeft = area.Left + style.ToPixels(IconLeft);

        if (item.Image != 0)
        {
            int size = style.ToPixels(16);
            canvas.DrawIcon(item.Image, iconLeft, area.Top + ((area.Height - size) / 2), size);
        }
        else if (item.TextLeft == TextLeft)
        {
            canvas.Write(Style.GetIcon(choice.Command).ToString(), area with { Left = iconLeft }, style.IconFont, iconColor);
        }

        canvas.Write(choice.Text, area with { Left = area.Left + style.ToPixels(item.TextLeft) }, style.TextFont, color);

        if (choice.Choices.Length > 0)
        {
            canvas.Write(Style.Forward, inner with { Left = inner.Right - style.ToPixels(ArrowWidth) }, style.SmallIconFont, color, DT_CENTER);
        }
    }

    // The room above and below is for the first and the last one.
    private readonly record struct Item(Choice? Choice, int TextLeft, nint Image, int Above, int Below);
}
