// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    /// <summary>
    /// Supplies the icon glyph and localized label for preview value segments in <c>TextExpanderBubbleText</c>
    /// and <see cref="TextExpanderRowDescriber"/>.
    /// </summary>
    internal static class TextExpanderInlines
    {
        /// <summary>Gets the icon glyph for a preview value kind.</summary>
        public static string ValueGlyph(TextExpanderPreviewSegmentKind kind) => kind switch
        {
            TextExpanderPreviewSegmentKind.Clipboard => "\uE77F",
            TextExpanderPreviewSegmentKind.Prompt => "\uE70F",
            TextExpanderPreviewSegmentKind.Time => "\uE823",
            _ => "\uE787",
        };

        /// <summary>Gets the bubble label for a preview value segment, such as "Clipboard" or a question's label.</summary>
        public static string ValueLabel(TextExpanderPreviewSegment segment, Func<string, string> resource) => segment.Kind switch
        {
            TextExpanderPreviewSegmentKind.Clipboard => TextExpanderClipboardText.Label(segment.Clipboard, resource),
            TextExpanderPreviewSegmentKind.Prompt => string.IsNullOrWhiteSpace(segment.Value) ? resource("TextExpander_PreviewPromptUnnamed") : segment.Value,
            _ => segment.Value,
        };
    }
}
