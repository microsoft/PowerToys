// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    /// <summary>Builds and reads the prompt variables supported by the Text Expander engine.</summary>
    internal static class TextExpanderPromptToken
    {
        private const string RequiredPrefix = "{{prompt:";
        private const string OptionalPrefix = "{{prompt?:";
        private const string Closing = "}}";

        public static TextExpanderPromptValidationError Validate(string question)
        {
            question = question?.Trim() ?? string.Empty;
            if (question.Length == 0)
            {
                return TextExpanderPromptValidationError.QuestionRequired;
            }

            return question.Contains('}')
                ? TextExpanderPromptValidationError.InvalidQuestion
                : TextExpanderPromptValidationError.None;
        }

        public static string Build(string question, bool requireAnswer)
        {
            question = question?.Trim() ?? string.Empty;
            TextExpanderPromptValidationError error = Validate(question);
            if (error != TextExpanderPromptValidationError.None)
            {
                throw new ArgumentException("A prompt question must be non-empty and cannot contain a closing brace.", nameof(question));
            }

            return (requireAnswer ? RequiredPrefix : OptionalPrefix) + question + Closing;
        }

        public static bool TryParse(string token, out string question, out bool requireAnswer)
        {
            if (!string.IsNullOrEmpty(token))
            {
                IReadOnlyList<SnippetToken> tokens = SnippetTemplate.Parse(token);
                if (tokens.Count == 1 && tokens[0].Kind == SnippetTokenKind.Prompt)
                {
                    question = tokens[0].Value;
                    requireAnswer = tokens[0].Required;
                    return true;
                }
            }

            question = string.Empty;
            requireAnswer = true;
            return false;
        }

        public static bool TryFindAtSelection(string text, int selectionStart, int selectionEnd, out int tokenStart, out int tokenEnd)
        {
            if (TextExpanderTokenText.TryFindVariableAtSelection(text, selectionStart, selectionEnd, out tokenStart, out tokenEnd)
                && TryParse(text[tokenStart..tokenEnd], out _, out _))
            {
                return true;
            }

            tokenStart = 0;
            tokenEnd = 0;
            return false;
        }
    }
}
