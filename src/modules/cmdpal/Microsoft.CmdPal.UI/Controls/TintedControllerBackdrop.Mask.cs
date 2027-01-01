// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Composition = Windows.UI.Composition;

namespace Microsoft.CmdPal.UI.Controls;

internal sealed partial class TintedControllerBackdrop
{
    internal readonly record struct BackdropMask(Composition.CompositionPath? Path, Vector2 Size, float Scale, float Radius = 0)
    {
        public static BackdropMask? Rounded(FrameworkElement element, double radius)
        {
            if (radius <= 0)
            {
                return null;
            }

            var size = new Vector2((float)element.ActualWidth, (float)element.ActualHeight);
            return new(null, size, (float)(element.XamlRoot?.RasterizationScale ?? 1), (float)radius);
        }
    }

    // Desktop materials are rendered through a separate backdrop link. Its native
    // corner clip has no fractional coverage, even when the XAML parent is smooth.
    // Wrap the controller's brush so replacements also receive the current mask.
    private sealed partial class MaskedTarget(ICompositionSupportsSystemBackdrop target, BackdropMask mask) : ICompositionSupportsSystemBackdrop
    {
        private BackdropMask _mask = mask;
        private Composition.CompositionMaskBrush? _brush;
        private Composition.CompositionSpriteShape? _shape;
        private Composition.CompositionVisualSurface? _surface;
        private Composition.ShapeVisual? _visual;

        public Composition.CompositionBrush? SystemBackdrop
        {
            get => _brush?.Source;
            set
            {
                if (value is null)
                {
                    Clear();
                    return;
                }

                var compositor = value.Compositor;
                if (_brush is null || _brush.Compositor != compositor)
                {
                    _shape = compositor.CreateSpriteShape();
                    _shape.FillBrush = compositor.CreateColorBrush(Microsoft.UI.Colors.White);

                    // This offscreen visual has no parent to inherit antialiasing from.
                    _visual = compositor.CreateShapeVisual();
                    _visual.BorderMode = Composition.CompositionBorderMode.Soft;
                    _visual.Shapes.Add(_shape);

                    _surface = compositor.CreateVisualSurface();
                    _surface.SourceVisual = _visual;
                    _brush = compositor.CreateMaskBrush();

                    // The backdrop link and the mask surface can resize a frame apart.
                    // Fit both axes so a height change never letterboxes the material.
                    var maskBrush = compositor.CreateSurfaceBrush(_surface);
                    maskBrush.Stretch = Composition.CompositionStretch.Fill;
                    _brush.Mask = maskBrush;
                    Update(_mask);
                }

                _brush.Source = value;
                target.SystemBackdrop = _brush;
            }
        }

        public void Update(BackdropMask next)
        {
            _mask = next;
            if (_shape is null || _visual is null || _surface is null)
            {
                return;
            }

            if (next.Path is { } path)
            {
                if (_shape.Geometry is not Composition.CompositionPathGeometry geometry)
                {
                    geometry = _shape.Compositor.CreatePathGeometry();
                    _shape.Geometry = geometry;
                }

                geometry.Path = path;
            }
            else
            {
                // A compact palette can resize on every frame. Reuse its geometry.
                if (_shape.Geometry is not Composition.CompositionRoundedRectangleGeometry rectangle)
                {
                    rectangle = _shape.Compositor.CreateRoundedRectangleGeometry();
                    _shape.Geometry = rectangle;
                }

                rectangle.Size = next.Size;
                rectangle.CornerRadius = new Vector2(Math.Min(next.Radius, Math.Min(next.Size.X, next.Size.Y) / 2));
            }

            _shape.Scale = new Vector2(next.Scale);
            _visual.Size = next.Size * next.Scale;
            _surface.SourceSize = _visual.Size;
        }

        public void Clear()
        {
            if (_brush is null)
            {
                return;
            }

            target.SystemBackdrop = null;
            _brush = null;
            _shape = null;
            _surface = null;
            _visual = null;
        }
    }
}
