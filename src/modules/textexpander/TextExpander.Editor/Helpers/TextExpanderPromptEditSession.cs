// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    /// <summary>
    /// Holds a prompt edit apart from the flyout. Changes are committed directly to the replacement
    /// when the user confirms a valid question; cancelling leaves the replacement untouched.
    /// </summary>
    internal sealed class TextExpanderPromptEditSession
    {
        private readonly string _originalText;
        private readonly int _originalSelectionStart;
        private readonly int _originalSelectionEnd;

        private TextExpanderPromptEditSession(
            string originalText,
            int replaceStart,
            int replaceEnd,
            int originalSelectionStart,
            int originalSelectionEnd,
            string originalToken,
            string question,
            bool requireAnswer,
            bool isNew)
        {
            _originalText = originalText;
            ReplaceStart = replaceStart;
            ReplaceEnd = replaceEnd;
            _originalSelectionStart = originalSelectionStart;
            _originalSelectionEnd = originalSelectionEnd;
            OriginalToken = originalToken;
            Question = question;
            RequireAnswer = requireAnswer;
            IsNew = isNew;
        }

        public int ReplaceStart { get; }

        public int ReplaceEnd { get; }

        public string OriginalToken { get; }

        public string Question { get; }

        public bool RequireAnswer { get; }

        public bool IsNew { get; }

        /// <summary>Begins a new prompt at the selection, committing directly when confirmed.</summary>
        public static TextExpanderPromptEditSession BeginNew(string text, int selectionStart, int selectionEnd)
        {
            text ??= string.Empty;
            int normalizedStart = Math.Min(selectionStart, selectionEnd);
            int normalizedEnd = Math.Max(selectionStart, selectionEnd);
            (int start, int end) = TextExpanderTokenText.InsertionRange(text, normalizedStart, normalizedEnd);
            return new TextExpanderPromptEditSession(
                text,
                start,
                end,
                normalizedStart,
                normalizedEnd,
                originalToken: null,
                string.Empty,
                requireAnswer: true,
                isNew: true);
        }

        public static bool TryBeginExisting(string text, int selectionStart, int selectionEnd, out TextExpanderPromptEditSession session)
        {
            text ??= string.Empty;
            if (!TextExpanderPromptToken.TryFindAtSelection(text, selectionStart, selectionEnd, out int start, out int end)
                || !TextExpanderPromptToken.TryParse(text[start..end], out string question, out bool requireAnswer))
            {
                session = null;
                return false;
            }

            session = new TextExpanderPromptEditSession(
                text,
                start,
                end,
                start,
                end,
                text[start..end],
                question,
                requireAnswer,
                isNew: false);
            return true;
        }

        public TextExpanderPromptEditDecision Resolve(TextExpanderPromptEditCloseReason reason, string question, bool requireAnswer)
        {
            if (reason == TextExpanderPromptEditCloseReason.Cancel)
            {
                int cancelSelectionStart = IsNew ? _originalSelectionStart : ReplaceStart;
                int cancelSelectionEnd = IsNew ? _originalSelectionEnd : ReplaceEnd;
                return new TextExpanderPromptEditDecision(
                    TextExpanderPromptEditDecisionKind.Cancel,
                    TextExpanderPromptValidationError.None,
                    _originalText,
                    OriginalToken,
                    cancelSelectionStart,
                    cancelSelectionEnd,
                    ReplaceStart,
                    ReplaceEnd);
            }

            TextExpanderPromptValidationError error = TextExpanderPromptToken.Validate(question);
            if (error != TextExpanderPromptValidationError.None)
            {
                return new TextExpanderPromptEditDecision(
                    TextExpanderPromptEditDecisionKind.KeepOpen,
                    error,
                    _originalText,
                    OriginalToken,
                    ReplaceStart,
                    ReplaceEnd,
                    ReplaceStart,
                    ReplaceEnd);
            }

            if (!IsNew
                && string.Equals(question, Question, StringComparison.Ordinal)
                && requireAnswer == RequireAnswer)
            {
                return new TextExpanderPromptEditDecision(
                    TextExpanderPromptEditDecisionKind.Commit,
                    TextExpanderPromptValidationError.None,
                    _originalText,
                    OriginalToken,
                    ReplaceStart,
                    ReplaceEnd,
                    ReplaceStart,
                    ReplaceEnd);
            }

            string token = TextExpanderPromptToken.Build(question, requireAnswer);
            string text = Replace(_originalText, ReplaceStart, ReplaceEnd, token);
            int selectionStart = IsNew ? ReplaceStart + token.Length : ReplaceStart;
            int selectionEnd = IsNew ? selectionStart : ReplaceStart + token.Length;
            return new TextExpanderPromptEditDecision(
                TextExpanderPromptEditDecisionKind.Commit,
                TextExpanderPromptValidationError.None,
                text,
                token,
                selectionStart,
                selectionEnd,
                ReplaceStart,
                ReplaceStart + token.Length);
        }

        private static string Replace(string text, int start, int end, string replacement)
            => text[..start] + replacement + text[end..];
    }
}
