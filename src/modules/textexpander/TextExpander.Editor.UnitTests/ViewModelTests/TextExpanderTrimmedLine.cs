// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Linq;
using System.Xml.Linq;
using Microsoft.PowerToys.TextExpander;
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
            new(SnippetTokenKind.Text, "Hi "),
            new(SnippetTokenKind.Prompt, "First name"),
            new(SnippetTokenKind.Prompt, " "),
            new(SnippetTokenKind.Text, ", see "),
            new(SnippetTokenKind.Clipboard),
            new(SnippetTokenKind.LineBreak),
            new(SnippetTokenKind.Date, "10/18/2026"),
            new(SnippetTokenKind.Tab),
            new(SnippetTokenKind.Time, "04:02 PM"),
            new(SnippetTokenKind.Cursor),
        };

        private static readonly string[] Labels = { "First name", "Your answer", "Clipboard", "10/18/2026", "04:02 PM" };

        private static readonly string[] Glyphs = { "\uE70F", "\uE70F", "\uE77F", "\uE787", "\uE823" };

        [TestMethod]
        public void EveryBubbleKindProvidesItsGlyphAndLabel()
        {
            TextExpanderPreviewSegment[] bubbles = EveryKind.Where(segment => segment.IsBubble).ToArray();
            CollectionAssert.AreEqual(Glyphs, bubbles.Select(segment => TextExpanderSnippetPreview.ValueGlyph(segment.Kind)).ToArray());
            CollectionAssert.AreEqual(Labels, bubbles.Select(segment => TextExpanderSnippetPreview.ValueLabel(segment, Resource)).ToArray());
        }

        [TestMethod]
        public void BubbleElementsAreMarkedRawSoScreenReadersReadOnlyTheBlockName()
        {
            XDocument resources = RepositoryFiles.Xml(@"src\modules\textexpander\TextExpander.Editor\TextExpanderEditorXAML\App.xaml");
            foreach (string styleKey in new[] { "BubbleStyle", "CursorStyle" })
            {
                XElement style = resources.Descendants().Single(element => (string)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == styleKey);
                XElement setter = style.Elements().Single(element => (string)element.Attribute("Property") == "AutomationProperties.AccessibilityView");
                Assert.AreEqual("Raw", (string)setter.Attribute("Value"), styleKey);
            }
        }

        [TestMethod]
        public void IncreasingMaxLinesAllowsBubblesToRecoverAfterTrimFallback()
        {
            var fallback = new TextExpanderTrimFallback();
            Assert.IsTrue(fallback.OnTrimmed(isTrimmed: true, hasElements: true, width: 400, maxLines: 2));
            Assert.IsTrue(fallback.ShowsText);

            Assert.IsFalse(fallback.OnMaxLinesChanged(2), "Same MaxLines must not oscillate back to bubbles.");
            Assert.IsFalse(fallback.OnMaxLinesChanged(1), "Fewer MaxLines must stay in text-only fallback.");
            Assert.IsTrue(fallback.ShowsText);

            Assert.IsTrue(fallback.OnMaxLinesChanged(4), "More vertical room allows bubbles to be retried.");
            Assert.IsFalse(fallback.ShowsText);
        }

        private static string Resource(string key) => key switch
        {
            "TextExpander_PreviewClipboard" => "Clipboard",
            "TextExpander_PreviewPromptUnnamed" => "Your answer",
            _ => key,
        };
    }
}
