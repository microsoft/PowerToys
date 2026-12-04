// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Linq;
using System.Xml.Linq;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.UnitTests;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ViewModelTests
{
    /// <summary>
    /// WinUI draws an element that falls past a trimmed line's ellipsis at the start of the line, over the text.
    /// So a trimmed line is drawn all as text, with each bubble's icon and label in its place.
    /// </summary>
    [TestClass]
    public class TextExpanderTrimmedLine
    {
        private static readonly TextExpanderPreviewSegment[] EveryKind =
        {
            new(TextExpanderPreviewSegmentKind.Text, "Hi "),
            new(TextExpanderPreviewSegmentKind.Prompt, "First name"),
            new(TextExpanderPreviewSegmentKind.Prompt, " "),
            new(TextExpanderPreviewSegmentKind.Text, ", see "),
            new(TextExpanderPreviewSegmentKind.Clipboard),
            new(TextExpanderPreviewSegmentKind.LineBreak),
            new(TextExpanderPreviewSegmentKind.Date, "10/18/2026"),
            new(TextExpanderPreviewSegmentKind.Tab),
            new(TextExpanderPreviewSegmentKind.Time, "04:02 PM"),
            new(TextExpanderPreviewSegmentKind.Cursor),
        };

        private static readonly string[] Labels = { "First name", "Your answer", "Clipboard", "10/18/2026", "04:02 PM" };

        private static readonly string[] Glyphs = { "\uE70F", "\uE70F", "\uE77F", "\uE787", "\uE823" };

        [TestMethod]
        public void EveryBubbleKindProvidesItsGlyphAndLabel()
        {
            TextExpanderPreviewSegment[] bubbles = EveryKind.Where(segment => segment.IsBubble).ToArray();
            CollectionAssert.AreEqual(Glyphs, bubbles.Select(segment => TextExpanderInlines.ValueGlyph(segment.Kind)).ToArray());
            CollectionAssert.AreEqual(Labels, bubbles.Select(segment => TextExpanderInlines.ValueLabel(segment, Resource)).ToArray());
        }

        [TestMethod]
        public void BubbleElementsAreMarkedRawSoScreenReadersReadOnlyTheBlockName()
        {
            XDocument control = RepositoryFiles.Xml(@"src\modules\textexpander\TextExpander.Editor\TextExpanderEditorXAML\Controls\TextExpanderBubbleText.xaml");
            foreach (string styleKey in new[] { "BubbleStyle", "CursorStyle" })
            {
                XElement style = control.Descendants().Single(element => (string)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == styleKey);
                XElement setter = style.Elements().Single(element => (string)element.Attribute("Property") == "AutomationProperties.AccessibilityView");
                Assert.AreEqual("Raw", (string)setter.Attribute("Value"), styleKey);
            }
        }

        private static string Resource(string key) => key switch
        {
            "TextExpander_PreviewClipboard" => "Clipboard",
            "TextExpander_PreviewPromptUnnamed" => "Your answer",
            _ => key,
        };
    }
}
