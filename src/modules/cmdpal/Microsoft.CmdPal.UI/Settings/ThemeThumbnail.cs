// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Numerics;
using ManagedCommon;
using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace Microsoft.CmdPal.UI.Settings;

// Draw into a single image per tile. The gallery never hosts live controls, changes
// application resources or loads artwork supplied by a theme package.
internal sealed class ThemeThumbnail(CanvasDrawingSession canvas, ThemeDefinition theme, bool dark)
{
    private const float Width = 260;
    private readonly ThemeVariantDefinition _variant = theme.Variant(dark);
    private readonly Color _base = dark ? Rgb(0x25262C) : Rgb(0xF5F6F9);
    private readonly Color _ink = dark ? Colors.White : Rgb(0x1B2432);

    internal static double GetPreviewHeight(double width, ThemeTarget target) => width * Height(target) / Width;

    private static int Height(ThemeTarget target) => target == ThemeTarget.Dock ? 70 : 140;

    internal static ImageSource? Render(ThemeDefinition? definition, bool isDark, ThemeTarget target)
    {
        var height = Height(target);
        return Render(Width, height, session =>
            new ThemeThumbnail(session, definition ?? new ThemeDefinition(), isDark).Draw(target, height));
    }

    // The monitor supplies its own wallpaper. The builder shows both variants side by side.
    internal static ImageSource? RenderPalette(ThemeDefinition? definition, bool? isDark = null, bool liveBackground = false) =>
        Render(154, 90, session =>
        {
            if (isDark is bool dark)
            {
                DrawPalette(dark);
            }
            else
            {
                using (session.CreateLayer(1, new Rect(0, 0, 77, 90)))
                {
                    DrawPalette(false);
                }

                using (session.CreateLayer(1, new Rect(77, 0, 77, 90)))
                {
                    DrawPalette(true);
                }
            }

            void DrawPalette(bool dark)
            {
                var source = definition ?? new ThemeDefinition();
                new ThemeThumbnail(session, source, dark).Palette(source.GetStyle(dark, ThemeTarget.Palette), drawBackground: !liveBackground);
            }
        });

    private static ImageSource? Render(float width, float height, Action<CanvasDrawingSession> draw)
    {
        try
        {
            var image = new CanvasImageSource(CanvasDevice.GetSharedDevice(), width, height, 192);
            using var session = image.CreateDrawingSession(Colors.Transparent);
            draw(session);
            return image;
        }
        catch (Exception ex)
        {
            // A lost graphics device must not prevent selection or recovery in Settings.
            Logger.LogError("Failed to render a theme thumbnail", ex);
            return null;
        }
    }

    private void Draw(ThemeTarget target, float height)
    {
        var primary = target == ThemeTarget.All ? ThemeTarget.Palette : target;
        var style = theme.GetStyle(dark, primary);
        var surface = primary switch
        {
            ThemeTarget.Dock => _variant.Dock,
            ThemeTarget.Flyout => _variant.DockFlyout,
            _ => _variant.MainShell,
        };
        var tint = surface.Material is ThemeMaterialPreset.Inherit or ThemeMaterialPreset.Transparent
            ? Rgb(0x467BBB)
            : ThemeMaterialResolver.ParseColor(surface.BackgroundColor);
        if (style.ClassicControls)
        {
            canvas.Clear(Rgb(0x008080));
        }
        else
        {
            using var sky = new CanvasLinearGradientBrush(canvas, Mix(tint, Rgb(0x425384), .55f), Mix(tint, Rgb(0xF7D5B3), .7f))
            {
                EndPoint = new Vector2(Width, height),
            };
            canvas.FillRectangle(0, 0, Width, height, sky);
            canvas.FillEllipse(39, height + 10, 200, 66, Alpha(Colors.White, 44));
            canvas.FillEllipse(241, height + 35, 155, 91, Alpha(Rgb(0x172852), 82));
        }

        if (target is ThemeTarget.All or ThemeTarget.Palette)
        {
            canvas.Transform = target == ThemeTarget.All ? Position(13, 36) : Position(24, 8, 1.38f);
            Palette(theme.GetStyle(dark, ThemeTarget.Palette));
        }

        if (target is ThemeTarget.All or ThemeTarget.Flyout)
        {
            canvas.Transform = target == ThemeTarget.All ? Position(176, 23) : Position(68, 12, 1.67f);
            Flyout(theme.GetStyle(dark, ThemeTarget.Flyout));
        }

        if (target is ThemeTarget.All or ThemeTarget.Dock)
        {
            canvas.Transform = Matrix3x2.Identity;
            DrawDock(theme.GetStyle(dark, ThemeTarget.Dock));
        }
    }

    private void Palette(ThemeSurfaceStyle style, bool drawBackground = true)
    {
        var brushes = new ThemeBrushResolver(style.BasePreset, dark, isEmbeddedPreview: true);
        var classic = style.ClassicControls;
        var text = ThemeMaterialResolver.GetPaletteTextColors(_variant, style, dark, brushes);
        var searchInk = text.TopBar.A == 0 ? _ink : text.TopBar;
        var resultInk = text.Content.A == 0 ? _ink : text.Content;
        var commandInk = text.CommandBar.A == 0 ? _ink : text.CommandBar;
        var line = Alpha(resultInk, 36);
        var radius = classic ? 0 : 4;
        if (drawBackground)
        {
            Panel(_variant.MainShell, brushes, 154, 90);
            Band(_variant.SearchBarBackground, 2, 1, 150, 19);
            Band(_variant.ResultsBackground, 1, 21, 152, 52);
            Band(_variant.CommandBarBackground, 2, 74, 150, 15);
        }

        if (classic)
        {
            Rect(6, 5, 107, 12, 0, dark ? Rgb(0x1C2128) : Colors.White);
            canvas.DrawRectangle(6, 5, 107, 12, Rgb(0x707070));
        }

        Search(13, 11, searchInk);
        Rect(23, 10, 44, 3, 1.5f, Alpha(searchInk, 140));
        if (drawBackground && _variant.FilterButtonBackground is { Material: not ThemeMaterialPreset.Inherit })
        {
            Band(_variant.FilterButtonBackground, 118, 6, 29, 10);
        }
        else
        {
            Rect(118, 6, 29, 10, radius, line);
        }

        var filter = ThemeMaterialResolver.ResolveForeground(_variant.FilterButtonBackground, brushes);
        Rect(123, 10, 13, 2, 1, Alpha(filter.A == 0 ? searchInk : filter, 164));
        Rect(1, 20, 152, 1, 0, line);
        Rect(5, 24, 144, 14, radius, Selection(classic));
        for (var i = 0; i < 3; i++)
        {
            var y = 28 + (i * 16);
            var ink = i == 0 && classic ? Colors.White : resultInk;
            Symbol(i, 10, y);
            var length = i == 0 ? 45 : i == 1 ? 31 : 38;
            Rect(24, y + 1, length, 3.5f, 1.5f, Alpha(ink, 225));
            Rect(27 + length, y + 1, 24, 3, 1, Alpha(ink, 85));
            Rect(134, y - 1, 9, 7, 1, Alpha(ink, 42));
        }

        var floating = _variant.CommandBarMode == ThemeCommandBarMode.Floating;
        if (!floating)
        {
            Rect(1, 73, 152, 1, 0, line);
        }

        Rect(8, 79, 18, 5, 2, Alpha(commandInk, 71));
        for (var x = 92; x <= 134; x += 21)
        {
            Rect(x - 4, 77, 18, 9, radius, floating ? Selection(classic) : line);
            Rect(x, 80, 10, 2, 1, Alpha(commandInk, 174));
        }

        void Band(ThemeBackgroundDefinition? background, float x, float y, float width, float height)
        {
            if (background is { Material: not ThemeMaterialPreset.Inherit })
            {
                using var brush = Fill(brushes, background, width, height, x, y);
                canvas.FillRectangle(x, y, width, height, brush);
            }
        }
    }

    private void Flyout(ThemeSurfaceStyle style)
    {
        var brushes = new ThemeBrushResolver(style.BasePreset, dark, isEmbeddedPreview: true);
        var foreground = ThemeMaterialResolver.ResolveForeground(_variant.DockFlyout, brushes);
        var ink = foreground.A == 0 ? _ink : foreground;
        Panel(_variant.DockFlyout, brushes, 74, 69);
        Rect(7, 7, 8, 7, 1, Rgb(0x8274DE));
        Rect(19, 9, 26, 3, 1, Alpha(ink, 198));
        Rect(1, 18, 72, 1, 0, Alpha(_ink, 36));
        Rect(4, 22, 66, 14, style.ClassicControls ? 0 : 4, Selection(style.ClassicControls));
        Symbol(2, 8, 25);
        Symbol(1, 8, 41);
        Rect(22, 27, 35, 3.5f, 1, style.ClassicControls ? Colors.White : ink);
        Rect(22, 43, 24, 3.5f, 1, Alpha(ink, 210));
        Rect(6, 55, 62, 1, 0, Alpha(_ink, 36));
        Rect(44, 59, 20, 5, 2, Alpha(ink, 100));
    }

    private void DrawDock(ThemeSurfaceStyle style)
    {
        var appearance = _variant.DockAppearance;
        var brushes = new ThemeBrushResolver(style.BasePreset, dark, isEmbeddedPreview: true);
        var islands = appearance.Enabled && appearance.Layout != ThemeDockLayoutPreset.FullWidth;
        var height = appearance.Density == ThemeDockDensityPreset.Compact ? 16 : 20;
        var offset = islands && !ThemeResourceCompiler.IsEdgeAttached(appearance) ? 4 : 0;
        var strip = islands ? appearance.EdgeStripThickness / 2f : height;
        if (strip > 0)
        {
            using var bar = Fill(brushes, _variant.Dock, Width, strip);
            canvas.FillRectangle(0, 0, Width, strip, bar);
        }

        if (islands)
        {
            var inset = offset == 0 ? 0 : 4;
            Island(appearance.StartIsland, DockBandRegion.Start, inset, 50 - inset);
            Island(appearance.CenterIsland, DockBandRegion.Center, 98, 64);
            Island(appearance.EndIsland, DockBandRegion.End, 202, 58 - inset);
        }

        var y = offset + (height / 2);
        var dockInk = ThemeMaterialResolver.ResolveForeground(_variant.Dock, brushes);
        var startInk = IslandInk(appearance.StartIsland);
        var endInk = IslandInk(appearance.EndIsland);
        Search(13, y, startInk);
        Rect(23, y - 2, 14, 3, 1, Alpha(startInk, 165));
        Symbol(0, 108, y - 4);
        Symbol(2, 125, y - 4);
        Symbol(1, 142, y - 4);
        canvas.FillCircle(215, y, 2, endInk);
        canvas.FillCircle(223, y, 2, endInk);
        Rect(230, y - 2, 14, 3.5f, 1.5f, Alpha(endInk, 192));

        Color IslandInk(ThemeSurfaceDefinition island)
        {
            var color = islands ? ThemeMaterialResolver.ResolveForeground(island, brushes) : default;
            return color.A != 0 ? color : dockInk.A != 0 ? dockInk : _ink;
        }

        void Island(ThemeSurfaceDefinition island, DockBandRegion region, float x, float width)
        {
            var geometry = appearance.GetIslandGeometry(island);
            var contour = DockGeometry.BuildContour(
                width,
                height,
                DockSide.Top,
                region,
                0,
                geometry.Contour,
                geometry.EdgeCorners,
                geometry.OpenCorners,
                geometry.Slant,
                geometry.SlantAngle,
                geometry.CustomPath);
            using var builder = new CanvasPathBuilder(canvas);
            builder.BeginFigure(Point(contour.Start));
            foreach (var segment in contour.Segments)
            {
                if (segment.Control1 is { } first && segment.Control2 is { } second)
                {
                    builder.AddCubicBezier(Point(first), Point(second), Point(segment.End));
                }
                else
                {
                    builder.AddLine(Point(segment.End));
                }
            }

            builder.EndFigure(CanvasFigureLoop.Closed);
            using var shape = CanvasGeometry.CreatePath(builder);
            using var brush = Fill(brushes, ThemeResourceCompiler.ResolveIslandMaterial(_variant.Dock, island), width, height, x, offset);
            canvas.FillGeometry(shape, brush);

            Vector2 Point(DockContourPoint point) => new(x + (float)point.X, offset + (float)point.Y);
        }
    }

    private void Panel(ThemeSurfaceDefinition surface, ThemeBrushResolver brushes, float width, float height)
    {
        var radius = (float)ThemeResourceCompiler.GetCornerRadius(surface.Shape).TopLeft / 2;
        Rect(1, 2, width, height, radius, Alpha(Colors.Black, 49));
        using var brush = Fill(brushes, surface, width, height);
        canvas.FillRoundedRectangle(0, 0, width, height, radius, radius, brush);
        if (surface.BorderThickness > 0)
        {
            var border = brushes.CreateBorder(surface.BorderColor, surface.BorderResource) as SolidColorBrush;
            canvas.DrawRoundedRectangle(0, 0, width, height, radius, radius, border?.Color ?? Alpha(_ink, 100), surface.BorderThickness / 2f);
        }
    }

    private ICanvasBrush Fill(ThemeBrushResolver brushes, ThemeBackgroundDefinition surface, float width, float height, float x = 0, float y = 0)
    {
        if (surface.Material == ThemeMaterialPreset.LinearGradient)
        {
            var (start, end) = ThemeBrushResolver.GetGradientPoints(surface.GradientAngle);
            return new CanvasLinearGradientBrush(canvas, ThemeMaterialResolver.ParseColor(surface.BackgroundColor), ThemeMaterialResolver.ParseColor(surface.GradientEndColor!))
            {
                StartPoint = new Vector2(x + ((float)start.X * width), y + ((float)start.Y * height)),
                EndPoint = new Vector2(x + ((float)end.X * width), y + ((float)end.Y * height)),
                Opacity = surface.MaterialOpacity / 100f,
            };
        }

        var color = surface.Material switch
        {
            ThemeMaterialPreset.Resource => brushes.ResolveColor(surface.BrushResource!),
            ThemeMaterialPreset.Inherit => _base,
            ThemeMaterialPreset.Transparent => Colors.Transparent,
            _ => ThemeMaterialResolver.GetPreviewSurfaceColor(surface),
        };
        return new CanvasSolidColorBrush(canvas, color)
        {
            Opacity = surface.Material == ThemeMaterialPreset.Resource ? surface.MaterialOpacity / 100f : 1,
        };
    }

    private void Search(float x, float y, Color ink)
    {
        canvas.DrawCircle(x, y - 1, 2.5f, ink, 1.2f);
        canvas.DrawLine(x + 2, y + 1, x + 4, y + 3, ink, 1.2f);
    }

    private void Symbol(int index, float x, float y)
    {
        switch (index)
        {
            case 0:
                for (var i = 0; i < 4; i++)
                {
                    Rect(x + ((i % 2) * 4.5f), y + ((i / 2) * 4.5f), 3.5f, 3.5f, .5f, Rgb(0x35AFF9));
                }

                break;
            case 1:
                Rect(x, y + 1, 4, 3, .5f, Rgb(0xFFAC2A));
                Rect(x, y + 2.5f, 9, 5, .5f, Rgb(0xFFDB79));
                break;
            default:
                Rect(x, y, 8, 8, 1, Rgb(0x7679DA));
                canvas.DrawLine(x + 2, y + 2, x + 4, y + 4, Colors.White);
                canvas.DrawLine(x + 4, y + 4, x + 2, y + 6, Colors.White);
                break;
        }
    }

    private void Rect(float x, float y, float width, float height, float radius, Color color) =>
        canvas.FillRoundedRectangle(x, y, width, height, radius, radius, color);

    private Color Selection(bool classic) => classic ? Rgb(0x000080) : Alpha(dark ? Rgb(0x70C3FC) : Rgb(0x168BD7), 64);

    private static Matrix3x2 Position(float x, float y, float scale = 1) => Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(x, y);

    private static Color Rgb(int rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static Color Alpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static Color Mix(Color a, Color b, float weight) => Color.FromArgb(255, Blend(a.R, b.R, weight), Blend(a.G, b.G, weight), Blend(a.B, b.B, weight));

    private static byte Blend(byte a, byte b, float weight) => (byte)(a + ((b - a) * weight));
}
