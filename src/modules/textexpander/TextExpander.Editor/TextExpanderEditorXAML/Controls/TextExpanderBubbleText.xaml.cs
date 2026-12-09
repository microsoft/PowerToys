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
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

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

        // Lazily resolved from App.xaml on first render (not in a static constructor, so static helpers like
        // DescribeBubble remain safe to call in unit tests without an active XAML Application).
        private static Style _bubbleStyle;
        private static Style _bubbleIconStyle;
        private static Style _bubbleTextStyle;
        private static Style _accentBubbleStyle;
        private static Style _accentBubbleIconStyle;
        private static Style _accentBubbleTextStyle;
        private static Style _cursorStyle;
        private static FontFamily _symbolFont;
        private static FontFamily _contentFont;
        private static AccessibilitySettings _accessibilitySettings;
        private static bool _resourcesLoaded;

        private readonly TextExpanderTrimFallback _trimFallback = new();

        private List<Run> _cursorRuns;
        private bool _textOnlyWhenTrimmed;
        private bool _hasElements;
        private bool _trimCheckQueued;

        public TextExpanderBubbleText()
        {
            InitializeComponent();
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
                if (value)
                {
                    Block.IsTextTrimmedChanged += Block_IsTextTrimmedChanged;
                    SizeChanged += Control_SizeChanged;
                    ActualThemeChanged += Control_ActualThemeChanged;
                }
                else
                {
                    Block.IsTextTrimmedChanged -= Block_IsTextTrimmedChanged;
                    SizeChanged -= Control_SizeChanged;
                    ActualThemeChanged -= Control_ActualThemeChanged;
                }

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
            set
            {
                if (Block.MaxLines == value)
                {
                    return;
                }

                Block.MaxLines = value;
                if (_textOnlyWhenTrimmed && _trimFallback.OnMaxLinesChanged(value))
                {
                    Render();
                }
            }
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
                SnippetTokenKind.Clipboard => TextExpanderClipboardText.Description(segment.Clipboard, Resource),
                SnippetTokenKind.Prompt => string.Format(
                    CultureInfo.CurrentCulture,
                    resourceLoader.GetString("TextExpander_PreviewPrompt_Description"),
                    TextExpanderSnippetPreview.ValueLabel(segment, Resource)),
                SnippetTokenKind.Cursor => resourceLoader.GetString("TextExpander_PreviewCursor_Description"),
                _ => string.Format(CultureInfo.CurrentCulture, resourceLoader.GetString("TextExpander_PreviewValue_Description"), segment.Value),
            };
        }

        private static string Resource(string key) => ResourceLoaderInstance.ResourceLoader.GetString(key);

        private static void EnsureResources()
        {
            if (_resourcesLoaded)
            {
                return;
            }

            ResourceDictionary resources = Application.Current.Resources;
            _bubbleStyle = (Style)resources["BubbleStyle"];
            _bubbleIconStyle = (Style)resources["BubbleIconStyle"];
            _bubbleTextStyle = (Style)resources["BubbleTextStyle"];
            _accentBubbleStyle = (Style)resources["AccentBubbleStyle"];
            _accentBubbleIconStyle = (Style)resources["AccentBubbleIconStyle"];
            _accentBubbleTextStyle = (Style)resources["AccentBubbleTextStyle"];
            _cursorStyle = (Style)resources["CursorStyle"];
            _symbolFont = ThemeFont(resources, "SymbolThemeFontFamily", "Segoe Fluent Icons, Segoe MDL2 Assets");
            _contentFont = ThemeFont(resources, "ContentControlThemeFontFamily", "Segoe UI Variable, Segoe UI");
            _accessibilitySettings = new AccessibilitySettings();
            _resourcesLoaded = true;
        }

        private static FontFamily ThemeFont(ResourceDictionary resources, string key, string fallback)
            => resources.TryGetValue(key, out object value) && value is FontFamily font ? font : new FontFamily(fallback);

        private static bool TryFindInThemeDictionaries(ResourceDictionary dictionary, string themeKey, string resourceKey, out Brush brush)
        {
            if (dictionary.ThemeDictionaries.TryGetValue(themeKey, out object themeObj)
                && themeObj is ResourceDictionary themeDict
                && themeDict.TryGetValue(resourceKey, out object value)
                && value is Brush found)
            {
                brush = found;
                return true;
            }

            for (int i = dictionary.MergedDictionaries.Count - 1; i >= 0; i--)
            {
                if (TryFindInThemeDictionaries(dictionary.MergedDictionaries[i], themeKey, resourceKey, out brush))
                {
                    return true;
                }
            }

            brush = null;
            return false;
        }

        private void Block_IsTextTrimmedChanged(RichTextBlock sender, IsTextTrimmedChangedEventArgs args) => CheckTrimmed();

        private void Control_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_textOnlyWhenTrimmed && _trimFallback.OnWidthChanged(e.NewSize.Width))
            {
                Render();
            }
        }

        private void Control_ActualThemeChanged(FrameworkElement sender, object args)
        {
            if (_cursorRuns is { Count: > 0 } runs)
            {
                Brush brush = ResolveCursorBrush();
                foreach (Run run in runs)
                {
                    run.Foreground = brush;
                }
            }
        }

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
            if (_textOnlyWhenTrimmed && _trimFallback.OnTrimmed(Block.IsTextTrimmed, _hasElements, ActualWidth, Block.MaxLines))
            {
                Render();
            }
        }

        private void Render()
        {
            Block.Blocks.Clear();
            _hasElements = false;
            _cursorRuns?.Clear();
            if (Segments is not IReadOnlyList<TextExpanderPreviewSegment> segments || segments.Count == 0)
            {
                return;
            }

            EnsureResources();
            bool textOnly = _trimFallback.ShowsText;
            var paragraph = new Paragraph();
            foreach (TextExpanderPreviewSegment segment in segments)
            {
                switch (segment.Kind)
                {
                    case SnippetTokenKind.Text:
                        paragraph.Inlines.Add(new Run { Text = segment.Value });
                        break;

                    case SnippetTokenKind.LineBreak:
                        paragraph.Inlines.Add(new LineBreak());
                        break;

                    case SnippetTokenKind.Tab:
                        paragraph.Inlines.Add(new Run { Text = "\t" });
                        break;

                    case SnippetTokenKind.Cursor:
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
                        string glyph = TextExpanderSnippetPreview.ValueGlyph(segment.Kind);
                        string label = TextExpanderSnippetPreview.ValueLabel(segment, Resource);
                        if (textOnly)
                        {
                            // The bubble's icon and label, without its box. Thin spaces stand in for its margins.
                            paragraph.Inlines.Add(new Run { Text = ThinSpace + glyph, FontFamily = _symbolFont });
                            paragraph.Inlines.Add(new Run { Text = NonBreakingSpace + label + ThinSpace, FontFamily = _contentFont });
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
            if (_textOnlyWhenTrimmed && _hasElements && !_trimCheckQueued && DispatcherQueue is { } queue)
            {
                _trimCheckQueued = true;
                if (!queue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    _trimCheckQueued = false;
                    CheckTrimmed();
                }))
                {
                    _trimCheckQueued = false;
                }
            }
        }

        private Border CreateBubble(string glyph, string text)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            content.Children.Add(new FontIcon { Glyph = glyph, Style = OnAccent ? _accentBubbleIconStyle : _bubbleIconStyle });
            content.Children.Add(new TextBlock { Text = text, Style = OnAccent ? _accentBubbleTextStyle : _bubbleTextStyle });
            return new Border { Child = content, Style = OnAccent ? _accentBubbleStyle : _bubbleStyle };
        }

        private static Border CreateCursorMarker() => new() { Style = _cursorStyle };

        /// <summary>The cursor as a bar character in the cursor bar's accent color, updated on theme changes.</summary>
        private Run CreateCursorText(string text)
        {
            var run = new Run
            {
                Text = text,
                FontFamily = _contentFont,
                FontWeight = FontWeights.SemiBold,
                Foreground = ResolveCursorBrush(),
            };
            (_cursorRuns ??= new List<Run>(1)).Add(run);
            return run;
        }

        private Brush ResolveCursorBrush()
        {
            string themeKey = _accessibilitySettings.HighContrast
                ? "HighContrast"
                : ActualTheme == ElementTheme.Light ? "Light" : "Default";
            if (TryFindInThemeDictionaries(Application.Current.Resources, themeKey, "AccentFillColorDefaultBrush", out Brush brush))
            {
                return brush;
            }

            return Application.Current.Resources.TryGetValue("AccentFillColorDefaultBrush", out object value) ? value as Brush : null;
        }
    }
}
