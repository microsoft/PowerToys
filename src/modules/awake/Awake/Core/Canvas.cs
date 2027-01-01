// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Numerics;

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
    private readonly uint* _pixels;
    private readonly int _rowWidth;
    private readonly nint _theme;
    private readonly nint _buffer;
    private readonly nint _device;
    private readonly nint _image;
    private readonly nint _graphics;

    internal Canvas(nint device, Rect area, Style style)
    {
        Area = area;
        _theme = style.Theme;
        _buffer = Bridge.BeginBufferedPaint(device, area, BPBF_TOPDOWNDIB, 0, out _device);
        Bridge.GetBufferedPaintBits(_buffer, out nint pixels, out _rowWidth);
        _pixels = (uint*)pixels;
        Bridge.GdipCreateBitmapFromScan0(area.Width, area.Height, _rowWidth * 4, PixelFormat32bppPARGB, pixels, out _image);
        Bridge.GdipGetImageGraphicsContext(_image, out _graphics);
        Bridge.GdipTranslateWorldTransform(_graphics, -area.Left, -area.Top, 0);
        Bridge.GdipSetSmoothingMode(_graphics, SmoothingModeAntiAlias);
        Bridge.GdipSetPixelOffsetMode(_graphics, PixelOffsetModeHalf);
        Bridge.GdipGraphicsClear(_graphics, style.Background);
    }

    internal Rect Area { get; }

    // Decides on which side of its unit a number is.
    private static uint ReadingOrder => Style.IsRightToLeft ? DT_RTLREADING : 0;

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

    /// <summary>
    /// Gets a color between two others. The share is that of the second one.
    /// </summary>
    internal static uint Mix(uint color, uint other, float share) => ToColor(Vector4.Lerp(ToVector(color), ToVector(other), share));

    public void Dispose()
    {
        Bridge.GdipDeleteGraphics(_graphics);
        Bridge.GdipDisposeImage(_image);
        Bridge.EndBufferedPaint(_buffer, true);
    }

    internal void Fill(Rect area, uint color, float radius = 0)
    {
        nint path = CreatePath(area, radius, 0);
        Bridge.GdipCreateSolidFill(color, out nint brush);
        Bridge.GdipFillPath(_graphics, brush, path);
        Bridge.GdipDeleteBrush(brush);
        Bridge.GdipDeletePath(path);
    }

    /// <summary>
    /// Gets the pixels of a row, to calculate their colors.
    /// </summary>
    internal Span<uint> GetRow(int y) => new(_pixels + ((y - Area.Top) * _rowWidth), Area.Width);

    /// <summary>
    /// Draws a line inside the edge of the area.
    /// </summary>
    internal void Stroke(Rect area, uint color, float radius, int width)
    {
        nint path = CreatePath(area, radius, width / 2f);
        Bridge.GdipCreatePen1(color, width, UnitPixel, out nint pen);
        Bridge.GdipDrawPath(_graphics, pen, path);
        Bridge.GdipDeletePen(pen);
        Bridge.GdipDeletePath(path);
    }

    internal void DrawIcon(nint icon, int left, int top, int size) =>
        Bridge.DrawIconEx(_device, left, top, icon, size, size, 0, 0, DI_NORMAL);

    internal void Write(string text, Rect area, nint font, uint color, uint alignment = 0) =>
        DrawText(text, area, font, alignment | DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS, DTT_COMPOSITED | DTT_TEXTCOLOR, color);

    /// <summary>
    /// Writes as many lines as the text needs and the area has room for.
    /// </summary>
    internal void WriteLines(string text, Rect area, nint font, uint color, uint alignment = 0)
    {
        int height = (alignment & DT_VCENTER) == 0 ? area.Height : DrawText(text, area, font, alignment | DT_WORDBREAK | DT_CALCRECT, DTT_CALCRECT).Height;
        Rect lines = area with { Top = area.Top + Math.Max(0, (area.Height - height) / 2) };
        DrawText(text, lines, font, alignment | DT_WORDBREAK | DT_EDITCONTROL | DT_WORD_ELLIPSIS, DTT_COMPOSITED | DTT_TEXTCOLOR, color);
    }

    private static Vector4 ToVector(uint color) => new(color >> 24, (color >> 16) & 0xFF, (color >> 8) & 0xFF, color & 0xFF);

    private static uint ToColor(Vector4 parts) => ((uint)parts.X << 24) | ((uint)parts.Y << 16) | ((uint)parts.Z << 8) | (uint)parts.W;

    private static nint CreatePath(Rect area, float radius, float inset)
    {
        float size = Math.Max(2 * (radius - inset), 0.01f);
        float left = area.Left + inset, top = area.Top + inset;
        float right = area.Right - inset - size, bottom = area.Bottom - inset - size;

        Bridge.GdipCreatePath(0, out nint path);
        Bridge.GdipAddPathArc(path, left, top, size, size, 180, 90);
        Bridge.GdipAddPathArc(path, right, top, size, size, 270, 90);
        Bridge.GdipAddPathArc(path, right, bottom, size, size, 0, 90);
        Bridge.GdipAddPathArc(path, left, bottom, size, size, 90, 90);
        Bridge.GdipClosePathFigure(path);
        return path;
    }

    // Returns the area that the text takes, if the flags ask for it.
    private Rect DrawText(string text, Rect area, nint font, uint format, uint flags, uint color = 0)
    {
        nint previous = Bridge.SelectObject(_device, font);
        Bridge.DrawThemeTextEx(_theme, _device, 0, 0, text, text.Length, format | ReadingOrder | DT_NOPREFIX, ref area, new DttOpts { DwSize = (uint)sizeof(DttOpts), DwFlags = flags, CrText = Style.SwapRedAndBlue(color) });
        Bridge.SelectObject(_device, previous);
        return area;
    }
}
