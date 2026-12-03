// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    /// <summary>The result of trying to commit a prompt-token editing session.</summary>
    internal sealed class TextExpanderPromptEditDecision
    {
        public TextExpanderPromptEditDecision(
            TextExpanderPromptEditDecisionKind kind,
            TextExpanderPromptValidationError error,
            string token)
        {
            Kind = kind;
            Error = error;
            Token = token;
        }

        public TextExpanderPromptEditDecisionKind Kind { get; }

        public TextExpanderPromptValidationError Error { get; }

        public string Token { get; }
    }
}
