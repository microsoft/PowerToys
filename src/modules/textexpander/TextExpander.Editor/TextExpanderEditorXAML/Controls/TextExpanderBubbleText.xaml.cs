// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Globalization;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.PowerToys.TextExpander.Editor.Controls
{
    /// <summary>
    /// Shows a snippet's text with a bubble for each value that is only known when it runs: the
    /// clipboard, an answer, or a date or time, shown as it is now. The snippet editor's preview
    /// and the snippet list both use it, so a bubble looks the same everywhere.
    /// </summary>
    public sealed partial class TextExpanderBubbleText : UserControl
    {
        public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
            nameof(Segments),
            typeof(object),
            typeof(TextExpanderBubbleText),
            new PropertyMetadata(null, (d, _) => ((TextExpanderBubbleText)d).OnSegmentsChanged()));

        private const char ThinSpace = (char)0x2009;
        private const char NonBreakingSpace = (char)0x00A0;

        private readonly TextExpanderTrimFallback _trimFallback = new();

        private bool _textOnlyWhenTrimmed;

        private bool _hasElements;

        public TextExpanderBubbleText()
        {
            InitializeComponent();
            Block.IsTextTrimmedChanged += (_, _) => CheckTrimmed();
            SizeChanged += (_, e) =>
            {
                if (_textOnlyWhenTrimmed && _trimFallback.OnWidthChanged(e.NewSize.Width))
                {
                    Render();
                }
            };
        }

        /// <summary>Gets or sets the text to show, as built by <see cref="TextExpanderSnippetPreview.Build"/>.</summary>
        public object Segments
        {
            get => GetValue(SegmentsProperty);
            set => SetValue(SegmentsProperty, value);
        }

        /// <summary>Gets or sets a value indicating whether the bubbles sit on the list's accent chip, in its colors.</summary>
        public bool OnAccent { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the text shows bubbles until WinUI trims it, and then shows as text
        /// (values as icon and label, the cursor as a character) until it has clearly more room; see
        /// <see cref="TextExpanderTrimFallback"/>.
        /// </summary>
        public bool TextOnlyWhenTrimmed
        {
            get => _textOnlyWhenTrimmed;
            set
            {
                if (_textOnlyWhenTrimmed == value)
                {
                    return;
                }

                _textOnlyWhenTrimmed = value;
                _trimFallback.Reset();
                if (Segments != null)
                {
                    Render();
                }
            }
        }

        public int MaxLines
        {
            get => Block.MaxLines;
            set => Block.MaxLines = value;
        }

        public TextTrimming TextTrimming
        {
            get => Block.TextTrimming;
            set => Block.TextTrimming = value;
        }

        public TextWrapping TextWrapping
        {
            get => Block.TextWrapping;
            set => Block.TextWrapping = value;
        }

        /// <summary>Describes a bubble for screen readers, for example "Clipboard, filled in when the snippet runs".</summary>
        public static string DescribeBubble(TextExpanderPreviewSegment segment)
        {
            var resourceLoader = ResourceLoaderInstance.ResourceLoader;
            return segment.Kind switch
            {
                TextExpanderPreviewSegmentKind.Clipboard => TextExpanderClipboardText.Description(segment.Clipboard, Resource),
                TextExpanderPreviewSegmentKind.Prompt => string.Format(CultureInfo.CurrentCulture, resourceLoader.GetString("TextExpander_PreviewPrompt_Description"), PromptLabel(segment)),
                TextExpanderPreviewSegmentKind.Cursor => resourceLoader.GetString("TextExpander_PreviewCursor_Description"),
                _ => string.Format(CultureInfo.CurrentCulture, resourceLoader.GetString("TextExpander_PreviewValue_Description"), segment.Value),
            };
        }

        private static string PromptLabel(TextExpanderPreviewSegment segment)
            => TextExpanderInlines.ValueLabel(segment, Resource);

        private static string Resource(string key) => ResourceLoaderInstance.ResourceLoader.GetString(key);

        private static FontFamily ThemeFont(string key, string fallback)
            => Application.Current.Resources.TryGetValue(key, out object value) && value is FontFamily font ? font : new FontFamily(fallback);

        private void OnSegmentsChanged()
        {
            // New content gets its bubbles back first.
            _trimFallback.Reset();

            // Screen readers don't reliably reach elements inside text, and the icons are characters that mean nothing
            // read aloud, so the text's name says what each bubble is.
            var segments = Segments as IReadOnlyList<TextExpanderPreviewSegment>;
            AutomationProperties.SetName(Block, segments == null ? string.Empty : TextExpanderSnippetPreview.Describe(segments, DescribeBubble));
            Render();
        }

        private void CheckTrimmed()
        {
            if (_textOnlyWhenTrimmed && _trimFallback.OnTrimmed(Block.IsTextTrimmed, _hasElements, ActualWidth))
            {
                Render();
            }
        }

        private void Render()
        {
            Block.Blocks.Clear();
            _hasElements = false;
            if (Segments is not IReadOnlyList<TextExpanderPreviewSegment> segments || segments.Count == 0)
            {
                return;
            }

            bool textOnly = _trimFallback.ShowsText;
            var paragraph = new Paragraph();
            foreach (TextExpanderPreviewSegment segment in segments)
            {
                switch (segment.Kind)
                {
                    case TextExpanderPreviewSegmentKind.Text:
                        paragraph.Inlines.Add(new Run { Text = segment.Value });
                        break;

                    case TextExpanderPreviewSegmentKind.LineBreak:
                        paragraph.Inlines.Add(new LineBreak());
                        break;

                    case TextExpanderPreviewSegmentKind.Tab:
                        paragraph.Inlines.Add(new Run { Text = "\t" });
                        break;

                    case TextExpanderPreviewSegmentKind.Cursor:
                        if (textOnly)
                        {
                            paragraph.Inlines.Add(CreateCursorText("|"));
                        }
                        else
                        {
                            paragraph.Inlines.Add(new InlineUIContainer { Child = CreateCursorMarker() });
                            _hasElements = true;
                        }

                        break;

                    default:
                        string glyph = TextExpanderInlines.ValueGlyph(segment.Kind);
                        string label = TextExpanderInlines.ValueLabel(segment, Resource);
                        if (textOnly)
                        {
                            // The bubble's icon and label, without its box. Thin spaces stand in for its margins.
                            paragraph.Inlines.Add(new Run { Text = ThinSpace + glyph, FontFamily = ThemeFont("SymbolThemeFontFamily", "Segoe Fluent Icons, Segoe MDL2 Assets") });
                            paragraph.Inlines.Add(new Run { Text = NonBreakingSpace + label + ThinSpace, FontFamily = ThemeFont("ContentControlThemeFontFamily", "Segoe UI Variable, Segoe UI") });
                        }
                        else
                        {
                            paragraph.Inlines.Add(new InlineUIContainer { Child = CreateBubble(glyph, label) });
                            _hasElements = true;
                        }

                        break;
                }
            }

            Block.Blocks.Add(paragraph);

            // A line already too narrow raises no trimmed change, so check once it's laid out.
            if (_textOnlyWhenTrimmed && _hasElements)
            {
                DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, CheckTrimmed);
            }
        }

        private Border CreateBubble(string glyph, string text)
        {
            string styles = OnAccent ? "AccentBubble" : "Bubble";
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            content.Children.Add(new FontIcon { Glyph = glyph, Style = (Style)Resources[styles + "IconStyle"] });
            content.Children.Add(new TextBlock { Text = text, Style = (Style)Resources[styles + "TextStyle"] });
            return new Border { Child = content, Style = (Style)Resources[styles + "Style"] };
        }

        private Border CreateCursorMarker()
            => new() { Style = (Style)Resources["CursorStyle"] };

        /// <summary>The cursor as a bar character in the cursor bar's accent color, which follows the theme.</summary>
        private Run CreateCursorText(string text)
        {
            var run = new Run { Text = text, FontFamily = ThemeFont("ContentControlThemeFontFamily", "Segoe UI Variable, Segoe UI"), FontWeight = FontWeights.SemiBold };
            BindingOperations.SetBinding(run, TextElement.ForegroundProperty, new Binding { Source = CursorTextColor, Path = new PropertyPath(nameof(Border.Background)) });
            return run;
        }
    }
}
