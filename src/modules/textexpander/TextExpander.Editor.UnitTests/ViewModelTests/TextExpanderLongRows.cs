// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Microsoft.PowerToys.TextExpander;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.UnitTests;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ViewModelTests
{
    /// <summary>
    /// Rows too long for their lines. The chip keeps its bubbles and cursor bar while its lines fit, and shows as
    /// text once WinUI trims one, since an element past the ellipsis is drawn over the start of the line.
    /// </summary>
    [TestClass]
    public class TextExpanderLongRows
    {
        private const string LongCursorLine = "Thanks for the update on the quarterly planning review. I will follow up with the full notes, the decisions we made and the action items $|$ by Friday afternoon.";

        private const string LongQuestions = "{{prompt:Name of the customer's primary contact person}}, {{prompt:Their direct phone number}}, {{prompt:Preferred meeting time and time zone}}";

        private static readonly DateTime Now = new(2026, 10, 18, 16, 2, 9);

        private static readonly string[] Questions = { "Name of the customer's primary contact person", "Their direct phone number", "Preferred meeting time and time zone" };

        private static readonly Dictionary<string, string> Templates = new()
        {
            ["TextExpander_Row_AsksThenInserts"] = "asks {0} then inserts",
            ["TextExpander_Row_SpokenPrompt"] = "asks for {0}",
            ["TextExpander_Row_SpokenCursor"] = "cursor",
            ["TextExpander_Row_AutomationName"] = "{0}: {1}",
        };

        [TestMethod]
        public void ALongChipWithTheCursorKeepsTheCursorSegmentAndText()
        {
            TextExpanderRowDescription row = Describe("!zlong", LongCursorLine);

            Assert.AreEqual(1, row.Chip.Count(segment => segment.Kind == TextExpanderPreviewSegmentKind.Cursor));
            Assert.AreEqual(
                LongCursorLine.Replace("$|$", "|", StringComparison.Ordinal),
                string.Concat(row.Chip.Select(segment => segment.Kind == TextExpanderPreviewSegmentKind.Cursor ? "|" : segment.Value)));
        }

        [TestMethod]
        public void ALongChipWithQuestionsKeepsEachQuestionLabelAndSpokenName()
        {
            TextExpanderRowDescription row = Describe("!zasks", LongQuestions);
            CollectionAssert.AreEqual(
                Questions,
                row.Chip.Where(segment => segment.IsBubble).Select(segment => TextExpanderInlines.ValueLabel(segment, Resource)).ToArray());

            // The row's name reads every question, however the chip is drawn.
            foreach (string question in Questions)
            {
                StringAssert.Contains(row.AutomationName, "asks for " + question);
            }
        }

        [TestMethod]
        public void ATrimmedLineShowsAsTextOnlyWhenItHasElements()
        {
            var fallback = new TextExpanderTrimFallback();
            Assert.IsFalse(fallback.ShowsText);

            Assert.IsFalse(fallback.OnTrimmed(isTrimmed: false, hasElements: true, width: 400), "It fits.");
            Assert.IsFalse(fallback.OnTrimmed(isTrimmed: true, hasElements: false, width: 400), "Plain text trims safely.");
            Assert.IsFalse(fallback.ShowsText);

            Assert.IsTrue(fallback.OnTrimmed(isTrimmed: true, hasElements: true, width: 400));
            Assert.IsTrue(fallback.ShowsText);

            // Drawn as text it may fit, or still be trimmed; either way it stays text.
            Assert.IsFalse(fallback.OnTrimmed(isTrimmed: false, hasElements: false, width: 400));
            Assert.IsFalse(fallback.OnTrimmed(isTrimmed: true, hasElements: false, width: 400));
            Assert.IsTrue(fallback.ShowsText);
        }

        [TestMethod]
        public void ATextLineTriesItsBubblesAgainOnlyWithClearlyMoreRoom()
        {
            var fallback = new TextExpanderTrimFallback();
            fallback.OnTrimmed(isTrimmed: true, hasElements: true, width: 400);

            Assert.IsFalse(fallback.OnWidthChanged(300));
            Assert.IsFalse(fallback.OnWidthChanged(400 + TextExpanderTrimFallback.RetryWidthStep - 1));
            Assert.IsTrue(fallback.ShowsText);

            Assert.IsTrue(fallback.OnWidthChanged(400 + TextExpanderTrimFallback.RetryWidthStep));
            Assert.IsFalse(fallback.ShowsText);

            // New content starts with its bubbles.
            fallback.OnTrimmed(isTrimmed: true, hasElements: true, width: 500);
            fallback.Reset();
            Assert.IsFalse(fallback.ShowsText);
        }

        [TestMethod]
        public void EveryTrimmedLineKeepsElementsAwayFromTheEllipsis()
        {
            // The chip shows three lines at most, each trimmed at the row's end.
            XElement chip = RepositoryFiles.SnippetList().Descendants().Single(element => element.Name.LocalName == "TextExpanderBubbleText" && element.Attribute("TextTrimming") != null);
            Assert.AreEqual("{x:Bind ChipSegments, Mode=OneWay}", (string)chip.Attribute("Segments"));
            Assert.AreEqual("3", (string)chip.Attribute("MaxLines"));
            Assert.AreEqual("NoWrap", (string)chip.Attribute("TextWrapping"));
            Assert.AreEqual("True", (string)chip.Attribute("TextOnlyWhenTrimmed"));

            // The dialog's preview ends on a whole line, the last one trimmed when more follow, and shows only the lines
            // the dialog has room for, so its scrolling doesn't cut one in half either (V3-09).
            XDocument page = RepositoryFiles.Xml(RepositoryFiles.EditorPage);
            XElement preview = RepositoryFiles.WithName(page, "SnippetPreviewText");
            Assert.IsNotNull(preview.Attribute("MaxLines"));
            Assert.AreEqual("True", (string)preview.Attribute("TextOnlyWhenTrimmed"));
            Assert.AreEqual("SnippetDialogLayout_SizeChanged", (string)RepositoryFiles.WithName(page, "SnippetDialogScroller").Attribute("SizeChanged"));
            Assert.AreEqual("SnippetDialogLayout_SizeChanged", (string)RepositoryFiles.WithName(page, "SnippetDialogContent").Attribute("SizeChanged"));
        }

        private static TextExpanderRowDescription Describe(string trigger, string replacement)
            => TextExpanderRowDescriber.Describe(trigger, replacement, false, TriggerIndex.Build(new[] { trigger }), false, Now, Resource);

        private static string Resource(string key) => Templates.TryGetValue(key, out string value) ? value : key;
    }
}
