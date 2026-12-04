// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    internal sealed class TextExpanderPromptEditRequestedEventArgs : EventArgs
    {
        public TextExpanderPromptEditRequestedEventArgs(int start, int end, string token)
        {
            Start = start;
            End = end;
            Token = token;
        }

        public int Start { get; }

        public int End { get; }

        public string Token { get; }
    }
}
