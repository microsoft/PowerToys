// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Awake.UnitTests;

/// <summary>
/// Makes up settings files for <see cref="SettingsSerializerTests"/>: mostly the kind of document
/// the Awake settings file holds, with something unusual or wrong in it every now and then, in
/// the names, the values, the punctuation or the encoding.
/// </summary>
internal sealed class SettingsDocumentGenerator
{
    private static readonly string[] PropertyNames = ["keepDisplayOn", "allowDisplayOffWhileLocked", "mode", "intervalHours", "intervalMinutes", "expirationDateTime", "customTrayTimes"];
    private static readonly string[] RootNames = ["properties", "name", "version"];
    private static readonly string[] LanguageNames = ["language"];
    private static readonly string[] Whitespace = [string.Empty, string.Empty, string.Empty, " ", "\n", "\r\n", "\t", "  ", " \n\t "];
    private static readonly string[] PlainText = ["Awake", "1.0", "0.0.1.0", "30 minutes", "1 hour", "Lunch", string.Empty, "x"];

    private static readonly string[] OddText =
    [
        "\"", "\\", "/", "&", "'", "+", "<", ">", "`", "\u007F", "\u0000", "\u001F", "\b", "\f", "\n", "\r", "\t",
        "\u00E9", "\u00DF", "\u5348\u4F11", "\u2028", "\uFFFD", "\U0001F600", "\uD83D", "\uDE00",
        " ", "a", "Z", "0", "~", "{", "}", "[", "]", ":", ",",
    ];

    private static readonly string[] Numbers =
    [
        "0", "-0", "1", "4294967295", "4294967296", "2147483647", "2147483648", "-2147483648", "-2147483649",
        "1.0", "1e2", "1E+2", "0.5", "01", "+1", "1.", ".5", "12345678901234567890", "-",
    ];

    private static readonly string[] EndOfDayOffsets = [string.Empty, "Z", "+00:00", "-08:00", "+05:30", "+14:00", "-14:00"];

    private static readonly string[] OddDates =
    [
        "0000-01-01T00:00:00+00:00",
        "0001-01-01T00:00:00+14:00",
        "9999-12-31T23:59:59.9999999-14:00",
        "2026-02-30T00:00:00+00:00",
        "2024-02-29T24:00:00+00:00",
        "2024-02-29T23:59:60Z",
        "2024-13-01",
        "2026-12-27T02:28:56.Z",
    ];

    // The date and time formats System.Text.Json reads.
    private static readonly string[] ValidDateFormats =
    [
        "yyyy-MM-dd",
        "yyyy-MM-ddTHH:mm",
        "yyyy-MM-ddTHH:mm:ss",
        "yyyy-MM-ddTHH:mm:ssZ",
        "yyyy-MM-ddTHH:mmZ",
        "yyyy-MM-ddTHH:mm:ss.fffffffZ",
        "yyyy-MM-ddTHH:mm:ss.fffzzz", /* #no-spell-check-line */
        "yyyy-MM-ddTHH:mm:sszzz",
        "yyyy-MM-ddTHH:mmzzz", /* #no-spell-check-line */
        "o",
    ];

    private readonly Random _random;

    // Whether the document at hand is to be mostly right.
    private bool _careful;

    internal SettingsDocumentGenerator(Random random)
    {
        _random = random;
    }

    internal uint NextUInt32()
    {
        return _random.Next(6) switch
        {
            0 => 0,
            1 => uint.MaxValue,
            2 => (uint)_random.Next(0, 60),
            3 => (uint)_random.NextInt64(0, 4294967296L),
            _ => (uint)_random.Next(0, 100000),
        };
    }

    internal DateTimeOffset NextDate()
    {
        long ticks = _random.Next(5) switch
        {
            0 => _random.NextInt64(DateTime.MinValue.Ticks + TimeSpan.TicksPerDay, DateTime.MaxValue.Ticks - TimeSpan.TicksPerDay),
            1 => new DateTime(2026, 12, 27, 2, 28, 56, DateTimeKind.Unspecified).Ticks,
            2 => NextRoundDate().Ticks + (_random.Next(3) == 0 ? 0 : _random.Next(10_000_000)),
            3 => NextRoundDate().Ticks + (_random.Next(1000) * TimeSpan.TicksPerMillisecond),
            _ => DateTime.Now.Ticks,
        };

        int offsetMinutes = _random.Next(5) switch
        {
            0 => 0,
            1 => -480,
            2 => _random.Next(-14 * 60, (14 * 60) + 1),
            3 => 330,
            _ => 60,
        };

        try
        {
            return new DateTimeOffset(ticks, TimeSpan.FromMinutes(offsetMinutes));
        }
        catch (ArgumentOutOfRangeException)
        {
            return new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    internal string NextText()
    {
        if (_random.Next(10) < 4)
        {
            return Pick(PlainText);
        }

        StringBuilder text = new();
        int length = _random.Next(0, 12);

        for (int i = 0; i < length; i++)
        {
            switch (_random.Next(4))
            {
                case 0:
                    text.Append(Pick(OddText));
                    break;

                case 1:
                    text.Append((char)_random.Next(0x20, 0x7F));
                    break;

                case 2:
                    text.Append((char)_random.Next(0, 0xD800));
                    break;

                default:
                    // Any character, halves of surrogate pairs among them.
                    text.Append((char)_random.Next(0, 0x10000));
                    break;
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// Makes up the content of a settings file.
    /// </summary>
    internal byte[] NextSettingsDocument()
    {
        _careful = _random.Next(3) != 0;

        string text = Pick(Whitespace) + CreateObject(RootNames, CreateTypedValue) + Pick(Whitespace);

        switch (_random.Next(_careful ? 400 : 40))
        {
            case 0:
                text = "null";
                break;

            case 1:
                text = "[" + text + "]";
                break;

            case 2:
                text += "x";
                break;

            case 3:
                text += "{}";
                break;

            case 4:
                text = text.Substring(0, _random.Next(0, text.Length + 1));
                break;

            case 5:
                // What a damaged file system leaves around the text.
                text = "\0\0" + text + "\0\0\0";
                break;

            case 6:
                text = "// comment\n" + text;
                break;

            case 7:
                text = CreateAnyValue(0);
                break;
        }

        byte[] bytes = _random.Next(30) switch
        {
            0 => Encode(Encoding.UTF8, text, withByteOrderMark: true),
            1 => Encode(Encoding.Unicode, text, withByteOrderMark: true),
            2 => Encode(Encoding.BigEndianUnicode, text, withByteOrderMark: true),
            3 => Encode(Encoding.UTF32, text, withByteOrderMark: true),
            4 => Encode(new UTF32Encoding(bigEndian: true, byteOrderMark: true), text, withByteOrderMark: true),
            5 => Encode(Encoding.Latin1, text, withByteOrderMark: false),
            _ => Encode(Encoding.UTF8, text, withByteOrderMark: false),
        };

        return _random.Next(_careful ? 200 : 12) == 0 ? Damage(bytes) : bytes;
    }

    /// <summary>
    /// Makes up the content of a PowerToys language file.
    /// </summary>
    internal byte[] NextLanguageDocument()
    {
        _careful = false;

        string text = Pick(Whitespace) + CreateObject(LanguageNames, CreateLanguageValue) + Pick(Whitespace);

        switch (_random.Next(20))
        {
            case 0:
                text = "null";
                break;

            case 1:
                text = " null ";
                break;

            case 2:
                text += "x";
                break;

            case 3:
                text = text.Substring(0, _random.Next(0, text.Length + 1));
                break;

            case 4:
                text = "\0" + text + "\0";
                break;

            case 5:
                text = CreateAnyValue(0);
                break;

            case 6:
                text = "nulls";
                break;
        }

        byte[] bytes = _random.Next(15) switch
        {
            0 => Encode(Encoding.UTF8, text, withByteOrderMark: true),
            1 => Encode(Encoding.Unicode, text, withByteOrderMark: true),
            2 => Encode(Encoding.Latin1, text, withByteOrderMark: false),
            _ => Encode(Encoding.UTF8, text, withByteOrderMark: false),
        };

        if (_random.Next(15) == 0 && bytes.Length > 0)
        {
            bytes[_random.Next(bytes.Length)] = (byte)_random.Next(256);
        }

        return bytes;
    }

    private static byte[] Encode(Encoding encoding, string text, bool withByteOrderMark)
    {
        byte[] content = encoding.GetBytes(text);
        if (!withByteOrderMark)
        {
            return content;
        }

        byte[] preamble = encoding.GetPreamble();
        byte[] bytes = new byte[preamble.Length + content.Length];
        preamble.CopyTo(bytes, 0);
        content.CopyTo(bytes, preamble.Length);
        return bytes;
    }

    private string Pick(string[] choices)
    {
        return choices[_random.Next(choices.Length)];
    }

    private DateTime NextRoundDate()
    {
        return new DateTime(_random.Next(1990, 2100), _random.Next(1, 13), _random.Next(1, 29), _random.Next(24), _random.Next(60), _random.Next(60), DateTimeKind.Unspecified);
    }

    // Changes, removes or adds a byte, or cuts the content short.
    private byte[] Damage(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return bytes;
        }

        int at = _random.Next(bytes.Length);
        List<byte> damaged = new(bytes);

        switch (_random.Next(4))
        {
            case 0:
                damaged[at] = (byte)_random.Next(256);
                break;

            case 1:
                damaged.RemoveAt(at);
                break;

            case 2:
                damaged.Insert(at, (byte)_random.Next(256));
                break;

            default:
                damaged.RemoveRange(at, damaged.Count - at);
                break;
        }

        return damaged.ToArray();
    }

    // A JSON string for the text, escaped in one of several ways.
    private string Quote(string text)
    {
        StringBuilder json = new("\"");
        int style = _random.Next(6);

        foreach (char c in text)
        {
            bool mustEscape = c < 0x20 || c == '"' || c == '\\';

            if (style == 0 && !mustEscape)
            {
                json.Append(c);
                continue;
            }

            if (style == 1 || (style >= 4 && _random.Next(4) == 0))
            {
                json.Append("\\u").Append(((int)c).ToString(_random.Next(2) == 0 ? "X4" : "x4", CultureInfo.InvariantCulture));
                continue;
            }

            switch (c)
            {
                case '"':
                    json.Append("\\\"");
                    break;

                case '\\':
                    json.Append("\\\\");
                    break;

                case '/':
                    json.Append(_random.Next(2) == 0 ? "\\/" : "/");
                    break;

                case '\b':
                    json.Append("\\b");
                    break;

                case '\f':
                    json.Append("\\f");
                    break;

                case '\n':
                    json.Append("\\n");
                    break;

                case '\r':
                    json.Append("\\r");
                    break;

                case '\t':
                    json.Append("\\t");
                    break;

                default:
                    if (c < 0x20)
                    {
                        json.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        json.Append(c);
                    }

                    break;
            }
        }

        return json.Append('"').ToString();
    }

    private string CreateNumber()
    {
        return _random.Next(22) switch
        {
            0 => _random.Next(0, 4).ToString(CultureInfo.InvariantCulture),
            1 => _random.Next(int.MinValue, int.MaxValue).ToString(CultureInfo.InvariantCulture),
            2 => _random.NextInt64(0, 5000000000L).ToString(CultureInfo.InvariantCulture),
            _ => Pick(Numbers),
        };
    }

    // A date and time as text: in one of the forms System.Text.Json reads when a valid one is
    // asked for, and in any form otherwise.
    private string CreateDateText(bool valid)
    {
        DateTimeOffset date = NextDate();
        string seconds = date.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

        switch (valid ? _random.Next(0, 4) : _random.Next(0, 18))
        {
            case 0:
            case 1:
            case 2:
            case 3:
                return date.ToString(Pick(ValidDateFormats), CultureInfo.InvariantCulture);

            case 4:
                // An offset of hours only.
                return seconds + (_random.Next(2) == 0 ? "+" : "-") + _random.Next(0, 16).ToString("00", CultureInfo.InvariantCulture);

            case 5:
                // An offset without a colon, and minutes that may not exist.
                return seconds + "+" + _random.Next(0, 16).ToString("00", CultureInfo.InvariantCulture) + _random.Next(0, 61).ToString("00", CultureInfo.InvariantCulture);

            case 6:
                return seconds + "-" + _random.Next(0, 16).ToString("00", CultureInfo.InvariantCulture) + ":" + _random.Next(0, 62).ToString("00", CultureInfo.InvariantCulture);

            case 7:
                // Any number of decimals.
                return seconds + "." + new string('7', _random.Next(0, 20)) + (_random.Next(2) == 0 ? "Z" : "+01:00");

            case 8:
                return date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

            case 9:
                return date.ToString("yyyy-MM-ddtHH:mm:ss", CultureInfo.InvariantCulture);

            case 10:
                return date.ToString("o", CultureInfo.InvariantCulture) + " ";

            case 11:
                return " " + date.ToString("o", CultureInfo.InvariantCulture);

            case 12:
                return date.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture);

            case 13:
                return seconds + "z";

            case 14:
                return date.ToString("r", CultureInfo.InvariantCulture);

            case 15:
                return date.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture) + "+14:01";

            default:
                return Pick(OddDates);
        }
    }

    // A date with the hour 24: the end of the day when nothing but zeros follows the hour, and
    // no time at all otherwise.
    private string CreateEndOfDayText()
    {
        StringBuilder text = new();

        text.Append(_random.Next(12) == 0 ? "9999-12-31" : NextDate().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        text.Append('T').Append(_random.Next(10) == 0 ? "25" : "24");
        text.Append(':').Append(_random.Next(6) == 0 ? "01" : "00");

        if (_random.Next(4) != 0)
        {
            text.Append(':').Append(_random.Next(6) == 0 ? "59" : "00");

            if (_random.Next(2) == 0)
            {
                // Zeros, with another digit among them now and then: also past the seventh
                // place, where it no longer counts.
                char[] fraction = new string('0', _random.Next(1, 10)).ToCharArray();
                if (_random.Next(3) == 0)
                {
                    fraction[_random.Next(fraction.Length)] = '5';
                }

                text.Append('.').Append(fraction);
            }
        }

        return text.Append(Pick(EndOfDayOffsets)).ToString();
    }

    private string CreateAnyValue(int depth)
    {
        switch (_random.Next(depth > 3 ? 7 : 10))
        {
            case 0:
                return "true";

            case 1:
                return "false";

            case 2:
                return "null";

            case 3:
                return CreateNumber();

            case 4:
                return Quote(NextText());

            case 5:
                return Quote(CreateDateText(valid: false));

            case 6:
                return _random.Next(2) == 0 ? "{}" : "[]";

            case 7:
                {
                    int count = _random.Next(4);
                    List<string> members = [];

                    for (int i = 0; i < count; i++)
                    {
                        members.Add(Pick(Whitespace) + Quote(NextText()) + Pick(Whitespace) + ":" + Pick(Whitespace) + CreateAnyValue(depth + 1) + Pick(Whitespace));
                    }

                    return "{" + string.Join(",", members) + "}";
                }

            case 8:
                {
                    int count = _random.Next(4);
                    List<string> elements = [];

                    for (int i = 0; i < count; i++)
                    {
                        elements.Add(Pick(Whitespace) + CreateAnyValue(depth + 1) + Pick(Whitespace));
                    }

                    return "[" + string.Join(",", elements) + "]";
                }

            default:
                {
                    // Deep nesting, around the limit of System.Text.Json now and then.
                    int levels = _random.Next(3) == 0 ? _random.Next(58, 68) : _random.Next(1, 10);
                    bool arrays = _random.Next(2) == 0;
                    StringBuilder json = new();

                    for (int i = 0; i < levels; i++)
                    {
                        json.Append(arrays ? "[" : "{\"a\":");
                    }

                    json.Append('1');

                    for (int i = 0; i < levels; i++)
                    {
                        json.Append(arrays ? ']' : '}');
                    }

                    return json.ToString();
                }
        }
    }

    // A value for a property of the settings: mostly of the right kind, sometimes not.
    private string CreateTypedValue(string name)
    {
        if (_random.Next(_careful ? 150 : 12) == 0)
        {
            return CreateAnyValue(0);
        }

        switch (name)
        {
            case "keepDisplayOn":
            case "allowDisplayOffWhileLocked":
                return _random.Next(2) == 0 ? "true" : "false";

            case "mode":
                if (_random.Next(_careful ? 40 : 4) == 0)
                {
                    return CreateNumber();
                }

                return (_random.Next(5) == 0 ? _random.Next(int.MinValue, int.MaxValue) : _random.Next(0, 4)).ToString(CultureInfo.InvariantCulture);

            case "intervalHours":
            case "intervalMinutes":
                return _random.Next(_careful ? 40 : 3) == 0 ? CreateNumber() : NextUInt32().ToString(CultureInfo.InvariantCulture);

            case "expirationDateTime":
                if (_random.Next(12) == 0)
                {
                    return Quote(CreateEndOfDayText());
                }

                return Quote(_random.Next(3) == 0 ? CreateDateText(_careful) : NextDate().ToString("o", CultureInfo.InvariantCulture));

            case "customTrayTimes":
                return _random.Next(12) == 0 ? "null" : CreateTrayTimes();

            case "properties":
                return _random.Next(15) == 0 ? "null" : CreateObject(PropertyNames, CreateTypedValue);

            default:
                return _random.Next(10) == 0 ? "null" : Quote(NextText());
        }
    }

    private string CreateTrayTimes()
    {
        int count = _random.Next(4);
        List<string> members = [];

        for (int i = 0; i < count; i++)
        {
            // The same name more than once, now and then.
            string name = _random.Next(4) == 0 ? "Lunch" : NextText();
            string seconds = _random.Next(_careful ? 80 : 8) == 0 ? CreateAnyValue(1) : NextUInt32().ToString(CultureInfo.InvariantCulture);

            members.Add(Pick(Whitespace) + Quote(name) + Pick(Whitespace) + ":" + Pick(Whitespace) + seconds + Pick(Whitespace));
        }

        return "{" + string.Join(",", members) + "}";
    }

    private string CreateLanguageValue(string name)
    {
        return _random.Next(8) == 0 ? CreateAnyValue(0) : Quote(_random.Next(3) == 0 ? NextText() : "de-DE");
    }

    // The name of a property as it stands in a document: mostly one of the known names as it
    // is, sometimes written differently, sometimes another name altogether.
    private string CreatePropertyName(string[] known)
    {
        int kind = _random.Next(14);
        if (kind == 0)
        {
            return Quote(NextText());
        }

        string name = Pick(known);

        switch (kind)
        {
            case 1:
                return Quote(name.ToUpperInvariant());

            case 2:
                return Quote(name + " ");

            case 3:
                {
                    // Escaped, which still is the same name.
                    StringBuilder json = new("\"");

                    foreach (char c in name)
                    {
                        if (_random.Next(3) == 0)
                        {
                            json.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            json.Append(c);
                        }
                    }

                    return json.Append('"').ToString();
                }

            case 4 when !_careful:
                // Half a surrogate pair.
                return "\"\\uD83D\"";

            case 5 when !_careful:
                return "\"\\uDE00x\"";

            case 6:
                return "\"\\uD83D\\uDE00\"";

            default:
                return "\"" + name + "\"";
        }
    }

    // An object with the known properties in any order, some of them missing or there twice,
    // and others in between.
    private string CreateObject(string[] known, Func<string, string> createValue)
    {
        int count = _random.Next(12) == 0 ? _random.Next(0, 3) : _random.Next(known.Length - 1, known.Length + 3);

        string[] order = (string[])known.Clone();
        _random.Shuffle(order);

        List<string> members = [];

        for (int i = 0; i < count; i++)
        {
            string name = i < order.Length && _random.Next(10) != 0 ? "\"" + order[i] + "\"" : CreatePropertyName(known);
            string bare = name.Trim('"');
            string value = Array.IndexOf(known, bare) >= 0 ? createValue(bare) : CreateAnyValue(1);

            members.Add(Pick(Whitespace) + name + Pick(Whitespace) + ":" + Pick(Whitespace) + value + Pick(Whitespace));
        }

        string separator = _random.Next(_careful ? 600 : 60) == 0 ? ",," : ",";
        string body = string.Join(separator, members);

        if (_random.Next(_careful ? 600 : 60) == 0)
        {
            body += ",";
        }

        return "{" + body + "}";
    }
}
