// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.TextExpander;

/// <summary>What can be done about one clipboard format when borrowing the clipboard.</summary>
internal enum ClipboardFormatHandling
{
    /// <summary>Plain memory the snapshot can copy byte for byte and publish again.</summary>
    Copy,

    /// <summary>
    /// A GDI handle Windows re-synthesises from a device-independent bitmap. Safe to leave out
    /// of the snapshot, but only when a DIB is actually present to synthesise it from.
    /// </summary>
    SynthesizedFromDib,

    /// <summary>
    /// A handle or application-owned resource we can't reproduce, so the clipboard isn't taken at all.
    /// </summary>
    Unreproducible,
}

/// <summary>Decides what a clipboard snapshot can put back; free of Win32 so the rule is testable.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.NamingRules", "SA1310:Field names should not contain underscore", Justification = "Stylistically, clipboard formats use Win32 SDK names.")]
internal static class ClipboardFormats
{
    public const uint CF_TEXT = 1;
    public const uint CF_BITMAP = 2;
    public const uint CF_METAFILEPICT = 3;
    public const uint CF_DIB = 8;
    public const uint CF_PALETTE = 9;
    public const uint CF_UNICODETEXT = 13;
    public const uint CF_ENHMETAFILE = 14;
    public const uint CF_HDROP = 15;
    public const uint CF_LOCALE = 16;
    public const uint CF_DIBV5 = 17;
    public const uint CF_OWNERDISPLAY = 0x0080;
    public const uint CF_DSPBITMAP = 0x0082;
    public const uint CF_DSPMETAFILEPICT = 0x0083;
    public const uint CF_DSPENHMETAFILE = 0x008E;

    // Handles in these ranges belong to the application that published them.
    public const uint CF_PRIVATEFIRST = 0x0200;
    public const uint CF_PRIVATELAST = 0x02FF;
    public const uint CF_GDIOBJFIRST = 0x0300;
    public const uint CF_GDIOBJLAST = 0x03FF;

    private const string DataObjectFormat = "DataObject";
    private const string OlePrivateDataFormat = "Ole Private Data";

    public static ClipboardFormatHandling Classify(uint format) => format switch
    {
        // Windows synthesizes CF_BITMAP from CF_DIB; the caller checks that a DIB is present.
        CF_BITMAP => ClipboardFormatHandling.SynthesizedFromDib,

        // Private-format display bitmaps, metafile and palette handles, and owner-drawn content
        // can't be copied as bytes.
        CF_METAFILEPICT or CF_ENHMETAFILE or CF_DSPMETAFILEPICT or CF_DSPENHMETAFILE
            or CF_DSPBITMAP or CF_PALETTE or CF_OWNERDISPLAY => ClipboardFormatHandling.Unreproducible,

        >= CF_PRIVATEFIRST and <= CF_PRIVATELAST => ClipboardFormatHandling.Unreproducible,
        >= CF_GDIOBJFIRST and <= CF_GDIOBJLAST => ClipboardFormatHandling.Unreproducible,

        // Everything else — the text formats, CF_DIB/CF_DIBV5, CF_HDROP, CF_LOCALE and every
        // registered format such as HTML Format or "Preferred DropEffect" — is an HGLOBAL.
        _ => ClipboardFormatHandling.Copy,
    };

    /// <summary>
    /// Works out which of <paramref name="formats"/> a snapshot must copy to put the clipboard back exactly.
    /// Returns null, a refusal, when something can't be reproduced; an empty result means the clipboard was
    /// empty and restoring should clear it. When <paramref name="formatOf"/> is given, OLE bookkeeping formats
    /// (<c>DataObject</c> and <c>Ole Private Data</c>) are skipped rather than copied; if skipping them leaves
    /// a non-empty clipboard with nothing to copy, returns null.
    /// </summary>
    public static IReadOnlyList<uint>? PlanCapture(IReadOnlyList<uint> formats, Func<string, uint>? formatOf = null)
    {
        ArgumentNullException.ThrowIfNull(formats);

        if (formats.Count == 0)
        {
            return Array.Empty<uint>();
        }

        uint dataObject = formatOf?.Invoke(DataObjectFormat) ?? 0;
        uint olePrivateData = formatOf?.Invoke(OlePrivateDataFormat) ?? 0;

        bool hasDib = false;
        foreach (uint format in formats)
        {
            if (format is CF_DIB or CF_DIBV5)
            {
                hasDib = true;
                break;
            }
        }

        var capture = new List<uint>(formats.Count);
        foreach (uint format in formats)
        {
            if ((dataObject != 0 && format == dataObject) || (olePrivateData != 0 && format == olePrivateData))
            {
                continue;
            }

            switch (Classify(format))
            {
                case ClipboardFormatHandling.Copy:
                    capture.Add(format);
                    break;

                case ClipboardFormatHandling.SynthesizedFromDib:
                    if (!hasDib)
                    {
                        return null;
                    }

                    break;

                default:
                    return null;
            }
        }

        return capture.Count == 0 ? null : capture;
    }

    /// <summary>
    /// Reads <c>CF_UNICODETEXT</c> from the <paramref name="byteSize"/>-byte block at <paramref name="pointer"/>, up to the
    /// first null in it: an app can leave out the terminator, and reading to one past the block would take whatever lies
    /// beyond. The whole block when it has no null.
    /// </summary>
    public static unsafe string ReadUnicodeText(IntPtr pointer, nuint byteSize)
    {
        if (pointer == IntPtr.Zero)
        {
            return string.Empty;
        }

        // A string can't be longer than this, and no clipboard block that long can be read anyway.
        var text = new ReadOnlySpan<char>((void*)pointer, (int)Math.Min(byteSize / 2, (nuint)0x3FFF_FFDF));
        int end = text.IndexOf('\0');
        return new string(end < 0 ? text : text[..end]);
    }

    /// <summary>
    /// Gets <paramref name="text"/> with each line break that's a lone LF written as CR LF, as text on the clipboard has it.
    /// Apps that paste read that, and the console runs two lines pasted with a lone LF between them as one. A lone CR, a
    /// control character, stays as it is. The same string when there's nothing to change.
    /// </summary>
    public static string WithClipboardLineBreaks(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        int lone = 0;
        for (int at = text.IndexOf('\n'); at >= 0; at = text.IndexOf('\n', at + 1))
        {
            if (at == 0 || text[at - 1] != '\r')
            {
                lone++;
            }
        }

        if (lone == 0)
        {
            return text;
        }

        return string.Create(text.Length + lone, text, static (written, text) =>
        {
            int next = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n' && (i == 0 || text[i - 1] != '\r'))
                {
                    written[next++] = '\r';
                }

                written[next++] = text[i];
            }
        });
    }
}
