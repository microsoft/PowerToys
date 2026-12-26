// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

using HelixToolkit.Wpf;
using Microsoft.PowerToys.Settings.UI.Library;

using Bitmap = System.Drawing.Bitmap;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace Microsoft.PowerToys.ThumbnailHandler.Stl
{
    /// <summary>
    /// Stl Thumbnail Provider.
    /// </summary>
    public class StlThumbnailProvider
    {
        public StlThumbnailProvider(string filePath)
        {
            FilePath = filePath;
            Stream = new FileStream(filePath, FileMode.Open, FileAccess.Read);
        }

        /// <summary>
        /// Gets the file path to the file creating thumbnail for.
        /// </summary>
        public string FilePath { get; private set; }

        /// <summary>
        /// Gets the stream object to access file.
        /// </summary>
        public Stream Stream { get; private set; }

        /// <summary>
        ///  The maximum dimension (width or height) thumbnail we will generate.
        /// </summary>
        private const uint MaxThumbnailSize = 10000;

        /// <summary>
        /// Loads the Stl model into a Viewport3D and renders a bitmap of it.
        /// </summary>
        /// <param name="stream">The Stream instance for the Stl content.</param>
        /// <param name="cx">The maximum thumbnail size, in pixels.</param>
        /// <returns>A thumbnail rendered from the Stl model.</returns>
        public static Bitmap? GetThumbnail(Stream? stream, uint cx)
        {
            if (cx > MaxThumbnailSize || stream == null || !IsSafeToParse(stream))
            {
                return null;
            }

            Bitmap? thumbnail = null;

            var stlReader = new StLReader
            {
                DefaultMaterial = new DiffuseMaterial(new SolidColorBrush(DefaultMaterialColor)),
            };

            try
            {
                var model = stlReader.Read(stream);

                if (model == null || model.Children.Count == 0 || model.Bounds == Rect3D.Empty)
                {
                    return null;
                }

                var viewport = new System.Windows.Controls.Viewport3D();

                viewport.Measure(new System.Windows.Size(cx, cx));
                viewport.Arrange(new Rect(0, 0, cx, cx));

                var modelVisual = new ModelVisual3D()
                {
                    Transform = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), 180)),
                };
                viewport.Children.Add(modelVisual);
                viewport.Children.Add(new DefaultLights());

                var perspectiveCamera = new PerspectiveCamera
                {
                    Position = new Point3D(1, 2, 1),
                    LookDirection = new Vector3D(-1, -2, -1),
                    UpDirection = new Vector3D(0, 0, 1),
                    FieldOfView = 20,
                    NearPlaneDistance = 0.1,
                    FarPlaneDistance = double.PositiveInfinity,
                };
                viewport.Camera = perspectiveCamera;

                modelVisual.Content = model;

                perspectiveCamera.ZoomExtents(viewport);

                var bitmapExporter = new BitmapExporter
                {
                    Background = new SolidColorBrush(Colors.Transparent),
                    OversamplingMultiplier = 1,
                };

                var bitmapStream = new MemoryStream();

                bitmapExporter.Export(viewport, bitmapStream);

                bitmapStream.Position = 0;

                thumbnail = new Bitmap(bitmapStream);
            }
            catch (Exception)
            {
                return null;
            }

            return thumbnail;
        }

        /// <summary>
        /// Checks that HelixToolkit cannot mistake a wrapped binary facet count for a valid payload length.
        /// </summary>
        /// <param name="stream">The STL stream.</param>
        /// <returns><see langword="true"/> when the stream can be delegated to HelixToolkit.</returns>
        public static bool IsSafeToParse(Stream stream)
        {
            if (stream == null || !stream.CanRead || !stream.CanSeek || stream.Position < 0 || stream.Position >= stream.Length)
            {
                return false;
            }

            var initialPosition = stream.Position;
            try
            {
                var remainingLength = stream.Length - initialPosition;
                if (remainingLength < 84)
                {
                    return true;
                }

                stream.Position = initialPosition + 80;
                Span<byte> triangleCountBytes = stackalloc byte[sizeof(uint)];
                if (stream.ReadAtLeast(triangleCountBytes, triangleCountBytes.Length, throwOnEndOfStream: false) != triangleCountBytes.Length)
                {
                    return false;
                }

                var triangleCount = BitConverter.ToUInt32(triangleCountBytes);
                var payloadLength = (ulong)(remainingLength - 84);

                // HelixToolkit (verified through 2.27.3) tries binary first and compares the payload length with a
                // 32-bit triangleCount * 50 expression. Reject an overflow that would make that
                // check succeed and then drive billions of binary facet reads.
                var helixPayloadLength = unchecked(triangleCount * 50U);
                if (payloadLength == helixPayloadLength)
                {
                    return payloadLength == 50UL * triangleCount;
                }

                // HelixToolkit delegates every other stream to its ASCII parser. Do not duplicate
                // that parser's grammar here, because doing so would reject supported extensions.
                return true;
            }
            finally
            {
                stream.Position = initialPosition;
            }
        }

        /// <summary>
        /// Generate thumbnail bitmap for provided Gcode file/stream.
        /// </summary>
        /// <param name="cx">Maximum thumbnail size, in pixels.</param>
        /// <returns>Generated bitmap</returns>
        public Bitmap? GetThumbnail(uint cx)
        {
            if (cx == 0 || cx > MaxThumbnailSize)
            {
                return null;
            }

            if (global::PowerToys.GPOWrapper.GPOWrapper.GetConfiguredStlThumbnailsEnabledValue() == global::PowerToys.GPOWrapper.GpoRuleConfigured.Disabled)
            {
                // GPO is disabling this utility.
                return null;
            }

            Bitmap? thumbnail = GetThumbnail(this.Stream, cx);
            if (thumbnail != null && thumbnail.Size.Width > 0 && thumbnail.Size.Height > 0)
            {
                return thumbnail;
            }

            return null;
        }

        /// <summary>
        /// Gets a value indicating what color to use.
        /// </summary>
        public static Color DefaultMaterialColor
        {
            get
            {
                try
                {
                    var moduleSettings = SettingsUtils.Default;

                    var colorString = moduleSettings.GetSettings<PowerPreviewSettings>(PowerPreviewSettings.ModuleName).Properties.StlThumbnailColor.Value;

                    return (Color)ColorConverter.ConvertFromString(colorString);
                }
                catch (FileNotFoundException)
                {
                    // Couldn't read the settings.
                    // Assume default color value.
                    return Color.FromRgb(255, 201, 36);
                }
            }
        }
    }
}
