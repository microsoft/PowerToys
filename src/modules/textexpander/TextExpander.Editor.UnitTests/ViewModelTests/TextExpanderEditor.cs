// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.UnitTests;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.UI;
using Kind = Microsoft.PowerToys.TextExpander.Editor.Helpers.TextExpanderPreviewSegmentKind;
using Segment = Microsoft.PowerToys.TextExpander.Editor.Helpers.TextExpanderPreviewSegment;

namespace ViewModelTests
{
    /// <summary>The snippet editor's preview bubbles and the rules behind its replacement box.</summary>
    [TestClass]
    public class TextExpanderEditor
    {
        // A Saturday afternoon, so 12- and 24-hour formats differ.
        private static readonly DateTime Now = new(2026, 10, 17, 14, 5, 9);

        [TestMethod]
        public void PreviewShowsBubblesForValuesKnownOnlyWhenTheSnippetRuns()
        {
            AssertPreview(
                "Hi {{prompt:First name}},\n{{clipboard}}\tsee {{date}} at {{time}}$|$ then $|$",
                new Segment(Kind.Text, "Hi "),
                new Segment(Kind.Prompt, "First name"),
                new Segment(Kind.Text, ","),
                new Segment(Kind.LineBreak),
                new Segment(Kind.Clipboard),
                new Segment(Kind.Tab),
                new Segment(Kind.Text, "see "),
                new Segment(Kind.Date, "10/17/2026"),
                new Segment(Kind.Text, " at "),
                new Segment(Kind.Time, "2:05 PM"),
                new Segment(Kind.Cursor),
                new Segment(Kind.Text, " then $|$"));
        }

        [TestMethod]
        public void PreviewEvaluatesEveryDateFormLikeTheEngine()
        {
            AssertPreview(
                "{{isodate}}|{{datetime}}|{{date:dddd}}|{{date:%Y-%m-%d}}|{{date:d}}|{{date:}}",
                new Segment(Kind.Date, "2026-10-17"),
                new Segment(Kind.Text, "|"),
                new Segment(Kind.Date, "10/17/2026 2:05 PM"),
                new Segment(Kind.Text, "|"),
                new Segment(Kind.Date, "Saturday"),
                new Segment(Kind.Text, "|"),
                new Segment(Kind.Date, "2026-10-17"),
                new Segment(Kind.Text, "|"),
                new Segment(Kind.Date, "17"),
                new Segment(Kind.Text, "|"));
        }

        [TestMethod]
        public void PreviewShowsDatesAndTimesInTheUsersRegionalFormat()
        {
            using var culture = new CultureScope("de-DE");
            CollectionAssert.AreEqual(
                new[]
                {
                    new Segment(Kind.Date, "17.10.2026"),
                    new Segment(Kind.Text, " "),
                    new Segment(Kind.Time, "14:05"),
                    new Segment(Kind.Text, " "),
                    new Segment(Kind.Date, "Samstag, 10/17"),
                    new Segment(Kind.Text, " "),
                    new Segment(Kind.Date, "2026-10-17"),
                },
                TextExpanderSnippetPreview.Build("{{date}} {{time}} {{date:dddd, MM/dd}} {{isodate}}", Now).ToArray());
        }

        [TestMethod]
        public void PreviewLeavesUnknownBracesAndRealLineBreaksAsText()
        {
            AssertPreview(
                "{{dat}} {{prompt:open\r\nnext",
                new Segment(Kind.Text, "{{dat}} {{prompt:open"),
                new Segment(Kind.LineBreak),
                new Segment(Kind.Text, "next"));

            Assert.AreEqual(0, TextExpanderSnippetPreview.Build(string.Empty, Now).Count);
            Assert.IsFalse(TextExpanderSnippetPreview.HasBubbles(TextExpanderSnippetPreview.Build("plain $|$ text", Now)));
            Assert.IsTrue(TextExpanderSnippetPreview.HasBubbles(TextExpanderSnippetPreview.Build("{{clipboard}}", Now)));
        }

        [TestMethod]
        public void PreviewReadsEachValueOnceLikeTheEngine()
        {
            // The engine reads a snippet once, from the left, so each question is asked
            // separately and a placeholder inside a label is just part of the label.
            AssertPreview(
                "{{prompt:{{date}}}} {{prompt:Name}}{{prompt:Name}}",
                new Segment(Kind.Prompt, "{{date"),
                new Segment(Kind.Text, "}} "),
                new Segment(Kind.Prompt, "Name"),
                new Segment(Kind.Prompt, "Name"));

            // FUZZ-2 and QA-10: a value is never read again, so a date that prints "\n" or "$|$"
            // shows it as it is, and only the snippet's own marker places the cursor.
            AssertPreview(
                @"[{{date:\\n}}]" + "\n" + "{{date:'$|$'}} $|$",
                new Segment(Kind.Text, "["),
                new Segment(Kind.Date, @"\n"),
                new Segment(Kind.Text, "]"),
                new Segment(Kind.LineBreak),
                new Segment(Kind.Date, "$|$"),
                new Segment(Kind.Text, " "),
                new Segment(Kind.Cursor));
        }

        [TestMethod]
        public void PreviewOfALongSnippetCostsAboutAsMuchAsReadingIt()
        {
            // PERF-3: 100 KB with 6,000 values used to allocate about 935 MB per keystroke.
            string replacement = string.Concat(Enumerable.Repeat("Dear {{prompt:Name}}, on {{date}} at {{time}}\n", 2000));
            Assert.IsTrue(replacement.Length > 90_000);
            _ = TextExpanderSnippetPreview.Build("warm {{date}} up", Now);

            long before = GC.GetAllocatedBytesForCurrentThread();
            IReadOnlyList<Segment> segments = TextExpanderSnippetPreview.Build(replacement, Now);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.AreEqual(2000 * 7, segments.Count);
            Assert.IsTrue(allocated < 10_000_000, $"{allocated} bytes for {replacement.Length} characters");
        }

        [TestMethod]
        public void PreviewDescriptionPutsEachBubbleWhereItIs()
        {
            IReadOnlyList<Segment> segments = TextExpanderSnippetPreview.Build("Hi {{prompt:Name}}!{{clipboard}}ok", Now);
            Assert.AreEqual(
                "Hi (Prompt Name)! (Clipboard ) ok",
                TextExpanderSnippetPreview.Describe(segments, segment => segment.Kind + " " + segment.Value));
        }

        [TestMethod]
        public void VariablesAreTheEngineVariablesAndOnlyTheFirstCursorMarker()
        {
            const string text = "a {{date}} {{dat}} {{prompt:Name}} {{prompt?:Note}} $|$ {{clipboard}} $|$ {{date:dd}}";
            (int Start, int End)[] expected =
            {
                Range(text, "{{date}}"),
                Range(text, "{{prompt:Name}}"),
                Range(text, "{{prompt?:Note}}"),
                Range(text, "$|$"),
                Range(text, "{{clipboard}}"),
                Range(text, "{{date:dd}}"),
            };

            CollectionAssert.AreEqual(expected, TextExpanderTokenText.FindVariables(text).ToArray());
        }

        [TestMethod]
        public void BackspaceAndDeleteRemoveANeighbouringVariableWhole()
        {
            const string text = "Hi {{clipboard}}!";
            (int Start, int End) clipboard = Range(text, "{{clipboard}}");

            Assert.AreEqual(clipboard, TextExpanderTokenText.VariableToDelete(text, clipboard.End, backward: true));
            Assert.AreEqual(clipboard, TextExpanderTokenText.VariableToDelete(text, clipboard.Start, backward: false));

            // Anywhere else the keys act as usual.
            Assert.IsNull(TextExpanderTokenText.VariableToDelete(text, clipboard.Start, backward: true));
            Assert.IsNull(TextExpanderTokenText.VariableToDelete(text, clipboard.End, backward: false));
            Assert.IsNull(TextExpanderTokenText.VariableToDelete(text, clipboard.End - 1, backward: true));
        }

        [TestMethod]
        public void AClickInsideAVariableFindsItButItsEdgesDoNot()
        {
            const string text = "x {{prompt:Name}} y";
            (int Start, int End) prompt = Range(text, "{{prompt:Name}}");

            Assert.AreEqual(prompt, TextExpanderTokenText.VariableAround(text, prompt.Start + 1));
            Assert.AreEqual(prompt, TextExpanderTokenText.VariableAround(text, prompt.End - 1));
            Assert.IsNull(TextExpanderTokenText.VariableAround(text, prompt.Start));
            Assert.IsNull(TextExpanderTokenText.VariableAround(text, prompt.End));
        }

        [TestMethod]
        public void InsertedCustomDateSelectsItsFormatAndOtherVariablesPlaceCaretAfter()
        {
            Assert.AreEqual((7, 4), TextExpanderTokenText.SelectionAfterInsert("{{date:dddd}}", 0));
            Assert.AreEqual((12, 4), TextExpanderTokenText.SelectionAfterInsert("{{date:dddd}}", 5));
            Assert.AreEqual((21, 0), TextExpanderTokenText.SelectionAfterInsert("{{prompt:Label}}", 5));
            Assert.AreEqual((16, 0), TextExpanderTokenText.SelectionAfterInsert("{{clipboard}}", 3));
            Assert.AreEqual((3, 0), TextExpanderTokenText.SelectionAfterInsert("$|$", 0));
        }

        [TestMethod]
        public void InsertVariableNeverLandsInsideAnotherVariable()
        {
            const string text = "Today is {{date:dddd}}, hi";
            (int Start, int End) date = Range(text, "{{date:dddd}}");

            // Right after inserting a custom date its format is selected; a second variable goes after it.
            (int Start, int Length) format = TextExpanderTokenText.SelectionAfterInsert("{{date:dddd}}", date.Start);
            Assert.AreEqual((date.End, date.End), TextExpanderTokenText.InsertionRange(text, format.Start, format.Start + format.Length));
            Assert.AreEqual((date.End, date.End), TextExpanderTokenText.InsertionRange(text, date.Start + 3, date.Start + 3));

            // Otherwise it replaces the selection.
            Assert.AreEqual((0, 5), TextExpanderTokenText.InsertionRange(text, 0, 5));
            Assert.AreEqual((date.End, date.End), TextExpanderTokenText.InsertionRange(text, date.End, date.End));
        }

        [TestMethod]
        public void CursorInsertionIsAvailableOnceAndRejectsRepeatedActivation()
        {
            const string text = "Before  after";
            const string cursor = "$|$";
            Assert.IsTrue(TextExpanderTokenText.CanInsertVariable(text, cursor));
            (int start, int end, int selectionStart, int selectionEnd) = TextExpanderTokenText.PlanInsert(text, 7, 7, cursor, selectEditablePart: true).Value;
            string replacement = text[..start] + cursor + text[end..];
            Assert.AreEqual("Before $|$ after", replacement);
            Assert.AreEqual(10, selectionStart);
            Assert.AreEqual(selectionStart, selectionEnd);

            Assert.IsFalse(TextExpanderTokenText.CanInsertVariable(replacement, cursor));
            Assert.IsNull(TextExpanderTokenText.PlanInsert(replacement, selectionStart, selectionEnd, cursor, selectEditablePart: true));
            Assert.IsNull(TextExpanderTokenText.PlanInsert(replacement, 7, 7, cursor, selectEditablePart: false), "A stale captured selection cannot insert a second marker.");
            Assert.IsNull(TextExpanderTokenText.PlanInsert(replacement, 0, replacement.Length, cursor, selectEditablePart: true), "Even selecting existing text must not bypass the unavailable menu item.");
        }

        [TestMethod]
        [DataRow("$|$")]
        [DataRow("Existing $|$ snippet")]
        [DataRow("Pasted $|$ and $|$")]
        [DataRow("{{prompt:Label $|$}}")]
        public void CursorAvailabilityReadsTheCurrentReplacement(string replacement)
        {
            Assert.IsFalse(TextExpanderTokenText.CanInsertVariable(replacement, "$|$"));
            Assert.IsNull(TextExpanderTokenText.PlanInsert(replacement, 0, 0, "$|$", selectEditablePart: true));

            foreach (string variable in new[] { "{{date}}", "{{time}}", "{{datetime}}", "{{isodate}}", "{{date:dddd}}", "{{clipboard}}", "{{prompt:Label}}" })
            {
                Assert.IsTrue(TextExpanderTokenText.CanInsertVariable(replacement, variable));
                Assert.IsNotNull(TextExpanderTokenText.PlanInsert(replacement, 0, 0, variable, selectEditablePart: true));
            }
        }

        [TestMethod]
        public void CursorAvailabilityFollowsTypingPastingRemovalAndUndo()
        {
            string replacement = "Text $|";
            Assert.IsTrue(TextExpanderTokenText.CanInsertVariable(replacement, "$|$"));
            replacement += "$";
            Assert.IsFalse(TextExpanderTokenText.CanInsertVariable(replacement, "$|$"));
            replacement = replacement[..^3];
            Assert.IsTrue(TextExpanderTokenText.CanInsertVariable(replacement, "$|$"));
            Assert.IsNotNull(TextExpanderTokenText.PlanInsert(replacement, 0, 0, "$|$", selectEditablePart: true));
            replacement += "$|$";
            Assert.IsFalse(TextExpanderTokenText.CanInsertVariable(replacement, "$|$"), "Pasting or undoing removal makes the item unavailable again.");
        }

        [TestMethod]
        public void PromptTokensBuildAndParseExactly()
        {
            Assert.IsTrue(TextExpanderPromptToken.TryBuild(" Question ", requireAnswer: true, out string requiredToken, out TextExpanderPromptValidationError error));
            Assert.AreEqual("{{prompt:Question}}", requiredToken);
            Assert.AreEqual(TextExpanderPromptValidationError.None, error);

            Assert.IsTrue(TextExpanderPromptToken.TryBuild("Question", requireAnswer: false, out string optionalToken, out error));
            Assert.AreEqual("{{prompt?:Question}}", optionalToken);
            Assert.AreEqual(TextExpanderPromptValidationError.None, error);

            Assert.IsFalse(TextExpanderPromptToken.TryBuild(string.Empty, requireAnswer: true, out string emptyToken, out error));
            Assert.IsNull(emptyToken);
            Assert.AreEqual(TextExpanderPromptValidationError.QuestionRequired, error);

            Assert.IsFalse(TextExpanderPromptToken.TryBuild("Bad } question", requireAnswer: true, out string invalidToken, out error));
            Assert.IsNull(invalidToken);
            Assert.AreEqual(TextExpanderPromptValidationError.InvalidQuestion, error);

            Assert.IsTrue(TextExpanderPromptToken.TryParse("{{prompt:Question}}", out string requiredQuestion, out bool required));
            Assert.AreEqual("Question", requiredQuestion);
            Assert.IsTrue(required);

            Assert.IsTrue(TextExpanderPromptToken.TryParse("{{prompt?:Anything?}}", out string optionalQuestion, out bool optionalRequired));
            Assert.AreEqual("Anything?", optionalQuestion);
            Assert.IsFalse(optionalRequired);

            Assert.IsTrue(TextExpanderPromptToken.TryParse("{{prompt:  Keep these spaces  }}", out string spacedQuestion, out bool spacedRequired));
            Assert.AreEqual("  Keep these spaces  ", spacedQuestion);
            Assert.IsTrue(spacedRequired);

            Assert.IsFalse(TextExpanderPromptToken.TryParse("before {{prompt:Question}}", out _, out _));
            Assert.IsFalse(TextExpanderPromptToken.TryParse("{{prompt:Question}more}}", out _, out _));
            Assert.AreEqual(TextExpanderPromptValidationError.QuestionRequired, TextExpanderPromptToken.Validate(" "));
            Assert.AreEqual(TextExpanderPromptValidationError.InvalidQuestion, TextExpanderPromptToken.Validate("Bad } question"));

            const string text = "Before {{prompt:Question}} after";
            (int Start, int End) range = Range(text, "{{prompt:Question}}");
            Assert.AreEqual(range, TextExpanderTokenText.VariableAtSelection(text, range.Start, range.End));
            Assert.AreEqual(range, TextExpanderTokenText.VariableAtSelection(text, range.End, range.Start));
            Assert.AreEqual(range, TextExpanderTokenText.VariableAtSelection(text, range.Start + 2, range.Start + 2));
            Assert.IsNull(TextExpanderTokenText.VariableAtSelection(text, range.End, range.End));
        }

        [TestMethod]
        public void NewPromptStartsAtTheCaretOrReplacesTheSelection()
        {
            Assert.IsTrue(TextExpanderPromptToken.TryBuild("Ticket number", requireAnswer: true, out string token, out _));
            Assert.AreEqual("{{prompt:Ticket number}}", token);

            (int start, int end) = TextExpanderTokenText.InsertionRange("Hello ", 6, 6);
            Assert.AreEqual((6, 6), (start, end));
            Assert.AreEqual("Hello {{prompt:Ticket number}}", "Hello "[..start] + token + "Hello "[end..]);

            (start, end) = TextExpanderTokenText.InsertionRange("Hello name!", 10, 6);
            Assert.AreEqual((6, 10), (start, end));
            Assert.AreEqual("Hello {{prompt:Ticket number}}!", "Hello name!"[..start] + token + "Hello name!"[end..]);

            // A selection inside another variable is preserved and the new prompt goes after it.
            const string existing = "Hi {{clipboard}} there";
            (int Start, int End) clipboard = Range(existing, "{{clipboard}}");
            (start, end) = TextExpanderTokenText.InsertionRange(existing, clipboard.Start + 2, clipboard.End - 2);
            Assert.AreEqual((clipboard.End, clipboard.End), (start, end));
            Assert.AreEqual("Hi {{clipboard}}{{prompt:Ticket number}} there", existing[..start] + token + existing[end..]);
        }

        [TestMethod]
        public void CompletedNewPromptIsOneUndoStep()
        {
            const string original = "Hi ";
            Assert.IsTrue(TextExpanderPromptToken.TryBuild("Name", requireAnswer: true, out string token, out _));
            (int start, int end, int selectionStart, int selectionEnd) = TextExpanderTokenText.PlanInsert(original, original.Length, original.Length, token, selectEditablePart: false).Value;
            Assert.AreEqual((original.Length + token.Length, original.Length + token.Length), (selectionStart, selectionEnd));

            var history = new TextExpanderEditHistory(original);
            history.Record(original[..start] + token + original[end..]);

            Assert.IsTrue(history.TryUndo(out string undone, out _, out _));
            Assert.AreEqual(original, undone);
            Assert.IsFalse(history.CanUndo);
        }

        [TestMethod]
        public void EditorLineBreaksBecomeTheNewlinesSnippetsUse()
        {
            // RichEdit ends each paragraph with \r, and the story with one more nobody typed.
            Assert.AreEqual("one\ntwo", TextExpanderTokenText.FromEditor("one\rtwo\r", 8));
            Assert.AreEqual("one\n", TextExpanderTokenText.FromEditor("one\r\r", 5));
            Assert.AreEqual("one\ntwo", TextExpanderTokenText.FromEditor("one\rtwo", 8));
            Assert.AreEqual(string.Empty, TextExpanderTokenText.FromEditor("\r", 1));

            Assert.AreEqual("a\rb\rc\rd", TextExpanderTokenText.ToEditor("a\r\nb\nc\rd"));
            Assert.AreEqual("a\nb\nc\nd", TextExpanderTokenText.FromEditor(TextExpanderTokenText.ToEditor("a\r\nb\nc\rd") + "\r", 8));
        }

        [TestMethod]
        public void UndoStepsBackAWordAtATime()
        {
            var history = new TextExpanderEditHistory();
            Type(history, string.Empty, "hello world");

            Assert.IsTrue(history.TryUndo(out string text, out int start, out int end));
            Assert.AreEqual("hello ", text);
            Assert.AreEqual((6, 6), (start, end));

            Assert.IsTrue(history.TryUndo(out text, out start, out end));
            Assert.AreEqual(string.Empty, text);
            Assert.AreEqual((0, 0), (start, end));
            Assert.IsFalse(history.CanUndo);

            Assert.IsTrue(history.TryRedo(out text, out start, out end));
            Assert.AreEqual("hello ", text);
            Assert.AreEqual((6, 6), (start, end));
            Assert.IsTrue(history.TryRedo(out text, out _, out _));
            Assert.AreEqual("hello world", text);
            Assert.IsFalse(history.CanRedo);
        }

        [TestMethod]
        public void UndoPutsBackARunOfBackspacesAndSelectsIt()
        {
            var history = new TextExpanderEditHistory("hello");
            history.Record("hell");
            history.Record("hel");
            history.Record("he");

            Assert.IsTrue(history.TryUndo(out string text, out int start, out int end));
            Assert.AreEqual("hello", text);
            Assert.AreEqual((2, 5), (start, end));
            Assert.IsFalse(history.CanUndo);
        }

        [TestMethod]
        public void PastesAndVariablesAreSeparateStepsAndANewChangeClearsRedo()
        {
            var history = new TextExpanderEditHistory();
            Type(history, string.Empty, "ab");
            history.Record("ab{{clipboard}}");
            history.EndRun();
            history.Record("ab{{clipboard}}c");

            Assert.IsTrue(history.TryUndo(out string text, out _, out _));
            Assert.AreEqual("ab{{clipboard}}", text);
            Assert.IsTrue(history.TryUndo(out text, out int start, out int end));
            Assert.AreEqual("ab", text);
            Assert.AreEqual((2, 2), (start, end));

            history.Record("abX");
            Assert.IsFalse(history.CanRedo);
            Assert.IsTrue(history.TryUndo(out text, out _, out _));
            Assert.AreEqual("ab", text);
        }

        [TestMethod]
        public void UndoKeepsFewerStepsOfLongTexts()
        {
            // About 4 million characters are kept, so ten pastes into a million-character text leave two steps.
            string text = new('a', 1_000_000);
            var history = new TextExpanderEditHistory(text);
            for (int paste = 0; paste < 10; paste++)
            {
                text += "xy";
                history.Record(text);
            }

            int undos = 0;
            while (history.TryUndo(out _, out _, out _))
            {
                undos++;
            }

            Assert.AreEqual(2, undos);
            Assert.AreEqual(1_000_016, history.Current.Length);
        }

        [TestMethod]
        public void PlainTextUsesTheBoxTextColorNeverTheAutomaticColor()
        {
            // Stand-ins for TextConstants.AutoColor and UndefinedColor, which need the WinUI runtime.
            Color automatic = Rgb(0, 0, 0, alpha: 0);
            Color undefined = Rgb(1, 2, 3, alpha: 0);
            Color white = Rgb(255, 255, 255);
            Color lightThemeText = Rgb(0, 0, 0, alpha: 0xE4);

            // The box's own text color for its theme and state, as XAML keeps it on the document.
            Assert.AreEqual(white, TextExpanderEditorColors.PlainText(white, automatic, undefined, lightThemeText));
            Assert.AreEqual(Rgb(0, 0, 0), TextExpanderEditorColors.PlainText(lightThemeText, automatic, undefined, white), "Made opaque; XAML applies the opacity.");

            // RichEdit's automatic color is the Win32 window text color, black in dark mode too.
            Assert.AreEqual(white, TextExpanderEditorColors.PlainText(automatic, automatic, undefined, white));
            Assert.AreEqual(white, TextExpanderEditorColors.PlainText(undefined, automatic, undefined, white));
            Assert.AreEqual(white, TextExpanderEditorColors.PlainText(Rgb(9, 9, 9, alpha: 0), automatic, undefined, white));
        }

        [TestMethod]
        public void VariablesGetAccentTextOnAFaintTintAndNothingInHighContrast()
        {
            // Dark theme: accent text over a translucent box over the dialog.
            (Color Text, Color Background)? dark = TextExpanderEditorColors.Variables(false, Rgb(153, 235, 255), Rgb(30, 30, 30, alpha: 179), Rgb(32, 32, 32));
            Assert.AreEqual(Rgb(153, 235, 255), dark.Value.Text);
            Assert.AreEqual(Rgb(48, 60, 62), dark.Value.Background);

            (Color Text, Color Background)? light = TextExpanderEditorColors.Variables(false, Rgb(0, 62, 146), Rgb(255, 255, 255), Rgb(243, 243, 243));
            Assert.AreEqual(Rgb(0, 62, 146), light.Value.Text);
            Assert.AreEqual(Rgb(219, 228, 240), light.Value.Background);

            Assert.IsNull(TextExpanderEditorColors.Variables(true, Rgb(153, 235, 255), Rgb(30, 30, 30), Rgb(32, 32, 32)), "High contrast keeps the system colors.");

            // QA-25: without colors of their own, variables are underlined so they still stand out.
            Assert.IsTrue(TextExpanderEditorColors.UnderlinesVariables(TextExpanderEditorColors.Variables(true, Rgb(153, 235, 255), Rgb(30, 30, 30), Rgb(32, 32, 32))));
            Assert.IsFalse(TextExpanderEditorColors.UnderlinesVariables(dark));
            Assert.IsFalse(TextExpanderEditorColors.UnderlinesVariables(light));
        }

        [TestMethod]
        public void SnippetDialogContentWidthStaysWithinFrameBounds()
        {
            Assert.AreEqual(758, TextExpanderSnippetDialogSize.MaxContentWidth);
            Assert.AreEqual(758, TextExpanderSnippetDialogSize.ContentWidth(1920));
            Assert.AreEqual(504, TextExpanderSnippetDialogSize.ContentWidth(600));
            Assert.AreEqual(320, TextExpanderSnippetDialogSize.ContentWidth(300));
        }

        private static Color Rgb(byte r, byte g, byte b, byte alpha = 255) => new() { A = alpha, R = r, G = g, B = b };

        private static (int Start, int End) Range(string text, string part)
        {
            int start = text.IndexOf(part, StringComparison.Ordinal);
            return (start, start + part.Length);
        }

        private static void Type(TextExpanderEditHistory history, string before, string typed)
        {
            string text = before;
            foreach (char character in typed)
            {
                text += character;
                history.Record(text);
            }
        }

        private static void AssertPreview(string replacement, params Segment[] expected)
        {
            using var culture = new CultureScope("en-US");
            CollectionAssert.AreEqual(expected, TextExpanderSnippetPreview.Build(replacement, Now).ToArray());
        }
    }
}
