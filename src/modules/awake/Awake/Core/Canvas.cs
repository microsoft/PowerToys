// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;

using Awake.Core.Native;
using Awake.Core.Native.User32;
using Awake.Core.Native.UxTheme;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// Draws into memory and then shows the result at once, with transparency for the backdrop of the window.
/// </summary>
internal readonly unsafe struct Canvas : IDisposable
{
    private readonly nint _theme;
    private readonly nint _buffer;
    private readonly nint _device;
    private readonly nint _image;
    private readonly nint _graphics;

    internal Canvas(nint device, Rect area, Style style)
    {
        _theme = style.Theme;
        _buffer = Bridge.BeginBufferedPaint(device, area, BPBF_TOPDOWNDIB, 0, out _device);
        Bridge.GetBufferedPaintBits(_buffer, out nint pixels, out int rowWidth);
        Bridge.GdipCreateBitmapFromScan0(area.Width, area.Height, rowWidth * 4, PixelFormat32bppPARGB, pixels, out _image);
        Bridge.GdipGetImageGraphicsContext(_image, out _graphics);
        Bridge.GdipTranslateWorldTransform(_graphics, -area.Left, -area.Top, 0);
        Bridge.GdipSetSmoothingMode(_graphics, SmoothingModeAntiAlias);
        Bridge.GdipSetPixelOffsetMode(_graphics, PixelOffsetModeHalf);
        Bridge.GdipGraphicsClear(_graphics, style.Background);
    }

    // Decides on which side of its unit a number is.
    private static uint ReadingOrder => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft ? DT_RTLREADING : 0;

    /// <summary>
    /// Gets how wide the text is in one line.
    /// </summary>
    internal static int Measure(string text, nint font)
    {
        nint device = Bridge.CreateCompatibleDC(0);
        nint previous = Bridge.SelectObject(device, font);
        Bridge.GetTextExtentPoint32W(device, text, text.Length, out Point size);
        Bridge.SelectObject(device, previous);
        Bridge.DeleteDC(device);
        return size.X;
    }

    public void Dispose()
    {
        Bridge.GdipDeleteGraphics(_graphics);
        Bridge.GdipDisposeImage(_image);
        Bridge.EndBufferedPaint(_buffer, true);
    }

    internal void Fill(Rect area, uint color, float radius = 0)
    {
        float size = Math.Max(2 * radius, 0.01f);
        float right = area.Right - size, bottom = area.Bottom - size;

        Bridge.GdipCreatePath(0, out nint path);
        Bridge.GdipAddPathArc(path, area.Left, area.Top, size, size, 180, 90);
        Bridge.GdipAddPathArc(path, right, area.Top, size, size, 270, 90);
        Bridge.GdipAddPathArc(path, right, bottom, size, size, 0, 90);
        Bridge.GdipAddPathArc(path, area.Left, bottom, size, size, 90, 90);
        Bridge.GdipClosePathFigure(path);
        Bridge.GdipCreateSolidFill(color, out nint brush);
        Bridge.GdipFillPath(_graphics, brush, path);
        Bridge.GdipDeleteBrush(brush);
        Bridge.GdipDeletePath(path);
    }

    internal void DrawIcon(nint icon, int left, int top, int size) =>
        Bridge.DrawIconEx(_device, left, top, icon, size, size, 0, 0, DI_NORMAL);

    internal void Write(string text, Rect area, nint font, uint color, uint alignment = 0)
    {
        DttOpts options = new() { DwSize = (uint)sizeof(DttOpts), DwFlags = DTT_COMPOSITED | DTT_TEXTCOLOR, CrText = Style.SwapRedAndBlue(color) };
        nint previous = Bridge.SelectObject(_device, font);
        Bridge.DrawThemeTextEx(_theme, _device, 0, 0, text, text.Length, alignment | ReadingOrder | DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS | DT_NOPREFIX, ref area, options);
        Bridge.SelectObject(_device, previous);
    }
}
