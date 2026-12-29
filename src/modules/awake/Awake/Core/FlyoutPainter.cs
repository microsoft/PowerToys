// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;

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
    internal void DrawBackground(Rect area, bool isFirstPage)
    {
        if (isFirstPage)
        {
            Rect footer = area with { Top = area.Bottom - style.ToPixels(FlyoutPages.RowHeight) };
            canvas.Fill(area with { Bottom = footer.Top }, style.Layer);
            canvas.Fill(footer with { Bottom = footer.Top + style.Line }, style.Divider);

            int header = area.Top + style.ToPixels(FlyoutPages.HeaderHeight);
            canvas.Fill(area with { Top = header, Bottom = header + style.Line }, style.Divider);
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
    /// Draws a control. The state is what comes with NM_CUSTOMDRAW.
    /// </summary>
    internal void DrawItem(FlyoutItem item, Rect area, uint state)
    {
        bool isHot = (state & CDIS_HOT) != 0;
        bool isPressed = (state & CDIS_SELECTED) != 0;
        bool isSun = item.Look == FlyoutLook.Sun;
        bool isAccent = (isSun && Manager.IsWorking) || (item.Look == FlyoutLook.Toggle && item.IsChecked == true);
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

            case FlyoutLook.Button:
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

            case FlyoutLook.Toggle:
                DrawBox();
                canvas.Write(icon, box, style.IconFont, text, DT_CENTER);
                canvas.WriteLines(item.Text, area with { Top = box.Bottom + style.ToPixels(8) }, style.SmallFont, item.IsEnabled ? style.Text : style.DisabledText, DT_CENTER);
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

    // What ends the state gets the room it needs first, but the state stands out.
    private void DrawStatus(FlyoutItem item, Rect area)
    {
        if (item.Detail is string end)
        {
            canvas.Write(end, area, style.TextFont, style.SecondaryText, DT_RIGHT);
            area = area with { Right = area.Right - Canvas.Measure(end, style.TextFont) - style.ToPixels(8) };
        }

        if (item.Icon != '\0')
        {
            canvas.Write(item.Icon.ToString(), area, style.IconFont, style.SecondaryText, DT_RIGHT);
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

        canvas.Write(item.Icon.ToString(), area with { Right = area.Left + style.ToPixels(48) }, style.IconFont, color, DT_CENTER);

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
}
