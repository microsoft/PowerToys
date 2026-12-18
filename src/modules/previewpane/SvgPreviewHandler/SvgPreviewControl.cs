// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Common;
using Common.Utilities;
using Microsoft.PowerToys.FilePreviewCommon;
using Microsoft.PowerToys.PreviewHandler.Svg.Telemetry.Events;
using Microsoft.PowerToys.Telemetry;
using SvgPreviewHandler;

namespace Microsoft.PowerToys.PreviewHandler.Svg
{
    /// <summary>
    /// Implementation of Control for Svg Preview Handler.
    /// </summary>
    public class SvgPreviewControl : FormHandlerControl
    {
        /// <summary>
        /// Settings class
        /// </summary>
        private readonly SvgPreviewHandler.Settings _settings = new();

        /// <summary>
        /// The SVG being previewed. It is kept so it can be rendered again at a new size when the preview is resized.
        /// </summary>
        private SvgImage? _image;

        /// <summary>
        /// Picture box control to display the rendered SVG.
        /// </summary>
        private PictureBox? _pictureBox;

        /// <summary>
        /// Text box to display the information about blocked elements from Svg.
        /// </summary>
        private RichTextBox? _textBox;

        /// <summary>
        /// Represent if a text box info bar is added for showing message.
        /// </summary>
        private bool _infoBarAdded;

        public SvgPreviewControl()
        {
            this.SetBackgroundColor(_settings.ThemeColor);
        }

        /// <summary>
        /// Start the preview on the Control.
        /// </summary>
        /// <param name="dataSource">Stream reference to access source file.</param>
        public override void DoPreview<T>(T dataSource)
        {
            if (global::PowerToys.GPOWrapper.GPOWrapper.GetConfiguredSvgPreviewEnabledValue() == global::PowerToys.GPOWrapper.GpoRuleConfigured.Disabled)
            {
                // GPO is disabling this utility. Show an error message instead.
                _infoBarAdded = true;
                AddTextBoxControl(Properties.Resource.GpoDisabledErrorText);
                Resize += FormResized;
                base.DoPreview(dataSource);

                return;
            }

            bool blocked = false;

            try
            {
                if (!(dataSource is string filePath))
                {
                    throw new ArgumentException($"{nameof(dataSource)} for {nameof(SvgPreviewControl)} must be a string but was a '{typeof(T)}'");
                }

                byte[] svgData = File.ReadAllBytes(filePath);

                using (var reader = new StreamReader(new MemoryStream(svgData)))
                {
                    blocked = SvgPreviewHandlerHelper.CheckBlockedElements(reader.ReadToEnd());
                }

                // External files are never loaded and scripts never run: only images embedded as data URLs are drawn.
                using var svgStream = new MemoryStream(svgData);
                _image = SvgImage.Load(svgStream);
            }
            catch (Exception ex)
            {
                PreviewError(ex, dataSource);
                return;
            }

            try
            {
                _infoBarAdded = false;

                // Add an info bar on top of the Preview if any blocked element is present.
                if (blocked)
                {
                    _infoBarAdded = true;
                    AddTextBoxControl(Properties.Resource.BlockedElementInfoText);
                }

                AddPictureBoxControl();
                Resize += FormResized;
                base.DoPreview(dataSource);
                try
                {
                    PowerToysTelemetry.Log.WriteEvent(new SvgFilePreviewed());
                }
                catch
                { // Should not crash if sending telemetry is failing. Ignore the exception.
                }
            }
            catch (Exception ex)
            {
                PreviewError(ex, dataSource);
            }
        }

        /// <inheritdoc/>
        public override void Unload()
        {
            ReleasePreview();
            base.Unload();
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ReleasePreview();
            }

            base.Dispose(disposing);
        }

        /// <summary>
        /// Gets the largest size to render the SVG at: the space available, but no larger than the SVG's own size at the current DPI.
        /// </summary>
        /// <param name="image">The SVG image.</param>
        /// <param name="available">The space available for the preview, in pixels.</param>
        /// <param name="dpi">The DPI of the display the preview is on.</param>
        /// <returns>The largest width and height to fit the SVG in.</returns>
        private static Size GetMaxRenderSize(SvgImage image, Size available, int dpi)
        {
            float scale = dpi / 96f;
            return new Size(
                Math.Clamp((int)MathF.Ceiling(image.Size.Width * scale), 1, available.Width),
                Math.Clamp((int)MathF.Ceiling(image.Size.Height * scale), 1, available.Height));
        }

        /// <summary>
        /// Occurs when RichtextBox is resized.
        /// </summary>
        /// <param name="sender">Reference to resized control.</param>
        /// <param name="e">Provides data for the ContentsResized event.</param>
        private void RTBContentsResized(object? sender, ContentsResizedEventArgs e)
        {
            if (sender is RichTextBox richTextBox)
            {
                richTextBox.Height = e.NewRectangle.Height + 5;
            }
        }

        /// <summary>
        /// Occurs when form is resized.
        /// </summary>
        /// <param name="sender">Reference to resized control.</param>
        /// <param name="e">Provides data for the resize event.</param>
        private void FormResized(object? sender, EventArgs e)
        {
            if (_infoBarAdded && _textBox != null)
            {
                _textBox.Width = Width;
            }
        }

        /// <summary>
        /// Adds a PictureBox Control to Control Collection, filling the space below the info bar.
        /// </summary>
        private void AddPictureBoxControl()
        {
            _pictureBox = new PictureBox();
            _pictureBox.Dock = DockStyle.Fill;
            _pictureBox.SizeMode = PictureBoxSizeMode.CenterImage;
            SvgPreviewBackground.Apply(_pictureBox, _settings, DeviceDpi);
            Controls.Add(_pictureBox);

            // Dock the picture box last so it fills the space the info bar leaves.
            _pictureBox.BringToFront();

            // Hook the events only now, so the layout passes above don't each render the SVG.
            _pictureBox.SizeChanged += PictureBoxSizeChanged;
            _pictureBox.DpiChangedAfterParent += PictureBoxDpiChanged;
            RenderPreview();
        }

        private void PictureBoxSizeChanged(object? sender, EventArgs e) => TryRenderPreview(rescaleBackground: false);

        /// <summary>
        /// Rescales the background and re-renders the SVG when the preview moves to a display with different scaling.
        /// </summary>
        private void PictureBoxDpiChanged(object? sender, EventArgs e) => TryRenderPreview(rescaleBackground: true);

        /// <summary>
        /// Renders the SVG again after the picture box changed, showing the error message if that fails.
        /// </summary>
        /// <param name="rescaleBackground">Whether to scale the background again for the picture box's current DPI.</param>
        private void TryRenderPreview(bool rescaleBackground)
        {
            try
            {
                if (rescaleBackground && _pictureBox != null)
                {
                    SvgPreviewBackground.Apply(_pictureBox, _settings, DeviceDpi);
                }

                RenderPreview();
            }
            catch (Exception ex)
            {
                PreviewError(ex, _image);
            }
        }

        /// <summary>
        /// Renders the SVG to fit the picture box, unless the current image already has the right size.
        /// </summary>
        private void RenderPreview()
        {
            if (_image == null || _pictureBox == null || _pictureBox.ClientSize.Width <= 0 || _pictureBox.ClientSize.Height <= 0)
            {
                return;
            }

            Size maxSize = GetMaxRenderSize(_image, _pictureBox.ClientSize, DeviceDpi);
            if (_pictureBox.Image?.Size == _image.GetFitSize(maxSize.Width, maxSize.Height))
            {
                return;
            }

            Image? previous = _pictureBox.Image;
            _pictureBox.Image = _image.Render(maxSize.Width, maxSize.Height);
            previous?.Dispose();
        }

        /// <summary>
        /// Adds a Text Box in Controls for showing information about blocked elements.
        /// </summary>
        /// <param name="message">Message to be displayed in textbox.</param>
        private void AddTextBoxControl(string message)
        {
            _textBox = new RichTextBox();
            _textBox.Text = message;
            _textBox.BackColor = Color.LightYellow;
            _textBox.Multiline = true;
            _textBox.Dock = DockStyle.Top;
            _textBox.ReadOnly = true;
            _textBox.ContentsResized += RTBContentsResized;
            _textBox.ScrollBars = RichTextBoxScrollBars.None;
            _textBox.BorderStyle = BorderStyle.None;
            Controls.Add(_textBox);
        }

        /// <summary>
        /// Called when an error occurs during preview.
        /// </summary>
        /// <param name="exception">The exception which occurred.</param>
        /// <param name="dataSource">Stream reference to access source file.</param>
        private void PreviewError<T>(Exception exception, T dataSource)
        {
            try
            {
                PowerToysTelemetry.Log.WriteEvent(new SvgFilePreviewError { Message = exception.Message });
            }
            catch
            { // Should not crash if sending telemetry is failing. Ignore the exception.
            }

            ReleasePreview();
            Controls.Clear();
            _infoBarAdded = true;
            AddTextBoxControl(Properties.Resource.SvgNotPreviewedError);
            base.DoPreview(dataSource);
        }

        /// <summary>
        /// Releases the SVG image and the rendered bitmaps.
        /// </summary>
        private void ReleasePreview()
        {
            if (_pictureBox != null)
            {
                _pictureBox.SizeChanged -= PictureBoxSizeChanged;
                _pictureBox.DpiChangedAfterParent -= PictureBoxDpiChanged;
                _pictureBox.Image?.Dispose();
                _pictureBox.Image = null;
                _pictureBox.BackgroundImage?.Dispose();
                _pictureBox.BackgroundImage = null;
                _pictureBox.Dispose();
                _pictureBox = null;
            }

            _image?.Dispose();
            _image = null;
        }
    }
}
