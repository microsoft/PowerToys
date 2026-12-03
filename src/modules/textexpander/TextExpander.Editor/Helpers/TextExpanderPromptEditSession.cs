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
        private TextExpanderPromptEditSession(
            string originalText,
            int replaceStart,
            int replaceEnd,
            string originalToken,
            string question,
            bool requireAnswer,
            bool isNew)
        {
            OriginalText = originalText;
            ReplaceStart = replaceStart;
            ReplaceEnd = replaceEnd;
            OriginalToken = originalToken;
            Question = question;
            RequireAnswer = requireAnswer;
            IsNew = isNew;
        }

        public string OriginalText { get; }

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
                text[start..end],
                question,
                requireAnswer,
                isNew: false);
            return true;
        }

        public TextExpanderPromptEditDecision Resolve(string question, bool requireAnswer)
        {
            TextExpanderPromptValidationError error = TextExpanderPromptToken.Validate(question);
            if (error != TextExpanderPromptValidationError.None)
            {
                return new TextExpanderPromptEditDecision(
                    TextExpanderPromptEditDecisionKind.KeepOpen,
                    error,
                    OriginalToken);
            }

            if (!IsNew
                && string.Equals(question, Question, StringComparison.Ordinal)
                && requireAnswer == RequireAnswer)
            {
                return new TextExpanderPromptEditDecision(
                    TextExpanderPromptEditDecisionKind.Commit,
                    TextExpanderPromptValidationError.None,
                    OriginalToken);
            }

            string token = TextExpanderPromptToken.Build(question, requireAnswer);
            return new TextExpanderPromptEditDecision(
                TextExpanderPromptEditDecisionKind.Commit,
                TextExpanderPromptValidationError.None,
                token);
        }
    }
}
