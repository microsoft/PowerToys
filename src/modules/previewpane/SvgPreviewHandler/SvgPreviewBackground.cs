// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Settings.UI.Library.Enumerations;

namespace SvgPreviewHandler
{
    /// <summary>
    /// Applies the configured SVG preview background to a control.
    /// </summary>
    internal static class SvgPreviewBackground
    {
        /// <summary>
        /// The size of a checkered square at 96 DPI, in pixels.
        /// </summary>
        private const int CheckeredSquareSize = 4;

        /// <summary>
        /// Applies the background selected in the settings, disposing any background image applied before.
        /// </summary>
        /// <param name="control">The control to paint the background on.</param>
        /// <param name="settings">The SVG preview settings.</param>
        /// <param name="dpi">The DPI of the display the control is on, to scale the checkered pattern with.</param>
        public static void Apply(Control control, Settings settings, int dpi)
        {
            Image? previous = control.BackgroundImage;
            control.BackgroundImage = null;
            previous?.Dispose();

            switch ((SvgPreviewColorMode)settings.ColorMode)
            {
                case SvgPreviewColorMode.SolidColor:
                    control.BackColor = settings.SolidColor;
                    break;
                case SvgPreviewColorMode.Checkered:
                    control.BackColor = settings.ThemeColor;
                    control.BackgroundImage = CreateCheckeredTile((SvgPreviewCheckeredShade)settings.CheckeredShade, dpi);
                    control.BackgroundImageLayout = ImageLayout.Tile;
                    break;
                default:
                    control.BackColor = settings.ThemeColor;
                    break;
            }
        }

        /// <summary>
        /// Creates one period of the checkered pattern for a shade: two squares by two, scaled for the display
        /// so the squares keep the same physical size at any display scaling.
        /// </summary>
        /// <param name="shade">The checkered shade.</param>
        /// <param name="dpi">The DPI of the display.</param>
        /// <returns>The tile, to be repeated over the background.</returns>
        internal static Bitmap CreateCheckeredTile(SvgPreviewCheckeredShade shade, int dpi)
        {
            (Color light, Color dark) = GetCheckeredColors(shade);
            int square = Math.Max(CheckeredSquareSize, (int)Math.Round(CheckeredSquareSize * dpi / 96.0, MidpointRounding.AwayFromZero));

            var tile = new Bitmap(square * 2, square * 2);
            using var graphics = Graphics.FromImage(tile);
            using var brush = new SolidBrush(dark);
            graphics.Clear(light);
            graphics.FillRectangle(brush, square, 0, square, square);
            graphics.FillRectangle(brush, 0, square, square, square);
            return tile;
        }

        /// <summary>
        /// Gets the light and dark colors of a checkered shade.
        /// </summary>
        /// <param name="shade">The checkered shade.</param>
        /// <returns>The colors of the squares.</returns>
        internal static (Color Light, Color Dark) GetCheckeredColors(SvgPreviewCheckeredShade shade) => shade switch
        {
            SvgPreviewCheckeredShade.Light => (Color.FromArgb(221, 221, 221), Color.FromArgb(188, 188, 188)),
            SvgPreviewCheckeredShade.Medium => (Color.FromArgb(221, 221, 221), Color.FromArgb(132, 132, 132)),
            SvgPreviewCheckeredShade.Dark or _ => (Color.FromArgb(132, 132, 132), Color.FromArgb(76, 76, 76)),
        };
    }
}
