// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander.Editor.ViewModels
{
    /// <summary>The outcome of switching Text Expander to an existing snippets file.</summary>
    public enum UseSnippetsOutcome
    {
        /// <summary>The file is now in use.</summary>
        Success,

        /// <summary>The chosen file is not a snippets database.</summary>
        NotSnippetsFile,

        /// <summary>Switching failed for another reason, such as an I/O or settings error.</summary>
        Failed,
    }
}
