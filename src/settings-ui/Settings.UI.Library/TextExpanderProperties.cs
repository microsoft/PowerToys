// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

using Settings.UI.Library.Attributes;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    /// <summary>
    /// Deliberately small. Every property here is one the engine actually honours today, so the
    /// settings page cannot offer a control that silently does nothing. Anything the engine does
    /// not yet support -- per-app exclusions, regex triggers, forms -- is left out until it does.
    /// </summary>
    public class TextExpanderProperties
    {
        /// <summary>
        /// Gets or sets the path to the snippets file. Empty means "let the engine resolve it", which
        /// defaults to %LOCALAPPDATA%\Microsoft\PowerToys\TextExpander\snippets.json when unset.
        /// </summary>
        [JsonPropertyName("snippets_path")]
        [CmdConfigureIgnore]
        public string SnippetsPath { get; set; }

        /// <summary>
        /// How a replacement reaches the focused window: "auto", "clipboard" or "type".
        ///
        /// An escape hatch rather than a preference. Some remote-desktop and terminal clients
        /// swallow a synthetic Ctrl+V, and a few hardened apps ignore WM_PASTE outright; "type"
        /// also keeps expansions off the clipboard entirely for users who need that.
        /// </summary>
        [JsonPropertyName("injection_backend")]
        public string InjectionBackend { get; set; }

        /// <summary>Replacements at least this long are pasted instead of typed.</summary>
        [JsonPropertyName("clipboard_threshold_chars")]
        public int ClipboardThresholdChars { get; set; }

        /// <summary>
        /// Whether a PowerToys Keyboard Manager remap counts as the user typing.
        ///
        /// True by default: the remapped character is the one the user meant and the only one
        /// anything downstream sees, so ignoring it would silently stop snippets matching for
        /// exactly the users who remap keys. Exposed because the opposite reading -- that a remap
        /// is machinery rather than typing -- is defensible.
        /// </summary>
        [JsonPropertyName("treat_remaps_as_typing")]
        public bool TreatRemapsAsTyping { get; set; }

        /// <summary>
        /// Whether trigger matching distinguishes uppercase and lowercase letters.
        /// True by default to preserve the exact trigger the user saved.
        /// </summary>
        [JsonPropertyName("case_sensitive")]
        public bool CaseSensitive { get; set; }

        /// <summary>
        /// Gets or sets whether a trigger waits for a word terminator before firing.
        ///
        /// On by default so a trigger does not fire while the user is still typing a longer word.
        /// A saved false value remains false, preserving the behavior users explicitly chose.
        /// </summary>
        [JsonPropertyName("require_word_boundary")]
        public bool RequireWordBoundary { get; set; }

        /// <summary>
        /// Gets or sets whether the space that released a trigger is handed back after the
        /// replacement.
        ///
        /// On by default: the user typed that space, and not returning it means typing it twice.
        /// Off matters for snippets that expand to an email address or a code, where a trailing
        /// space is wrong rather than merely untidy. Only meaningful with RequireWordBoundary on.
        /// </summary>
        [JsonPropertyName("word_boundary_keeps_space")]
        public bool WordBoundaryKeepsSpace { get; set; }

        [JsonExtensionData]
        [CmdConfigureIgnore]
        public Dictionary<string, JsonElement> AdditionalSettings { get; set; } = new();

        public TextExpanderProperties()
        {
            SnippetsPath = string.Empty;
            InjectionBackend = "auto";
            ClipboardThresholdChars = TextExpanderSettings.DefaultClipboardThresholdChars;
            TreatRemapsAsTyping = true;
            CaseSensitive = true;
            RequireWordBoundary = true;
            WordBoundaryKeepsSpace = true;
        }
    }
}
