// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using System.Numerics;
using System.Runtime.Intrinsics;

using Awake.Core.Models;
using Awake.Core.Native.User32;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// Draws what is in the flyout.
/// </summary>
internal sealed class FlyoutPainter(Style style, Canvas canvas)
{
    /// <summary>
    /// Draws what is behind the controls. Only the first page has a header and a footer.
    /// </summary>
    internal void DrawBackground(Rect area, bool isFirstPage, Vector2 light)
    {
        if (isFirstPage)
        {
            Rect footer = area with { Top = area.Bottom - style.ToPixels(FlyoutPages.RowHeight) };
            canvas.Fill(area with { Bottom = footer.Top }, style.Layer);

            if (FlyoutPages.HasWarning && Manager.IsOn)
            {
                canvas.Fill(footer, style.CautionFill);
            }

            canvas.Fill(footer with { Bottom = footer.Top + style.Line }, style.Divider);
            DrawSky(area with { Bottom = area.Top + style.ToPixels(FlyoutPages.HeaderHeight) }, light.X, light.Y);
        }
        else
        {
            canvas.Fill(area, style.Layer);
        }

        if (style.IsHighContrast && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            // Windows 10 cannot give the window an edge that everybody sees.
            canvas.Stroke(area, style.Text, 0, style.Line);
        }
    }

    /// <summary>
    /// Draws a control. The state is what comes with NM_CUSTOMDRAW, and the hot row the one of a wheel below the pointer, from the middle.
    /// </summary>
    internal void DrawItem(FlyoutItem item, Rect area, uint state, int hotRow)
    {
        bool isHot = (state & CDIS_HOT) != 0;
        bool isPressed = (state & CDIS_SELECTED) != 0;
        bool isSun = item.Look == FlyoutLook.Sun;
        bool isAccent = (isSun && Manager.IsWorking) || item.Look == FlyoutLook.AccentButton || (item.Look == FlyoutLook.Toggle && item.IsChecked == true);
        bool isMarked = (isSun && Manager.IsPaused) || item.IsChecked == true;
        uint fill = isPressed ? style.PressedFill : isHot ? style.HoverFill : style.Fill;
        uint text = !item.IsEnabled ? style.DisabledText : isAccent || (style.IsHighContrast && (isHot || isPressed)) ? style.AccentText : style.Text;
        string icon = item.Icon.ToString();

        // The text of a toggle is below it. The focus goes around the sun.
        Rect box = item.Look == FlyoutLook.Toggle ? area with { Bottom = area.Top + style.ToPixels(FlyoutPages.RowHeight) } : isSun ? Shrink(area, 4) : area;
        Rect focus = isSun ? area : box;
        float radius = isSun ? box.Height / 2f : style.Radius;

        switch (item.Look)
        {
            case FlyoutLook.Status:
                DrawStatus(item, area);
                break;

            case FlyoutLook.Time:
                DrawTime(item.Text, area);
                break;

            case FlyoutLook.App:
                DrawApp(item, area);
                break;

            case FlyoutLook.Sign when item.Icon == '\u221E':
                DrawLarge(item.Icon, area, style.SignFont, style.Text, 19);
                break;

            case FlyoutLook.Sign:
                // The moon looks centered a bit to the left, and the battery a bit to the right.
                DrawLarge(item.Icon, area with { Left = area.Left + style.ToPixels(Manager.IsPaused ? 2 : -2) }, style.LargeIconFont, style.SecondaryText, 0);
                break;

            case FlyoutLook.Sun:
                DrawBox();

                if (Manager.IsOn)
                {
                    canvas.Fill(Shrink(box, 15), text, style.Radius / 2);
                }
                else
                {
                    // A triangle looks centered a bit to the right.
                    canvas.Write(icon, box with { Left = box.Left + style.ToPixels(2) }, style.IconFont, text, DT_CENTER);
                }

                break;

            case FlyoutLook.Heading:
                canvas.Write(item.Text, area, style.StrongFont, text);
                break;

            case FlyoutLook.Text:
                canvas.Write(item.Text, area, style.StrongFont, text, DT_CENTER);
                break;

            case FlyoutLook.Button or FlyoutLook.AccentButton:
                DrawBox();
                canvas.Write(item.Text, area, style.TextFont, text, DT_CENTER);
                break;

            case FlyoutLook.Icon:
                if (isHot || isPressed)
                {
                    canvas.Fill(area, style.SubtleFill, style.Radius);
                }

                canvas.Write(icon, area, style.IconFont, text, DT_CENTER);
                break;

            case FlyoutLook.Tile:
                DrawBox();
                DrawTileText(item, area, text);
                break;

            case FlyoutLook.Row or FlyoutLook.Link:
                DrawBox();
                DrawRowText(item, area, text);
                break;

            case FlyoutLook.Warning when item.Text.Length > 0:
                text = Manager.IsOn ? text : style.SecondaryText;
                canvas.Write(icon, area, style.IconFont, Manager.IsOn ? style.Caution : text);
                canvas.WriteLines(item.Text, area with { Left = area.Left + style.ToPixels(28) }, style.SmallFont, text, DT_VCENTER);
                break;

            case FlyoutLook.Toggle:
                DrawBox();
                canvas.Write(icon, box, style.IconFont, text, DT_CENTER);
                canvas.WriteLines(item.Text, area with { Top = box.Bottom + style.ToPixels(8) }, style.SmallFont, item.IsEnabled ? style.Text : style.DisabledText, DT_CENTER);
                break;

            case FlyoutLook.Wheel:
                // Only the row below the pointer lights up.
                (fill, text) = (style.Fill, style.Text);
                DrawBox();
                DrawRows(item.Text.Split('\n'), area, isHot ? hotRow : null);
                break;
        }

        if ((state & CDIS_FOCUS) != 0 && (state & CDIS_SHOWKEYBOARDCUES) != 0)
        {
            canvas.Stroke(focus, style.Text, isSun ? focus.Height / 2f : radius, 2 * style.Line);
        }

        void DrawBox()
        {
            // In a contrast theme, only the edge can show what is disabled.
            if (isAccent && (item.IsEnabled || !style.IsHighContrast))
            {
                // Opaque, so that the light in the sky does not shine through.
                uint accent = Canvas.Mix(style.Accent, style.Background | 0xFF000000, isPressed ? 0.2f : isHot ? 0.1f : 0);
                canvas.Fill(box, item.IsEnabled ? accent : style.DisabledAccent, radius);
            }
            else
            {
                canvas.Fill(box, fill, radius);
                canvas.Stroke(box, isMarked ? style.Accent : style.IsHighContrast ? text : style.Stroke, radius, isMarked ? 2 * style.Line : style.Line);
            }
        }
    }

    private Rect Shrink(Rect area, int by)
    {
        int edge = style.ToPixels(by);
        return new(area.Left + edge, area.Top + edge, area.Right - edge, area.Bottom - edge);
    }

    // The button is the sun on a round horizon. It lights up the sky.
    private void DrawSky(Rect area, float light, float strength)
    {
        FourPixels sky = new(style.Sky), accent = new(style.Accent), horizon = new(style.Horizon), divider = new(style.Divider | 0xFF000000);
        Rect visible = area.Intersect(canvas.Area);

        for (int top = visible.Top; top < visible.Bottom; top++)
        {
            Span<uint> row = canvas.GetRow(top);
            FourPixels ground = new(row[0]);

            // From here on at a scaling of 100%: from the middle of the sun, and above the horizon, which is 12 lower at the sides.
            float y = ((area.Bottom - top - 0.5f) / style.Scale) - 25.5f;

            // Four at a time: the light moves, and has to be drawn quickly for that.
            for (int left = 0; left < row.Length; left += 4)
            {
                Vector128<float> x = Vector128.CreateSequence(((visible.Left + left + 0.5f - area.Left) / style.Scale) - 180, 1 / style.Scale);
                Vector128<float> up = (x * x / 2712) + Vector128.Create(y);
                Vector128<float> distance = Vector128.Sqrt((x * x) + Vector128.Create(y * y));

                // Nothing shines through the button.
                Vector128<float> outside = Limit(((distance - Vector128.Create(21f)) * style.Scale) + Vector128.Create(0.5f));
                Vector128<float> above = outside * Limit((up * style.Scale) + Vector128.Create(0.5f));
                Vector128<float> line = outside * GetLine(up, 1);
                FourPixels color = ground;

                if (strength > 0 && !style.IsHighContrast)
                {
                    color = color.Mix(sky, 0.9f * strength * above * Shine(x / (1.5f * light), up / (0.75f * light)));
                    color = color.Mix(accent, 0.8f * strength * above * Shine(x / light, up / Math.Min(36, light / 2)));
                    color = color.Mix(horizon, 0.8f * strength * line * Limit(Vector128<float>.One - (Vector128.Abs(x) / (0.5f * light))));

                    // In light, the button is darker than the sky.
                    color = style.IsDark ? color.Mix(accent, 0.35f * strength * above * Shine((distance - Vector128.Create(22f)) / 26, Vector128<float>.Zero)) : color;
                }

                color = color.Mix(divider, (style.Divider >> 24) / 255f * line);

                // A contrast theme has no light, but a thick line that is as long.
                color = style.IsHighContrast ? color.Mix(accent, (strength * outside * GetLine(up, 3)) & Vector128.LessThan(Vector128.Abs(x), Vector128.Create(0.45f * light))) : color;
                color.CopyTo(row[left..]);
            }
        }

        Vector128<float> GetLine(Vector128<float> up, int thickness) => Limit(Vector128.Create((thickness * style.Line / 2f) + 0.5f) - Vector128.Abs(up * style.Scale));

        // From 1 in the middle to 0 at the edge.
        static Vector128<float> Shine(Vector128<float> x, Vector128<float> y)
        {
            Vector128<float> rest = Limit(Vector128<float>.One - Vector128.Sqrt((x * x) + (y * y)));
            return rest * rest;
        }

        static Vector128<float> Limit(Vector128<float> share) => Vector128.ClampNative(share, Vector128<float>.Zero, Vector128<float>.One);
    }

    // What ends the state gets the room it needs first, but the state stands out.
    private void DrawStatus(FlyoutItem item, Rect area)
    {
        uint color = Manager.IsWorking ? style.TintedText : style.SecondaryText;

        if (item.Detail is string end)
        {
            canvas.Write(end, area, style.TextFont, color, DT_RIGHT);
            area = area with { Right = area.Right - Canvas.Measure(end, style.TextFont) - style.ToPixels(8) };
        }

        if (item.Icon != '\0')
        {
            canvas.Write(item.Icon.ToString(), area, style.IconFont, color, DT_RIGHT);
            area = area with { Right = area.Right - style.ToPixels(24) };
        }

        canvas.Write(item.Text, area, style.StrongFont, style.Text);
    }

    private void DrawTime(string time, Rect area)
    {
        // The digits of the seconds get as much room as a 0, so that nothing moves with them.
        int[] widths = [.. time.Select((c, i) => Canvas.Measure(i < time.Length - 2 ? c.ToString() : "0", style.TimeFont))];
        int left = area.Left + ((area.Width - widths.Sum()) / 2);

        foreach ((char c, int width) in time.Zip(widths))
        {
            DrawLarge(c, area with { Left = left, Right = left + width }, style.TimeFont, style.Text, c == ':' ? 18 : 7);
            left += width;
        }
    }

    private void DrawApp(FlyoutItem item, Rect area)
    {
        int size = style.ToPixels(item.Image != 0 ? 32 : 40), gap = style.ToPixels(12);
        int width = size + gap + Canvas.Measure(item.Text, style.NameFont);
        int left = area.Left + Math.Max((area.Width - width) / 2, 0);

        DrawIcon(item, area with { Left = left, Right = left + size }, 32, style.LargeIconFont, style.Text);

        // The middle of the icon is that of the capital letters.
        canvas.Write(item.Text, area with { Left = left + size + gap, Bottom = area.Bottom - style.ToPixels(4) }, style.NameFont, style.Text);
    }

    // The lines of these fonts are higher than the area. The offset lifts the character by half of it, to the middle.
    private void DrawLarge(char character, Rect area, nint font, uint color, int offset) =>
        canvas.Write(character.ToString(), new(area.Left - area.Height, area.Top - area.Height, area.Right + area.Height, area.Bottom + area.Height - style.ToPixels(offset)), font, color, DT_CENTER);

    // A unit goes below its number, if it fits. Any other text takes the lines it needs.
    private void DrawTileText(FlyoutItem item, Rect area, uint color)
    {
        (string number, string unit) = item.Command == (uint)TrayCommands.TC_MODE_INDEFINITE ? ("\u221E", item.Text) : FlyoutPages.SplitNumber(item.Text);
        Rect inner = area with { Left = area.Left + style.ToPixels(4), Right = area.Right - style.ToPixels(4) };

        if (number.Length == 0 || Canvas.Measure(unit, style.SmallFont) > inner.Width)
        {
            canvas.WriteLines(item.Text, inner, style.SmallFont, color, DT_CENTER | DT_VCENTER);
        }
        else if (unit.Length == 0)
        {
            canvas.Write(number, area, style.StrongFont, color, DT_CENTER);
        }
        else
        {
            int middle = area.Top + (area.Height / 2);
            canvas.Write(number, area with { Top = middle - style.ToPixels(20), Bottom = middle }, style.StrongFont, color, DT_CENTER);
            canvas.Write(unit, area with { Top = middle, Bottom = middle + style.ToPixels(16) }, style.SmallFont, color, DT_CENTER);
        }
    }

    private void DrawRowText(FlyoutItem item, Rect area, uint color)
    {
        bool isLink = item.Look == FlyoutLook.Link;
        Rect textArea = area with { Left = area.Left + style.ToPixels(44), Right = area.Right - style.ToPixels(isLink ? 40 : 16) };

        DrawIcon(item, area with { Right = area.Left + style.ToPixels(48) }, 16, style.IconFont, color);

        if (isLink)
        {
            canvas.Write(Style.Forward, area with { Left = area.Right - style.ToPixels(38) }, style.SmallIconFont, color, DT_CENTER);
        }

        if (item.Detail is string detail)
        {
            int middle = area.Top + (area.Height / 2);
            canvas.Write(item.Text, textArea with { Top = middle - style.ToPixels(20), Bottom = middle }, style.TextFont, color);
            canvas.Write(detail, textArea with { Top = middle, Bottom = middle + style.ToPixels(18) }, style.SmallFont, style.IsHighContrast ? color : style.SecondaryText);
        }
        else
        {
            canvas.WriteLines(item.Text, textArea, style.TextFont, color, DT_VCENTER);
        }
    }

    // The icon of an app, or a character of the icon font.
    private void DrawIcon(FlyoutItem item, Rect box, int size, nint font, uint color)
    {
        if (item.Image != 0)
        {
            size = style.ToPixels(size);
            canvas.DrawIcon(item.Image, box.Left + ((box.Width - size) / 2), box.Top + ((box.Height - size) / 2), size);
        }
        else
        {
            canvas.Write(item.Icon.ToString(), box, font, color, DT_CENTER);
        }
    }

    // The row in the middle is the one that counts.
    private void DrawRows(string[] rows, Rect area, int? hotRow)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            Rect row = area with { Top = area.Top + (area.Height * i / rows.Length), Bottom = area.Top + (area.Height * (i + 1) / rows.Length) };
            int distance = i - (rows.Length / 2);
            bool isHot = distance == hotRow && rows[i].Length > 0;

            if (distance == 0 || isHot)
            {
                int margin = style.ToPixels(4);
                canvas.Fill(new(row.Left + margin, row.Top + (margin / 2), row.Right - margin, row.Bottom - (margin / 2)), distance == 0 ? style.Accent : style.SubtleFill, style.Radius);
            }

            uint color = distance == 0 || (isHot && style.IsHighContrast) ? style.AccentText : Math.Abs(distance) == 1 ? style.Text : style.SecondaryText;

            canvas.Write(rows[i], row, distance == 0 ? style.StrongFont : style.TextFont, color, DT_CENTER);
        }
    }
}
