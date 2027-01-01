// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Buffers.Binary;
using System.Globalization;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Core.Native.Dwmapi;
using Awake.Core.Native.Gdiplus;
using Awake.Core.Native.User32;
using Microsoft.Win32;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// The colors, fonts and icons of Windows.
/// </summary>
internal sealed unsafe class Style : IDisposable
{
    /// <summary>
    /// The arrow of what leads to more.
    /// </summary>
    internal const string Forward = "\uE76C";

    // Where Windows keeps what the user has chosen in its settings.
    private const string Colors = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AccentColors = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
    private const string Accessibility = @"HKEY_CURRENT_USER\Software\Microsoft\Accessibility";

    private readonly nint _gdiplus;

    internal Style(float scale)
    {
        Bridge.GdiplusStartup(out _gdiplus, new StartupInput { GdiplusVersion = 1 }, 0);
        _ = Bridge.BufferedPaintInit();

        HighContrast contrast = new() { CbSize = (uint)sizeof(HighContrast) };
        Bridge.SystemParametersInfoW(SPI_GETHIGHCONTRAST, contrast.CbSize, ref contrast, 0);

        Bridge.SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, out int hasAnimations, 0);

        Scale = scale;
        IsDark = Registry.GetValue(Colors, "AppsUseLightTheme", null) is 0;
        IsHighContrast = (contrast.DwFlags & HCF_HIGHCONTRASTON) != 0;
        HasAnimations = hasAnimations != 0;
        Radius = 4 * scale;
        Line = Math.Max(1, (int)scale);

        // Windows 11 lets the desktop shine through. Text needs a color on top of that.
        IsTransparent = !IsHighContrast && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) && Registry.GetValue(Colors, "EnableTransparency", null) is 1;

        if (IsHighContrast)
        {
            Background = Fill = GetSystemColor(COLOR_WINDOW);
            Text = SecondaryText = Stroke = Divider = Caution = GetSystemColor(COLOR_WINDOWTEXT);
            DisabledText = GetSystemColor(COLOR_GRAYTEXT);
            Accent = HoverFill = PressedFill = SubtleFill = GetSystemColor(COLOR_HIGHLIGHT);
            AccentText = GetSystemColor(COLOR_HIGHLIGHTTEXT);
        }
        else if (IsDark)
        {
            Background = IsTransparent ? 0xC4191919 : 0xFF1C1C1C;
            Layer = 0x09FFFFFF;
            Divider = 0x15FFFFFF;
            Accent = GetAccent(1);
            Sky = GetAccent(4);
            Horizon = GetAccent(0);
            AccentText = 0xFF000000;
            DisabledAccent = 0x28FFFFFF;
            Text = 0xFFFFFFFF;
            SecondaryText = 0xFFC5C5C5;
            DisabledText = 0xFF787878;
            Fill = 0x0FFFFFFF;
            HoverFill = 0x15FFFFFF;
            PressedFill = 0x08FFFFFF;
            SubtleFill = 0x0FFFFFFF;
            Stroke = 0x18FFFFFF;
            Caution = 0xFFFCE100;
            CautionFill = 0xFF433519;
        }
        else
        {
            Background = IsTransparent ? 0xCCF9F9F9 : 0xFFEEEEEE;
            Layer = 0x40FFFFFF;
            Divider = 0x0F000000;
            Accent = GetAccent(4);
            Sky = GetAccent(1);
            Horizon = GetAccent(5);
            AccentText = 0xFFFFFFFF;
            DisabledAccent = 0x37000000;
            Text = 0xFF1B1B1B;
            SecondaryText = 0xFF5F5F5F;
            DisabledText = 0xFF9F9F9F;
            Fill = 0xB3FFFFFF;
            HoverFill = 0x80F9F9F9;
            PressedFill = 0x4DF9F9F9;
            SubtleFill = 0x0A000000;
            Stroke = 0x19000000;
            Caution = 0xFF9D5D00;
            CautionFill = 0xFFFFF4CE;
        }

        // Windows 11 has newer fonts.
        bool isNew = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
        string text = isNew ? "Segoe UI Variable Text" : "Segoe UI";
        string display = isNew ? "Segoe UI Variable Display" : "Segoe UI";
        string icons = isNew ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

        TimeFont = CreateFont(display, 56);
        NameFont = CreateFont(display, 28);
        SignFont = CreateFont(display, 80);
        StrongFont = CreateFont(text + " Semibold", 14);
        TextFont = CreateFont(text, 14);
        SmallFont = CreateFont(isNew ? "Segoe UI Variable Small" : "Segoe UI", 12);
        IconFont = CreateFont(icons, 16);
        SmallIconFont = CreateFont(icons, 12);
        LargeIconFont = CreateFont(icons, 40);
    }

    /// <summary>
    /// Gets a value indicating whether the user reads from right to left.
    /// </summary>
    internal static bool IsRightToLeft => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;

    /// <summary>
    /// Gets how much larger than usual the user wants text to be.
    /// </summary>
    internal static float TextScale => Registry.GetValue(Accessibility, "TextScaleFactor", null) is int percent ? percent / 100f : 1;

    internal float Scale { get; }

    internal bool IsDark { get; }

    internal bool IsHighContrast { get; }

    internal bool IsTransparent { get; }

    /// <summary>
    /// Gets a value indicating whether the user wants to see things move.
    /// </summary>
    internal bool HasAnimations { get; }

    /// <summary>
    /// Gets how thick a line is.
    /// </summary>
    internal int Line { get; }

    /// <summary>
    /// Gets how round the corners of buttons and rows are.
    /// </summary>
    internal float Radius { get; }

    internal uint Background { get; }

    internal uint Layer { get; }

    internal uint Divider { get; }

    internal uint Accent { get; }

    internal uint AccentText { get; }

    /// <summary>
    /// Gets the accent color of the other theme. Text has a contrast to it.
    /// </summary>
    internal uint Sky { get; }

    /// <summary>
    /// Gets the color where the sky ends.
    /// </summary>
    internal uint Horizon { get; }

    internal uint DisabledAccent { get; }

    internal uint Text { get; }

    internal uint SecondaryText { get; }

    /// <summary>
    /// Gets the color of less important text in the sky.
    /// </summary>
    internal uint TintedText => IsHighContrast ? Text : Canvas.Mix(Text, Sky, 0.3f);

    internal uint DisabledText { get; }

    internal uint Fill { get; }

    internal uint HoverFill { get; }

    internal uint PressedFill { get; }

    internal uint SubtleFill { get; }

    internal uint Stroke { get; }

    /// <summary>
    /// Gets the color for the sign of a warning.
    /// </summary>
    internal uint Caution { get; }

    /// <summary>
    /// Gets the color behind a warning.
    /// </summary>
    internal uint CautionFill { get; }

    internal nint TimeFont { get; }

    internal nint NameFont { get; }

    internal nint SignFont { get; }

    internal nint StrongFont { get; }

    internal nint TextFont { get; }

    internal nint SmallFont { get; }

    internal nint IconFont { get; }

    internal nint SmallIconFont { get; }

    internal nint LargeIconFont { get; }

    /// <summary>
    /// Gets what Windows needs to draw text with transparency.
    /// </summary>
    internal nint Theme { get; } = Bridge.OpenThemeData(0, "TextStyle");

    public void Dispose()
    {
        _ = Bridge.CloseThemeData(Theme);

        foreach (nint font in (nint[])[TimeFont, NameFont, SignFont, StrongFont, TextFont, SmallFont, IconFont, SmallIconFont, LargeIconFont])
        {
            Bridge.DeleteObject(font);
        }

        _ = Bridge.BufferedPaintUnInit();
        Bridge.GdiplusShutdown(_gdiplus);
    }

    /// <summary>
    /// Gets the character of the icon font for a choice, or a null character.
    /// </summary>
    internal static char GetIcon(TrayCommands command) => command switch
    {
        TrayCommands.TC_MODE_TIMED => '\uE916',
        TrayCommands.TC_MODE_EXPIRABLE => '\uE823',
        TrayCommands.TC_MODE_INDEFINITE => '\uE768',
        TrayCommands.TC_MODE_PASSIVE => '\uE71A',
        TrayCommands.TC_DISPLAY_SETTING => '\uE7F4',
        TrayCommands.TC_ALLOW_DISPLAY_OFF_LOCKED => '\uE72E',
        TrayCommands.TC_ALLOW_SLEEP_ON_BATTERY => '\uEBA5',
        TrayCommands.TC_KEEP_AWAKE_LID_CLOSED => '\uE7F8',
        TrayCommands.TC_OFF_AT_RESTART => '\uE777',
        TrayCommands.TC_TURN_SCREEN_OFF => '\uF71D',
        TrayCommands.TC_SETTINGS => '\uE713',
        TrayCommands.TC_EXIT => '\uE8BB',
        TrayCommands.TC_END_ACTION => '\uE7E8',
        > TrayCommands.TC_END_ACTION and < TrayCommands.TC_EXIT => "\uE945\uF3B1\uE708\uE7E8\uE777"[(int)(command - TrayCommands.TC_END_ACTION - 1)],
        _ => '\0',
    };

    /// <summary>
    /// Converts to a color for GDI, or back. The two have red at opposite ends.
    /// </summary>
    internal static uint SwapRedAndBlue(uint color) => BinaryPrimitives.ReverseEndianness(color) >> 8;

    /// <summary>
    /// Converts to a color for the pixels of a picture, where the more transparent colors are darker.
    /// </summary>
    internal static uint Premultiply(uint color)
    {
        uint opacity = color >> 24;
        return (opacity << 24) | (GetPart(16) << 16) | (GetPart(8) << 8) | GetPart(0);

        uint GetPart(int shift) => ((color >> shift) & 0xFF) * opacity / 0xFF;
    }

    internal int ToPixels(int size) => (int)MathF.Round(size * Scale);

    internal Rect ToPixels(Rect area) => new(ToPixels(area.Left), ToPixels(area.Top), ToPixels(area.Right), ToPixels(area.Bottom));

    /// <summary>
    /// Gives the window round corners and lets the desktop shine through. Older versions of Windows go without.
    /// </summary>
    internal void ApplyTo(nint window)
    {
        if (IsTransparent)
        {
            Bridge.DwmExtendFrameIntoClientArea(window, new Margins { CxLeftWidth = -1, CxRightWidth = -1, CyTopHeight = -1, CyBottomHeight = -1 });
            SetAttribute(DWMWA_SYSTEMBACKDROP_TYPE, DWMSBT_TRANSIENTWINDOW);

            // Windows gives the backdrop to active windows only. A menu never is active, but may claim it while it has a caption.
            nint windowStyle = Bridge.GetWindowLongPtrW(window, GWL_STYLE);
            Bridge.SetWindowLongPtrW(window, GWL_STYLE, windowStyle | (nint)WS_CAPTION);
            Bridge.DefWindowProcW(window, WM_NCACTIVATE, 1, -1);
            Bridge.SetWindowLongPtrW(window, GWL_STYLE, windowStyle);
        }

        SetAttribute(DWMWA_USE_IMMERSIVE_DARK_MODE, IsDark ? 1 : 0);
        SetAttribute(DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND);

        // Contrast themes need an edge that everybody sees.
        SetAttribute(DWMWA_BORDER_COLOR, IsHighContrast ? (int)Bridge.GetSysColor(COLOR_WINDOWTEXT) : DWMWA_COLOR_DEFAULT);

        void SetAttribute(uint attribute, int value) => Bridge.DwmSetWindowAttribute(window, attribute, value, sizeof(int));
    }

    private static uint GetSystemColor(int index) => 0xFF000000 | SwapRedAndBlue(Bridge.GetSysColor(index));

    // The shades go from light to dark, with the accent color itself as the fourth. Each has four bytes, red first.
    private static uint GetAccent(int shade) =>
        Registry.GetValue(AccentColors, "AccentPalette", null) is byte[] { Length: 32 } shades ? 0xFF000000 | (BinaryPrimitives.ReadUInt32BigEndian(shades.AsSpan(4 * shade)) >> 8) : 0xFF0078D4;

    private nint CreateFont(string name, int size) => Bridge.CreateFontW(-ToPixels(size), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, CLEARTYPE_QUALITY, 0, name);
}
