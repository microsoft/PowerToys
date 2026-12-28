// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;

namespace Awake.Core.Settings
{
    /// <summary>
    /// Reads and writes the JSON of the Awake settings file.
    /// </summary>
    /// <remarks>
    /// The file is shared with the Settings application, the PowerToys runner and other tools,
    /// all of which go through System.Text.Json and the AwakeSettings type. This class accepts
    /// exactly what that combination accepts and writes, byte for byte, what it writes; unit
    /// tests hold the two against each other. It does so without a JSON library, see
    /// <see cref="JsonScanner"/>.
    /// </remarks>
    internal static class SettingsSerializer
    {
        /// <summary>
        /// Parses the content of a settings file.
        /// </summary>
        /// <returns>false when the content is not a valid Awake settings document.</returns>
        internal static bool TryDeserialize(byte[] content, [NotNullWhen(true)] out AwakeSettingsModel? settings)
        {
            settings = null;

            JsonScanner json = new(Normalize(content, trimNullCharacters: true));
            if (!json.TryBeginObject())
            {
                return false;
            }

            AwakeSettingsModel result = new();
            bool hasProperties = true;
            bool first = true;

            while (true)
            {
                if (!json.TryNextMember(ref first, out ReadOnlySpan<byte> name, out bool end))
                {
                    return false;
                }

                if (end)
                {
                    break;
                }

                bool valid;

                if (name.SequenceEqual("properties"u8))
                {
                    valid = TryReadProperties(ref json, result, out hasProperties);
                }
                else if (name.SequenceEqual("name"u8))
                {
                    valid = json.TryReadString(out string? value);
                    result.Name = value;
                }
                else if (name.SequenceEqual("version"u8))
                {
                    valid = json.TryReadString(out string? value);
                    result.Version = value;
                }
                else
                {
                    valid = json.TrySkipValue();
                }

                if (!valid)
                {
                    return false;
                }
            }

            // Settings without properties are of no use to anybody.
            if (!hasProperties || !json.IsAtEnd())
            {
                return false;
            }

            settings = result;
            return true;
        }

        /// <summary>
        /// Produces the content of a settings file.
        /// </summary>
        internal static byte[] Serialize(AwakeSettingsModel settings)
        {
            JsonBuilder json = new(256);

            json.Append("{\"properties\":{\"keepDisplayOn\":"u8);
            json.AppendBoolean(settings.KeepDisplayOn);
            json.Append(",\"allowDisplayOffWhileLocked\":"u8);
            json.AppendBoolean(settings.AllowDisplayOffWhileLocked);
            json.Append(",\"mode\":"u8);
            json.AppendNumber(settings.Mode);
            json.Append(",\"intervalHours\":"u8);
            json.AppendNumber(settings.IntervalHours);
            json.Append(",\"intervalMinutes\":"u8);
            json.AppendNumber(settings.IntervalMinutes);
            json.Append(",\"expirationDateTime\":"u8);
            json.AppendDateTimeOffset(settings.ExpirationDateTime);
            json.Append(",\"customTrayTimes\":{"u8);

            for (int i = 0; i < settings.TrayTimeCount; i++)
            {
                if (i > 0)
                {
                    json.Append(","u8);
                }

                json.AppendString(settings.TrayTimeNames[i]);
                json.Append(":"u8);
                json.AppendNumber(settings.TrayTimeSeconds[i]);
            }

            json.Append("}},\"name\":"u8);
            json.AppendString(settings.Name);
            json.Append(",\"version\":"u8);
            json.AppendString(settings.Version);
            json.Append("}"u8);

            return json.ToArray();
        }

        /// <summary>
        /// Reads the language tag from the content of the PowerToys language file, which looks
        /// like <c>{"language":"de-DE"}</c>.
        /// </summary>
        /// <param name="content">The content of the file.</param>
        /// <param name="languageTag">The tag, or an empty string when the file does not name a
        /// language.</param>
        /// <returns>false when the content is not valid.</returns>
        internal static bool TryReadLanguageTag(byte[] content, out string languageTag)
        {
            languageTag = string.Empty;

            JsonScanner json = new(Normalize(content, trimNullCharacters: false));

            if (json.IsNull())
            {
                return json.TryReadNull() && json.IsAtEnd();
            }

            if (!json.TryBeginObject())
            {
                return false;
            }

            string? language = null;
            bool first = true;

            while (true)
            {
                if (!json.TryNextMember(ref first, out ReadOnlySpan<byte> name, out bool end))
                {
                    return false;
                }

                if (end)
                {
                    break;
                }

                if (!(name.SequenceEqual("language"u8) ? json.TryReadString(out language) : json.TrySkipValue()))
                {
                    return false;
                }
            }

            if (!json.IsAtEnd())
            {
                return false;
            }

            languageTag = language ?? string.Empty;
            return true;
        }

        // Reads the value of "properties": an object, or null.
        private static bool TryReadProperties(ref JsonScanner json, AwakeSettingsModel settings, out bool hasProperties)
        {
            // Every "properties" object stands on its own: whatever an earlier one said is gone.
            settings.ResetProperties();
            hasProperties = false;

            if (json.IsNull())
            {
                return json.TryReadNull();
            }

            if (!json.TryBeginObject())
            {
                return false;
            }

            hasProperties = true;
            bool first = true;

            while (true)
            {
                if (!json.TryNextMember(ref first, out ReadOnlySpan<byte> name, out bool end))
                {
                    return false;
                }

                if (end)
                {
                    return true;
                }

                bool valid;

                if (name.SequenceEqual("keepDisplayOn"u8))
                {
                    valid = json.TryReadBoolean(out bool value);
                    settings.KeepDisplayOn = value;
                }
                else if (name.SequenceEqual("allowDisplayOffWhileLocked"u8))
                {
                    valid = json.TryReadBoolean(out bool value);
                    settings.AllowDisplayOffWhileLocked = value;
                }
                else if (name.SequenceEqual("mode"u8))
                {
                    valid = json.TryReadInt32(out int value);
                    settings.Mode = value;
                }
                else if (name.SequenceEqual("intervalHours"u8))
                {
                    valid = json.TryReadUInt32(out uint value);
                    settings.IntervalHours = value;
                }
                else if (name.SequenceEqual("intervalMinutes"u8))
                {
                    valid = json.TryReadUInt32(out uint value);
                    settings.IntervalMinutes = value;
                }
                else if (name.SequenceEqual("expirationDateTime"u8))
                {
                    valid = json.TryReadDateTimeOffset(out DateTimeOffset value);
                    settings.ExpirationDateTime = value;
                }
                else if (name.SequenceEqual("customTrayTimes"u8))
                {
                    valid = TryReadTrayTimes(ref json, settings);
                }
                else
                {
                    valid = json.TrySkipValue();
                }

                if (!valid)
                {
                    return false;
                }
            }
        }

        // Reads the value of "customTrayTimes": an object that maps names to seconds, or null,
        // which stands for no custom times.
        private static bool TryReadTrayTimes(ref JsonScanner json, AwakeSettingsModel settings)
        {
            settings.ClearTrayTimes();

            if (json.IsNull())
            {
                return json.TryReadNull();
            }

            if (!json.TryBeginObject())
            {
                return false;
            }

            bool first = true;

            while (true)
            {
                if (!json.TryNextMember(ref first, out ReadOnlySpan<byte> name, out bool end))
                {
                    return false;
                }

                if (end)
                {
                    return true;
                }

                if (!json.TryReadUInt32(out uint seconds))
                {
                    return false;
                }

                settings.SetTrayTime(Encoding.UTF8.GetString(name), seconds);
            }
        }

        // Turns the content of a file into the UTF-8 text a text reader makes of it. That is
        // nearly always the content itself.
        private static ReadOnlySpan<byte> Normalize(byte[] content, bool trimNullCharacters)
        {
            ReadOnlySpan<byte> utf8 = content;

            if (!HasUtf16OrUtf32ByteOrderMark(utf8))
            {
                if (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF)
                {
                    utf8 = utf8.Slice(3);
                }

                if (Utf8.IsValid(utf8))
                {
                    return trimNullCharacters ? TrimNullBytes(utf8) : utf8;
                }
            }

            return Transcode(content, trimNullCharacters);
        }

        // Text in another encoding, and text that is not valid UTF-8, is decoded the way
        // File.ReadAllText decodes it. Text that cannot be encoded again is not valid JSON. This
        // next to never happens, and is kept out of the way of what always does.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static byte[] Transcode(byte[] content, bool trimNullCharacters)
        {
            using StreamReader reader = new(new MemoryStream(content), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string text = reader.ReadToEnd();

            try
            {
                return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetBytes(trimNullCharacters ? text.Trim('\0') : text);
            }
            catch (EncoderFallbackException)
            {
                return [];
            }
        }

        private static bool HasUtf16OrUtf32ByteOrderMark(ReadOnlySpan<byte> content)
        {
            if (content.Length >= 2 && ((content[0] == 0xFF && content[1] == 0xFE) || (content[0] == 0xFE && content[1] == 0xFF)))
            {
                return true;
            }

            return content.Length >= 4 && content[0] == 0 && content[1] == 0 && content[2] == 0xFE && content[3] == 0xFF;
        }

        // Removes the null characters a damaged file system can leave around the text
        // (https://github.com/microsoft/PowerToys/issues/6413).
        private static ReadOnlySpan<byte> TrimNullBytes(ReadOnlySpan<byte> utf8)
        {
            int start = 0;
            int end = utf8.Length;

            while (start < end && utf8[start] == 0)
            {
                start++;
            }

            while (end > start && utf8[end - 1] == 0)
            {
                end--;
            }

            return utf8.Slice(start, end - start);
        }
    }
}
