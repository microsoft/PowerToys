// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Text;

namespace Awake.Core.Settings
{
    /// <summary>
    /// Walks through JSON text.
    /// </summary>
    /// <remarks>
    /// <para>The files Awake reads are a few hundred bytes of JSON with a fixed shape. Reading
    /// them here, in a few loops over the bytes, takes a fraction of the time it takes to load a
    /// JSON library, let alone a serializer; it used to be the most expensive part of reading the
    /// settings.</para>
    /// <para>The files are shared with the rest of PowerToys, which reads them with
    /// System.Text.Json. So this is exactly as strict as System.Text.Json is with its default
    /// options: the same text is valid, the same values are accepted for a number or a date, and
    /// nesting may go as deep. Unit tests hold the two against each other.</para>
    /// <para>Nothing in here throws. Every method reports whether the text was what it had to
    /// be; once one returns false the text is not valid and the scanner is of no further
    /// use.</para>
    /// </remarks>
    internal ref struct JsonScanner
    {
        // As deep as System.Text.Json goes by default.
        private const int MaximumDepth = 64;

        private const int TicksPerSecond = 10_000_000;

        // As many digits as System.Text.Json reads of the fraction of a second, and as many of
        // them as a date and time can hold.
        private const int MaximumFractionDigits = 16;
        private const int SignificantFractionDigits = 7;

        private readonly ReadOnlySpan<byte> _json;
        private int _position;
        private int _depth;

        /// <summary>
        /// Initializes a new instance of the <see cref="JsonScanner"/> struct.
        /// </summary>
        /// <param name="json">The text, which has to be valid UTF-8.</param>
        internal JsonScanner(ReadOnlySpan<byte> json)
        {
            _json = json;
            _position = 0;
            _depth = 0;
        }

        /// <summary>
        /// Returns whether nothing but white space is left.
        /// </summary>
        internal bool IsAtEnd()
        {
            SkipWhiteSpace();
            return _position == _json.Length;
        }

        /// <summary>
        /// Returns whether the value that comes next is <c>null</c>, without reading it.
        /// </summary>
        internal bool IsNull()
        {
            SkipWhiteSpace();
            return _position < _json.Length && _json[_position] == (byte)'n';
        }

        /// <summary>
        /// Reads the start of an object. Its members are then read with
        /// <see cref="TryNextMember"/>.
        /// </summary>
        internal bool TryBeginObject()
        {
            SkipWhiteSpace();

            if (_position >= _json.Length || _json[_position] != (byte)'{' || _depth >= MaximumDepth)
            {
                return false;
            }

            _position++;
            _depth++;
            return true;
        }

        /// <summary>
        /// Reads up to the value of the next member of the object being read, or the end of the
        /// object.
        /// </summary>
        /// <param name="first">true before the first member; the scanner keeps it up to date.</param>
        /// <param name="name">The name of the member, without quotation marks and with every
        /// escape sequence resolved.</param>
        /// <param name="end">true when the object has no further member.</param>
        internal bool TryNextMember(ref bool first, out ReadOnlySpan<byte> name, out bool end)
        {
            name = default;

            if (!TryNextMemberName(ref first, out int start, out int length, out bool escaped, out end))
            {
                return false;
            }

            if (end)
            {
                return true;
            }

            name = _json.Slice(start, length);

            if (escaped)
            {
                if (!TryUnescape(name, out byte[]? unescaped))
                {
                    return false;
                }

                name = unescaped;
            }

            return true;
        }

        /// <summary>
        /// Reads <c>null</c>.
        /// </summary>
        internal bool TryReadNull()
        {
            return TryReadLiteral("null"u8);
        }

        /// <summary>
        /// Reads <c>true</c> or <c>false</c>.
        /// </summary>
        internal bool TryReadBoolean(out bool value)
        {
            if (TryReadLiteral("true"u8))
            {
                value = true;
                return true;
            }

            value = false;
            return TryReadLiteral("false"u8);
        }

        /// <summary>
        /// Reads a whole number that fits a 32-bit signed integer.
        /// </summary>
        internal bool TryReadInt32(out int value)
        {
            value = 0;

            if (!TryReadInteger(out bool negative, out ulong magnitude) || magnitude > (negative ? 2147483648UL : int.MaxValue))
            {
                return false;
            }

            value = negative ? (int)-(long)magnitude : (int)magnitude;
            return true;
        }

        /// <summary>
        /// Reads a whole number that fits a 32-bit unsigned integer. A minus sign is not
        /// accepted, not even in front of zero.
        /// </summary>
        internal bool TryReadUInt32(out uint value)
        {
            value = 0;

            if (!TryReadInteger(out bool negative, out ulong magnitude) || negative || magnitude > uint.MaxValue)
            {
                return false;
            }

            value = (uint)magnitude;
            return true;
        }

        /// <summary>
        /// Reads a string, or <c>null</c>.
        /// </summary>
        internal bool TryReadString(out string? value)
        {
            value = null;

            if (IsNull())
            {
                return TryReadNull();
            }

            if (!TryReadStringBytes(out ReadOnlySpan<byte> text))
            {
                return false;
            }

            value = Encoding.UTF8.GetString(text);
            return true;
        }

        /// <summary>
        /// Reads a string that holds a date and time in the ISO 8601 form System.Text.Json
        /// understands: <c>2026-12-27</c>, <c>2026-12-27T02:28</c>, <c>2026-12-27T02:28:56</c> or
        /// <c>2026-12-27T02:28:56.0494975</c>, each of the last three followed, or not, by
        /// <c>Z</c>, <c>-08</c> or <c>-08:00</c>. Without any of those the time is local time.
        /// </summary>
        internal bool TryReadDateTimeOffset(out DateTimeOffset value)
        {
            value = default;
            return TryReadStringBytes(out ReadOnlySpan<byte> text) && TryParseDateTimeOffset(text, out value);
        }

        /// <summary>
        /// Reads past a value of any kind, making sure that it is valid.
        /// </summary>
        internal bool TrySkipValue()
        {
            if (_position >= _json.Length)
            {
                return false;
            }

            switch (_json[_position])
            {
                case (byte)'"':
                    return TryScanString(out _, out _, out _);

                case (byte)'{':
                    return TrySkipObject();

                case (byte)'[':
                    return TrySkipArray();

                case (byte)'t':
                    return TryReadLiteral("true"u8);

                case (byte)'f':
                    return TryReadLiteral("false"u8);

                case (byte)'n':
                    return TryReadLiteral("null"u8);

                default:
                    return TryScanNumber(out _, out _);
            }
        }

        // Resolves the escape sequences of a string. System.Text.Json does this for every string
        // it hands out, and refuses the string when half of a surrogate pair stands alone.
        private static bool TryUnescape(ReadOnlySpan<byte> text, out byte[]? unescaped)
        {
            unescaped = null;

            // An escape sequence is never shorter than what it stands for.
            byte[] buffer = new byte[text.Length];
            int length = 0;

            for (int index = 0; index < text.Length; index++)
            {
                byte value = text[index];
                if (value != (byte)'\\')
                {
                    buffer[length++] = value;
                    continue;
                }

                // What follows a backslash has been checked when the string was scanned.
                value = text[++index];

                switch (value)
                {
                    case (byte)'b':
                        buffer[length++] = (byte)'\b';
                        continue;

                    case (byte)'f':
                        buffer[length++] = (byte)'\f';
                        continue;

                    case (byte)'n':
                        buffer[length++] = (byte)'\n';
                        continue;

                    case (byte)'r':
                        buffer[length++] = (byte)'\r';
                        continue;

                    case (byte)'t':
                        buffer[length++] = (byte)'\t';
                        continue;

                    case (byte)'u':
                        break;

                    default:
                        // A quotation mark, a backslash or a slash.
                        buffer[length++] = value;
                        continue;
                }

                int scalar = ParseHexadecimal(text, index + 1);
                index += 4;

                if (scalar >= 0xD800 && scalar <= 0xDFFF)
                {
                    // The first half of a surrogate pair has to be followed by the second half.
                    if (scalar >= 0xDC00 || text.Length < index + 7 || text[index + 1] != (byte)'\\' || text[index + 2] != (byte)'u')
                    {
                        return false;
                    }

                    int low = ParseHexadecimal(text, index + 3);
                    index += 6;

                    if (low < 0xDC00 || low > 0xDFFF)
                    {
                        return false;
                    }

                    scalar = 0x10000 + ((scalar - 0xD800) << 10) + (low - 0xDC00);
                }

                if (scalar < 0x80)
                {
                    buffer[length++] = (byte)scalar;
                }
                else if (scalar < 0x800)
                {
                    buffer[length++] = (byte)(0xC0 | (scalar >> 6));
                    buffer[length++] = (byte)(0x80 | (scalar & 0x3F));
                }
                else if (scalar < 0x10000)
                {
                    buffer[length++] = (byte)(0xE0 | (scalar >> 12));
                    buffer[length++] = (byte)(0x80 | ((scalar >> 6) & 0x3F));
                    buffer[length++] = (byte)(0x80 | (scalar & 0x3F));
                }
                else
                {
                    buffer[length++] = (byte)(0xF0 | (scalar >> 18));
                    buffer[length++] = (byte)(0x80 | ((scalar >> 12) & 0x3F));
                    buffer[length++] = (byte)(0x80 | ((scalar >> 6) & 0x3F));
                    buffer[length++] = (byte)(0x80 | (scalar & 0x3F));
                }
            }

            unescaped = length == buffer.Length ? buffer : buffer.AsSpan(0, length).ToArray();
            return true;
        }

        private static int ParseHexadecimal(ReadOnlySpan<byte> text, int start)
        {
            int value = 0;

            for (int i = 0; i < 4; i++)
            {
                value = (value << 4) | HexadecimalValue(text[start + i]);
            }

            return value;
        }

        // The value of a hexadecimal digit, or -1.
        private static int HexadecimalValue(byte digit)
        {
            if (digit >= (byte)'0' && digit <= (byte)'9')
            {
                return digit - (byte)'0';
            }

            // Lower case and upper case differ in one bit.
            int letter = digit | 0x20;
            return letter >= 'a' && letter <= 'f' ? letter - 'a' + 10 : -1;
        }

        private static bool TryParseDateTimeOffset(ReadOnlySpan<byte> text, out DateTimeOffset value)
        {
            value = default;

            // yyyy-MM-dd
            if (text.Length < 10 ||
                !TryParseDigits(text, 0, 4, out int year) || text[4] != (byte)'-' ||
                !TryParseDigits(text, 5, 2, out int month) || text[7] != (byte)'-' ||
                !TryParseDigits(text, 8, 2, out int day))
            {
                return false;
            }

            int hour = 0;
            int minute = 0;
            int second = 0;
            int fraction = 0;
            byte offsetSign = 0;
            int offsetHours = 0;
            int offsetMinutes = 0;

            if (text.Length > 10)
            {
                // THH:mm
                if (text.Length < 16 || text[10] != (byte)'T' || text[13] != (byte)':' ||
                    !TryParseDigits(text, 11, 2, out hour) || !TryParseDigits(text, 14, 2, out minute))
                {
                    return false;
                }

                int index = 16;

                if (index < text.Length && text[index] == (byte)':')
                {
                    // :ss
                    if (text.Length < 19 || !TryParseDigits(text, 17, 2, out second))
                    {
                        return false;
                    }

                    index = 19;

                    if (index < text.Length && text[index] == (byte)'.')
                    {
                        // The fraction of the second. Something has to follow the point; that it
                        // need not be a digit is how System.Text.Json has it.
                        index++;
                        if (index >= text.Length)
                        {
                            return false;
                        }

                        int digits = 0;
                        int fractionEnd = Math.Min(index + MaximumFractionDigits, text.Length);

                        while (index < fractionEnd && text[index] >= (byte)'0' && text[index] <= (byte)'9')
                        {
                            if (digits < SignificantFractionDigits)
                            {
                                fraction = (fraction * 10) + (text[index] - (byte)'0');
                                digits++;
                            }

                            index++;
                        }

                        for (; digits < SignificantFractionDigits; digits++)
                        {
                            fraction *= 10;
                        }
                    }
                }

                if (index < text.Length)
                {
                    offsetSign = text[index++];
                    int rest = text.Length - index;

                    if (offsetSign == (byte)'Z')
                    {
                        if (rest != 0)
                        {
                            return false;
                        }
                    }
                    else if (offsetSign == (byte)'+' || offsetSign == (byte)'-')
                    {
                        // HH or HH:mm
                        if ((rest != 2 && rest != 5) || !TryParseDigits(text, index, 2, out offsetHours))
                        {
                            return false;
                        }

                        if (rest == 5 && (text[index + 2] != (byte)':' || !TryParseDigits(text, index + 3, 2, out offsetMinutes)))
                        {
                            return false;
                        }
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            // 24:00:00 is the end of a day, which is the start of the next one. System.Text.Json
            // reads it as that from .NET 11 on, when nothing but zeros follows the hour.
            bool isEndOfDay = hour == 24 && minute == 0 && second == 0 && fraction == 0;
            if (isEndOfDay)
            {
                hour = 0;
            }

            if (year == 0 || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) ||
                hour > 23 || minute > 59 || second > 59)
            {
                return false;
            }

            long ticks = new DateTime(year, month, day, hour, minute, second).Ticks + fraction;

            if (isEndOfDay)
            {
                ticks += TimeSpan.TicksPerDay;
                if (ticks > DateTime.MaxValue.Ticks)
                {
                    return false;
                }
            }

            if (offsetSign == 0)
            {
                // No offset: local time, whatever the offset of local time is at that moment.
                try
                {
                    value = new DateTimeOffset(new DateTime(ticks, DateTimeKind.Local));
                    return true;
                }
                catch (ArgumentOutOfRangeException)
                {
                    return false;
                }
            }

            if (offsetHours > 14 || offsetMinutes > 59 || (offsetHours == 14 && offsetMinutes != 0))
            {
                return false;
            }

            long offsetTicks = ((offsetHours * 60L) + offsetMinutes) * 60 * TicksPerSecond;
            if (offsetSign == (byte)'-')
            {
                offsetTicks = -offsetTicks;
            }

            // The moment has to exist once the offset is taken away.
            long utcTicks = ticks - offsetTicks;
            if (utcTicks < DateTime.MinValue.Ticks || utcTicks > DateTime.MaxValue.Ticks)
            {
                return false;
            }

            value = new DateTimeOffset(ticks, new TimeSpan(offsetTicks));
            return true;
        }

        private static bool TryParseDigits(ReadOnlySpan<byte> text, int start, int count, out int value)
        {
            value = 0;

            for (int i = 0; i < count; i++)
            {
                int digit = text[start + i] - (byte)'0';
                if ((uint)digit > 9)
                {
                    return false;
                }

                value = (value * 10) + digit;
            }

            return true;
        }

        // Reads up to the value of the next member of an object, or the end of the object, and
        // reports where the name of the member is.
        private bool TryNextMemberName(ref bool first, out int start, out int length, out bool escaped, out bool end)
        {
            start = 0;
            length = 0;
            escaped = false;
            end = false;

            SkipWhiteSpace();
            if (_position >= _json.Length)
            {
                return false;
            }

            if (_json[_position] == (byte)'}')
            {
                _position++;
                _depth--;
                end = true;
                return true;
            }

            if (!first)
            {
                if (_json[_position] != (byte)',')
                {
                    return false;
                }

                // A name has to follow the comma; the end of the object may not.
                _position++;
                SkipWhiteSpace();
            }

            first = false;

            if (!TryScanString(out start, out length, out escaped))
            {
                return false;
            }

            SkipWhiteSpace();
            if (_position >= _json.Length || _json[_position] != (byte)':')
            {
                return false;
            }

            _position++;
            SkipWhiteSpace();
            return true;
        }

        // Reads a string and resolves its escape sequences.
        private bool TryReadStringBytes(out ReadOnlySpan<byte> text)
        {
            text = default;

            if (!TryScanString(out int start, out int length, out bool escaped))
            {
                return false;
            }

            text = _json.Slice(start, length);

            if (escaped)
            {
                if (!TryUnescape(text, out byte[]? unescaped))
                {
                    return false;
                }

                text = unescaped;
            }

            return true;
        }

        // Reads a string and reports where its content is, between the quotation marks.
        private bool TryScanString(out int start, out int length, out bool escaped)
        {
            start = 0;
            length = 0;
            escaped = false;

            if (_position >= _json.Length || _json[_position] != (byte)'"')
            {
                return false;
            }

            int index = _position + 1;

            while (index < _json.Length)
            {
                byte value = _json[index];

                if (value == (byte)'"')
                {
                    start = _position + 1;
                    length = index - start;
                    _position = index + 1;
                    return true;
                }

                if (value < 0x20)
                {
                    // Control characters have to be escaped.
                    return false;
                }

                if (value == (byte)'\\')
                {
                    escaped = true;
                    index++;

                    if (index >= _json.Length)
                    {
                        return false;
                    }

                    switch (_json[index])
                    {
                        case (byte)'"':
                        case (byte)'\\':
                        case (byte)'/':
                        case (byte)'b':
                        case (byte)'f':
                        case (byte)'n':
                        case (byte)'r':
                        case (byte)'t':
                            break;

                        case (byte)'u':
                            if (_json.Length - index < 5 ||
                                HexadecimalValue(_json[index + 1]) < 0 || HexadecimalValue(_json[index + 2]) < 0 ||
                                HexadecimalValue(_json[index + 3]) < 0 || HexadecimalValue(_json[index + 4]) < 0)
                            {
                                return false;
                            }

                            index += 4;
                            break;

                        default:
                            return false;
                    }
                }

                index++;
            }

            return false;
        }

        // Reads a number that has neither a fraction nor an exponent. However it is written,
        // System.Text.Json takes nothing else for an integer.
        private bool TryReadInteger(out bool negative, out ulong magnitude)
        {
            negative = false;
            magnitude = 0;

            int start = _position;

            if (!TryScanNumber(out int length, out bool whole) || !whole)
            {
                return false;
            }

            if (_json[start] == (byte)'-')
            {
                negative = true;
                start++;
                length--;
            }

            // Every number that matters here has ten digits at most.
            if (length > 10)
            {
                return false;
            }

            for (int i = 0; i < length; i++)
            {
                magnitude = (magnitude * 10) + (uint)(_json[start + i] - (byte)'0');
            }

            return true;
        }

        // Reads a number: -?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?
        private bool TryScanNumber(out int length, out bool whole)
        {
            length = 0;
            whole = true;

            int index = _position;

            if (index < _json.Length && _json[index] == (byte)'-')
            {
                index++;
            }

            int digits = CountDigits(index);
            if (digits == 0 || (digits > 1 && _json[index] == (byte)'0'))
            {
                return false;
            }

            index += digits;

            if (index < _json.Length && _json[index] == (byte)'.')
            {
                whole = false;
                digits = CountDigits(index + 1);
                if (digits == 0)
                {
                    return false;
                }

                index += digits + 1;
            }

            if (index < _json.Length && (_json[index] == (byte)'e' || _json[index] == (byte)'E'))
            {
                whole = false;
                index++;

                if (index < _json.Length && (_json[index] == (byte)'+' || _json[index] == (byte)'-'))
                {
                    index++;
                }

                digits = CountDigits(index);
                if (digits == 0)
                {
                    return false;
                }

                index += digits;
            }

            if (!IsEndOfValue(index))
            {
                return false;
            }

            length = index - _position;
            _position = index;
            return true;
        }

        private bool TryReadLiteral(ReadOnlySpan<byte> literal)
        {
            if (_json.Length - _position < literal.Length ||
                !_json.Slice(_position, literal.Length).SequenceEqual(literal) ||
                !IsEndOfValue(_position + literal.Length))
            {
                return false;
            }

            _position += literal.Length;
            return true;
        }

        private bool TrySkipObject()
        {
            if (!TryBeginObject())
            {
                return false;
            }

            bool first = true;

            while (true)
            {
                if (!TryNextMemberName(ref first, out _, out _, out _, out bool end))
                {
                    return false;
                }

                if (end)
                {
                    return true;
                }

                if (!TrySkipValue())
                {
                    return false;
                }
            }
        }

        private bool TrySkipArray()
        {
            if (_depth >= MaximumDepth)
            {
                return false;
            }

            _position++;
            _depth++;

            SkipWhiteSpace();
            if (_position < _json.Length && _json[_position] == (byte)']')
            {
                _position++;
                _depth--;
                return true;
            }

            while (true)
            {
                if (!TrySkipValue())
                {
                    return false;
                }

                SkipWhiteSpace();
                if (_position >= _json.Length)
                {
                    return false;
                }

                if (_json[_position] == (byte)']')
                {
                    _position++;
                    _depth--;
                    return true;
                }

                if (_json[_position] != (byte)',')
                {
                    return false;
                }

                // A value has to follow the comma; the end of the array may not.
                _position++;
                SkipWhiteSpace();
            }
        }

        private readonly int CountDigits(int start)
        {
            int index = start;

            while (index < _json.Length && _json[index] >= (byte)'0' && _json[index] <= (byte)'9')
            {
                index++;
            }

            return index - start;
        }

        // Whether a number or a literal ends at the position, rather than running into something.
        private readonly bool IsEndOfValue(int position)
        {
            if (position >= _json.Length)
            {
                return true;
            }

            byte value = _json[position];
            return value == (byte)',' || value == (byte)'}' || value == (byte)']' ||
                   value == (byte)' ' || value == (byte)'\t' || value == (byte)'\r' || value == (byte)'\n';
        }

        private void SkipWhiteSpace()
        {
            while (_position < _json.Length)
            {
                byte value = _json[_position];
                if (value != (byte)' ' && value != (byte)'\t' && value != (byte)'\r' && value != (byte)'\n')
                {
                    break;
                }

                _position++;
            }
        }
    }
}
