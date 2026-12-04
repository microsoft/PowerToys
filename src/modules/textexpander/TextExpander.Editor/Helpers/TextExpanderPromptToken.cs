// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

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

        public static bool TryBuild(string question, bool requireAnswer, out string token, out TextExpanderPromptValidationError error)
        {
            string trimmed = question?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                token = null;
                error = TextExpanderPromptValidationError.QuestionRequired;
                return false;
            }

            if (trimmed.Contains('}'))
            {
                token = null;
                error = TextExpanderPromptValidationError.InvalidQuestion;
                return false;
            }

            token = (requireAnswer ? RequiredPrefix : OptionalPrefix) + trimmed + Closing;
            error = TextExpanderPromptValidationError.None;
            return true;
        }

        public static bool TryParse(string token, out string question, out bool requireAnswer)
        {
            token ??= string.Empty;
            string prefix;
            if (token.StartsWith(OptionalPrefix, StringComparison.Ordinal))
            {
                prefix = OptionalPrefix;
                requireAnswer = false;
            }
            else if (token.StartsWith(RequiredPrefix, StringComparison.Ordinal))
            {
                prefix = RequiredPrefix;
                requireAnswer = true;
            }
            else
            {
                question = string.Empty;
                requireAnswer = true;
                return false;
            }

            if (!token.EndsWith(Closing, StringComparison.Ordinal) || token.Length < prefix.Length + Closing.Length)
            {
                question = string.Empty;
                return false;
            }

            question = token.Substring(prefix.Length, token.Length - prefix.Length - Closing.Length);
            return !question.Contains('}');
        }
    }
}
