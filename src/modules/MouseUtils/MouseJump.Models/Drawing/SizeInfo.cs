// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Drawing;
using System.Text.Json.Serialization;

using MouseJump.Models.Styles;

using BorderStyle = MouseJump.Models.Styles.BorderStyle;

namespace MouseJump.Models.Drawing;

/// <summary>
/// Immutable version of a System.Drawing.Size object with some extra utility methods.
/// </summary>
public sealed class SizeInfo
{
    public static readonly SizeInfo Empty = new(0, 0);

    [JsonConstructor]
    public SizeInfo(decimal width, decimal height)
    {
        this.Width = width;
        this.Height = height;
    }

    public SizeInfo(Size size)
        : this(size.Width, size.Height)
    {
    }

    public decimal Width
    {
        get;
    }

    public decimal Height
    {
        get;
    }

    public bool IsEmpty =>
        object.ReferenceEquals(this, SizeInfo.Empty);

    public SizeInfo Clamp(SizeInfo max)
    {
        return new(
            width: Math.Clamp(this.Width, 0, max.Width),
            height: Math.Clamp(this.Height, 0, max.Height));
    }

    public SizeInfo Enlarge(BorderStyle border) =>
        new(
            this.Width + border.Horizontal,
            this.Height + border.Vertical);

    public SizeInfo Enlarge(PaddingStyle padding) =>
        new(
            this.Width + padding.Horizontal,
            this.Height + padding.Vertical);

    /// <summary>
    /// Rounds down the width and height of this size to the nearest whole number.
    /// </summary>
    /// <returns>A new <see cref="SizeInfo"/> instance with floored dimensions.</returns>
    public SizeInfo Floor()
    {
        return new SizeInfo(
            Math.Floor(this.Width),
            Math.Floor(this.Height));
    }

    /// <summary>
    /// Calculates the intersection of this size with another size, resulting in a size that represents
    /// the overlapping dimensions. Both sizes must be non-negative.
    /// </summary>
    /// <param name="size">The size to intersect with this instance.</param>
    /// <returns>A new <see cref="SizeInfo"/> instance representing the intersection of the two sizes.</returns>
    /// <exception cref="ArgumentException">Thrown when either this size or the specified size has negative dimensions.</exception>
    public SizeInfo Intersect(SizeInfo size)
    {
        if ((this.Width < 0) || (this.Height < 0) || (size.Width < 0) || (size.Height < 0))
        {
            throw new ArgumentException("Sizes must be non-negative");
        }

        return new(
            Math.Min(this.Width, size.Width),
            Math.Min(this.Height, size.Height));
    }

    /// <summary>
    /// Creates a new <see cref="SizeInfo"/> instance with the width and height negated, effectively inverting its dimensions.
    /// </summary>
    /// <returns>A new <see cref="SizeInfo"/> instance with inverted dimensions.</returns>
    public SizeInfo Invert() =>
        new(-this.Width, -this.Height);

    /// <summary>
    /// Creates a new <see cref="RectangleInfo"/> instance representing a rectangle with this size,
    /// positioned at the specified coordinates.
    /// </summary>
    /// <param name="x">The x-coordinate of the upper-left corner of the rectangle.</param>
    /// <param name="y">The y-coordinate of the upper-left corner of the rectangle.</param>
    /// <returns>A new <see cref="RectangleInfo"/> instance representing the positioned rectangle.</returns>
    public RectangleInfo MoveTo(decimal x, decimal y) =>
        new(x, y, this.Width, this.Height);

    public SizeInfo Round() =>
        this.Round(0);

    public SizeInfo Round(int decimals) => new(
        Math.Round(this.Width, decimals),
        Math.Round(this.Height, decimals));

    public SizeInfo Scale(decimal scalingFactor) => new(
        this.Width * scalingFactor,
        this.Height * scalingFactor);

    /// <summary>
    /// Scales this size to fit within the bounds of another size, while maintaining the aspect ratio.
    /// </summary>
    /// <param name="bounds">The size to fit this size into.</param>
    /// <returns>A new <see cref="SizeInfo"/> instance representing the scaled size.</returns>
    /// <exception cref="InvalidOperationException">Thrown if the source SizeInfo has zero width or height.</exception>
    public SizeInfo ScaleToFit(SizeInfo bounds)
    {
        return this.ScaleToFit(bounds, out var _);
    }

    /// <summary>
    /// Scales this size to fit within the bounds of another size, while maintaining the aspect ratio.
    /// </summary>
    /// <param name="bounds">The size to fit this size into.</param>
    /// <returns>A new <see cref="SizeInfo"/> instance representing the scaled size.</returns>
    /// <exception cref="InvalidOperationException">Thrown if the source SizeInfo has zero width or height.</exception>
    public SizeInfo ScaleToFit(SizeInfo bounds, out decimal scalingFactor)
    {
        // guard against "divide by zero" exceptions
        if (this.Width == 0 || this.Height == 0)
        {
            throw new InvalidOperationException(
                $"Cannot scale a SizeInfo with {nameof(this.Width)} == 0 or {nameof(this.Height)} == 0.");
        }

        var widthRatio = bounds.Width / this.Width;
        var heightRatio = bounds.Height / this.Height;

        // avoid scaling errors by using the exact bounds height or width depending
        // on aspect ratio and only actually multiplying the other dimension
        switch (widthRatio.CompareTo(heightRatio))
        {
            case < 0:
                // tall aspect ratio bounds - scale the current sizeinfo to fit the bounds width
                //
                // +------+
                // |      |
                // |+----+|
                // ||    ||
                // |+----+|
                // |      |
                // +------+
                scalingFactor = widthRatio;
                return new(bounds.Width, this.Height * widthRatio);
            case 0:
                // widthRatio and heightRatio are the same, so just pick one
                scalingFactor = widthRatio;
                return bounds;
            case > 0:
                // wide aspect ratio bounds - scale the current sizeinfo to fit the bounds height
                //
                // +------------------+
                // |      +----+      |
                // |      |    |      |
                // |      +----+      |
                // +------------------+
                scalingFactor = heightRatio;
                return new(this.Width * heightRatio, bounds.Height);
        }
    }

    public SizeInfo Shrink(BorderStyle border) =>
        new(this.Width - border.Horizontal, this.Height - border.Vertical);

    public SizeInfo Shrink(MarginStyle margin) =>
        new(this.Width - margin.Horizontal, this.Height - margin.Vertical);

    public SizeInfo Shrink(PaddingStyle padding) =>
        new(this.Width - padding.Horizontal, this.Height - padding.Vertical);

    public Size ToSize() => new((int)this.Width, (int)this.Height);

    public Point ToPoint() => new((int)this.Width, (int)this.Height);

    public override string ToString()
    {
        return "{" +
            $"{nameof(this.Width)}={this.Width}," +
            $"{nameof(this.Height)}={this.Height}" +
            "}";
    }
}
