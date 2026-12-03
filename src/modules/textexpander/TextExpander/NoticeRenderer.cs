// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Gives the notice its shape: the rounded card and its arrow, with an outline and a flyout's soft shadow, as the
/// premultiplied per-pixel alpha a layered window takes. The text is already drawn on the card's color; this keeps it
/// inside the shape and makes everything else transparent but the shadow. Pure, so tests cover it without a window.
/// </summary>
internal static class NoticeRenderer
{
    private const float Sqrt2 = 1.4142135f;

    /// <summary>The card and its arrow, in pixels from the bitmap's top-left corner.</summary>
    /// <param name="ArrowX">The arrow's tip, across.</param>
    /// <param name="ArrowY">The arrow's tip, down.</param>
    /// <param name="ArrowUp">Whether the arrow points up, from the top of the card, or down, from its bottom.</param>
    /// <param name="Border">How thick the outline is.</param>
    internal readonly record struct Shape(
        float Left,
        float Top,
        float Right,
        float Bottom,
        float Radius,
        float ArrowX,
        float ArrowY,
        float ArrowHalfWidth,
        float ArrowHeight,
        bool ArrowUp,
        float Border);

    /// <summary>A layer of shadow: the shape, moved down by <paramref name="OffsetY"/> and blurred.</summary>
    /// <param name="OffsetY">How far down the shadow falls.</param>
    /// <param name="Sigma">How soft it is: a CSS blur radius of 16 is a sigma of 8.</param>
    /// <param name="Opacity">How dark it is under the shape.</param>
    internal readonly record struct Shadow(float OffsetY, float Sigma, float Opacity);

    private readonly struct PreparedShape
    {
        private readonly float _centerX;
        private readonly float _centerY;
        private readonly float _innerHalfWidth;
        private readonly float _innerHalfHeight;
        private readonly float _radius;
        private readonly float _arrowX;
        private readonly float _arrowY;
        private readonly float _arrowHalfWidth;
        private readonly float _arrowHeight;
        private readonly float _invArrowHypot;
        private readonly float _arrowCut;
        private readonly bool _arrowUp;

        public PreparedShape(in Shape shape)
        {
            float halfWidth = (shape.Right - shape.Left) * 0.5f;
            float halfHeight = (shape.Bottom - shape.Top) * 0.5f;
            _centerX = shape.Left + halfWidth;
            _centerY = shape.Top + halfHeight;
            _radius = Math.Min(shape.Radius, Math.Min(halfWidth, halfHeight));
            _innerHalfWidth = halfWidth - _radius;
            _innerHalfHeight = halfHeight - _radius;
            _arrowX = shape.ArrowX;
            _arrowY = shape.ArrowY;
            _arrowHalfWidth = shape.ArrowHalfWidth;
            _arrowHeight = shape.ArrowHeight;
            float hypot = MathF.Sqrt((shape.ArrowHeight * shape.ArrowHeight) + (shape.ArrowHalfWidth * shape.ArrowHalfWidth));
            _invArrowHypot = hypot > 0f ? 1f / hypot : 0f;
            _arrowCut = shape.ArrowHeight + shape.Border + 2f;
            _arrowUp = shape.ArrowUp;
        }

        public float Distance(float x, float y)
        {
            float qx = Math.Abs(x - _centerX) - _innerHalfWidth;
            float qy = Math.Abs(y - _centerY) - _innerHalfHeight;
            float mx = Math.Max(qx, 0f);
            float my = Math.Max(qy, 0f);
            float card = MathF.Sqrt((mx * mx) + (my * my)) + Math.Min(Math.Max(qx, qy), 0f) - _radius;

            // The arrow is a triangle from its tip to the card, reaching a little into it, so no outline shows where they meet.
            // Past its tip, the nearest point is the tip itself.
            float depth = _arrowUp ? y - _arrowY : _arrowY - y;
            float across = Math.Abs(x - _arrowX);
            float slant = (across * _arrowHalfWidth) + (depth * _arrowHeight) < 0f
                ? MathF.Sqrt((across * across) + (depth * depth))
                : ((across * _arrowHeight) - (depth * _arrowHalfWidth)) * _invArrowHypot;
            float arrow = Math.Max(slant, depth - _arrowCut);
            return Math.Min(card, arrow);
        }
    }

    private readonly struct PreparedShadow(Shadow shadow)
    {
        public float OffsetY { get; } = shadow.OffsetY;

        public float HalfOpacity { get; } = shadow.Opacity * 0.5f;

        public float InvSigmaSqrt2 { get; } = 1f / (shadow.Sigma * Sqrt2);
    }

    /// <summary>
    /// Turns <paramref name="pixels"/>, the card's color with the text drawn on it, into the notice: what's inside the
    /// shape, its outline in <paramref name="border"/> (0xRRGGBB), the shadows under it, and nothing elsewhere. The
    /// pixels are 0xAARRGGBB, top row first; the result is premultiplied, as UpdateLayeredWindow takes it.
    /// </summary>
    public static void Compose(Span<uint> pixels, int width, int height, in Shape shape, uint border, ReadOnlySpan<Shadow> shadows)
    {
        // Hoist loop-invariant card geometry, arrow hypotenuse, border channels, and shadow constants.
        var prepared = new PreparedShape(shape);
        Span<PreparedShadow> preparedShadows = shadows.Length <= 8
            ? stackalloc PreparedShadow[shadows.Length]
            : new PreparedShadow[shadows.Length];
        for (int i = 0; i < shadows.Length; i++)
        {
            preparedShadows[i] = new PreparedShadow(shadows[i]);
        }

        float borderThickness = shape.Border;
        float borderR = (border >> 16) & 0xFF;
        float borderG = (border >> 8) & 0xFF;
        float borderB = border & 0xFF;

        // A pixel this deep inside is all card, whatever the shadow does.
        float solid = -(borderThickness + 0.5f);
        for (int y = 0; y < height; y++)
        {
            float py = y + 0.5f;
            int rowOffset = y * width;
            for (int x = 0; x < width; x++)
            {
                int index = rowOffset + x;
                float px = x + 0.5f;
                float distance = prepared.Distance(px, py);
                if (distance <= solid)
                {
                    pixels[index] = 0xFF000000 | (pixels[index] & 0x00FFFFFF);
                    continue;
                }

                float cover = Coverage(distance);
                float inner = Coverage(distance + borderThickness);
                float shade = 0f;
                if (cover < 1f)
                {
                    float clear = 1f;
                    for (int s = 0; s < preparedShadows.Length; s++)
                    {
                        ref readonly PreparedShadow shadow = ref preparedShadows[s];
                        float fromShadow = prepared.Distance(px, py - shadow.OffsetY);
                        clear *= 1f - (shadow.HalfOpacity * Erfc(fromShadow * shadow.InvSigmaSqrt2));
                    }

                    shade = 1f - clear;
                }

                // The shadow's faint tail is left out: a layered window lets clicks through only where it's fully clear.
                float alpha = cover + (shade * (1f - cover));
                if (alpha * 255f < 2f)
                {
                    pixels[index] = 0;
                    continue;
                }

                // The shadow is black, so it adds opacity but no color.
                float edge = cover - inner;
                uint content = pixels[index];
                pixels[index] = Pack(
                    alpha,
                    (inner * ((content >> 16) & 0xFF)) + (edge * borderR),
                    (inner * ((content >> 8) & 0xFF)) + (edge * borderG),
                    (inner * (content & 0xFF)) + (edge * borderB));
            }
        }
    }

    /// <summary>Gets the signed distance from a point to the outline of the card and its arrow: negative inside.</summary>
    internal static float Distance(float x, float y, in Shape shape)
    {
        var prepared = new PreparedShape(shape);
        return prepared.Distance(x, y);
    }

    /// <summary>Gets the complementary error function, to within 1.5e-7 (Abramowitz and Stegun, 7.1.26).</summary>
    internal static float Erfc(float x)
    {
        float z = Math.Abs(x);
        float t = 1f / (1f + (0.3275911f * z));
        float erfc = t * (0.254829592f + (t * (-0.284496736f + (t * (1.421413741f + (t * (-1.453152027f + (t * 1.061405429f)))))))) * MathF.Exp(-z * z);
        return x >= 0f ? erfc : 2f - erfc;
    }

    // How much of a pixel the shape covers, from its center's distance to the outline.
    private static float Coverage(float distance) => Math.Clamp(0.5f - distance, 0f, 1f);

    private static uint Pack(float alpha, float red, float green, float blue)
    {
        uint a = (uint)Math.Clamp(MathF.Round(alpha * 255f), 0f, 255f);
        return (a << 24) | (Channel(red, a) << 16) | (Channel(green, a) << 8) | Channel(blue, a);

        // Premultiplied, a channel never exceeds alpha.
        static uint Channel(float value, uint alpha) => (uint)Math.Clamp(MathF.Round(value), 0f, alpha);
    }
}
