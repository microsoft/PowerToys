// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.Settings.UI.Library;

namespace AdvancedPaste.Models;

// Values are sent as numbers in telemetry events (for example AdvancedPasteFormatClickedEvent),
// so every member has an explicit value. Never change or reuse an existing value; give new members the next unused one.
public enum PasteFormats
{
    [PasteFormatMetadata(
        IsCoreAction = true,
        ResourceId = "PasteAsPlainText",
        IconGlyph = "\uE8E9",
        RequiresAIService = false,
        CanPreview = false,
        SupportedClipboardFormats = ClipboardFormat.Text,
        KernelFunctionDescription = "Takes clipboard text and returns it as it is.")]
    PlainText = 0,

    [PasteFormatMetadata(
        IsCoreAction = true,
        ResourceId = "PasteAsMarkdown",
        IconGlyph = "\ue8a5",
        RequiresAIService = false,
        CanPreview = false,
        SupportedClipboardFormats = ClipboardFormat.Text | ClipboardFormat.Html,
        KernelFunctionDescription = "Takes clipboard text and formats it as markdown text.")]
    Markdown = 1,

    [PasteFormatMetadata(
        IsCoreAction = true,
        ResourceId = "PasteAsJson",
        IconGlyph = "\uE943",
        RequiresAIService = false,
        CanPreview = false,
        SupportedClipboardFormats = ClipboardFormat.Text,
        KernelFunctionDescription = "Takes clipboard text and formats it as JSON text.")]
    Json = 2,

    [PasteFormatMetadata(
        IsCoreAction = false,
        ResourceId = "FixSpellingAndGrammar",
        IconGlyph = "\uE8E2",
        RequiresAIService = true,
        CanPreview = true,
        SupportedClipboardFormats = ClipboardFormat.Text,
        IPCKey = AdvancedPasteAdditionalActions.PropertyNames.FixSpellingAndGrammar,
        KernelFunctionDescription = "Fixes all spelling and grammar errors in the clipboard text and returns the corrected version.")]
    FixSpellingAndGrammar = 3,

    [PasteFormatMetadata(
        IsCoreAction = false,
        ResourceId = "ImageToText",
        IconGlyph = "\uE91B",
        RequiresAIService = false,
        CanPreview = true,
        SupportedClipboardFormats = ClipboardFormat.Image,
        IPCKey = AdvancedPasteAdditionalActions.PropertyNames.ImageToText,
        KernelFunctionDescription = "Takes an image from the clipboard and extracts text using OCR. This function is intended only for explicit text extraction or OCR requests.")]
    ImageToText = 4,

    [PasteFormatMetadata(
        IsCoreAction = false,
        ResourceId = "PasteAsTxtFile",
        IconGlyph = "\uE8D2",
        RequiresAIService = false,
        CanPreview = false,
        SupportedClipboardFormats = ClipboardFormat.Text | ClipboardFormat.Html,
        IPCKey = AdvancedPastePasteAsFileAction.PropertyNames.PasteAsTxtFile,
        KernelFunctionDescription = "Takes text or HTML data in the clipboard and transforms it to a TXT file.")]
    PasteAsTxtFile = 5,

    [PasteFormatMetadata(
        IsCoreAction = false,
        ResourceId = "PasteAsPngFile",
        IconGlyph = "\uE8B9",
        RequiresAIService = false,
        CanPreview = false,
        SupportedClipboardFormats = ClipboardFormat.Image,
        IPCKey = AdvancedPastePasteAsFileAction.PropertyNames.PasteAsPngFile,
        KernelFunctionDescription = "Takes an image in the clipboard and transforms it to a PNG file.")]
    PasteAsPngFile = 6,

    [PasteFormatMetadata(
        IsCoreAction = false,
        ResourceId = "PasteAsJpgFile",
        IconGlyph = "\uE8B9",
        RequiresAIService = false,
        CanPreview = false,
        SupportedClipboardFormats = ClipboardFormat.Image,
        IPCKey = AdvancedPastePasteAsFileAction.PropertyNames.PasteAsJpgFile,
        KernelFunctionDescription = "Takes an image in the clipboard and transforms it to a JPG (JPEG) file.")]
    PasteAsJpgFile = 12,

    [PasteFormatMetadata(
        IsCoreAction = false,
        ResourceId = "PasteAsHtmlFile",
        IconGlyph = "\uF6FA",
        RequiresAIService = false,
        CanPreview = false,
        SupportedClipboardFormats = ClipboardFormat.Html,
        IPCKey = AdvancedPastePasteAsFileAction.PropertyNames.PasteAsHtmlFile,
        KernelFunctionDescription = "Takes HTML data in the clipboard and transforms it to an HTML file.")]
    PasteAsHtmlFile = 7,

    [PasteFormatMetadata(
        IsCoreAction = false,
        ResourceId = "TranscodeToMp3",
        IconGlyph = "\uE8D6",
        RequiresAIService = false,
        CanPreview = false,
        SupportedClipboardFormats = ClipboardFormat.Audio | ClipboardFormat.Video,
        IPCKey = AdvancedPasteTranscodeAction.PropertyNames.TranscodeToMp3,
        KernelFunctionDescription = "Takes an audio or video file in the clipboard and transcodes it to MP3.")]
    TranscodeToMp3 = 8,

    [PasteFormatMetadata(
        IsCoreAction = false,
        ResourceId = "TranscodeToMp4",
        IconGlyph = "\uE714",
        RequiresAIService = false,
        CanPreview = false,
        SupportedClipboardFormats = ClipboardFormat.Video,
        IPCKey = AdvancedPasteTranscodeAction.PropertyNames.TranscodeToMp4,
        KernelFunctionDescription = "Takes a video file in the clipboard and transcodes it to MP4 (H.264/AAC).")]
    TranscodeToMp4 = 9,

    [PasteFormatMetadata(
        IsCoreAction = false,
        IconGlyph = "\uE945",
        RequiresAIService = true,
        CanPreview = true,
        SupportedClipboardFormats = ClipboardFormat.Text | ClipboardFormat.Html | ClipboardFormat.Audio | ClipboardFormat.Video | ClipboardFormat.Image,
        RequiresPrompt = true)]
    KernelQuery = 10,

    [PasteFormatMetadata(
        IsCoreAction = false,
        IconGlyph = "\uE945",
        RequiresAIService = true,
        CanPreview = true,
        SupportedClipboardFormats = ClipboardFormat.Text | ClipboardFormat.Html | ClipboardFormat.Image,
        KernelFunctionDescription = "Takes user instructions and applies them to the current clipboard content (text or image). Use this function for image analysis, description, or transformation tasks beyond simple OCR.",
        RequiresPrompt = true)]
    CustomTextTransformation = 11,

    [PasteFormatMetadata(
        IsCoreAction = true,
        ResourceId = "PasteAsSingleLine",
        IconGlyph = "\uE8E9",
        RequiresAIService = false,
        CanPreview = false,
        SupportedClipboardFormats = ClipboardFormat.Text,
        KernelFunctionDescription = "Takes clipboard text and replaces line breaks with spaces to produce a single line.")]
    SingleLine = 13,
}
