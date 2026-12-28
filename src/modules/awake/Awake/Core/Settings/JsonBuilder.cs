// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Awake.Core.Settings
{
    /// <summary>
    /// Puts JSON text together.
    /// </summary>
    /// <remarks>
    /// The values come out the way System.Text.Json writes them with its default options, byte
    /// for byte, because the files Awake writes are the files the rest of PowerToys writes. That
    /// goes for which characters of a string are escaped and how, and for how a date and time is
    /// spelled. Unit tests hold the two against each other.
    /// </remarks>
    internal struct JsonBuilder
    {
        private const int TicksPerSecond = 10_000_000;

        private byte[] _buffer;
        private int _length;

        /// <summary>
        /// Initializes a new instance of the <see cref="JsonBuilder"/> struct.
        /// </summary>
        /// <param name="capacity">How many bytes to make room for to begin with.</param>
        internal JsonBuilder(int capacity)
        {
            _buffer = new byte[capacity];
            _length = 0;
        }

        /// <summary>
        /// Appends text that is JSON already: punctuation and the names of members.
        /// </summary>
        internal void Append(ReadOnlySpan<byte> json)
        {
            EnsureCapacity(json.Length);
            json.CopyTo(_buffer.AsSpan(_length));
            _length += json.Length;
        }

        internal void AppendBoolean(bool value)
        {
            Append(value ? "true"u8 : "false"u8);
        }

        internal void AppendNumber(long value)
        {
            if (value < 0)
            {
                AppendByte((byte)'-');
                value = -value;
            }

            AppendDigits(value, 1);
        }

        /// <summary>
        /// Appends a string, or <c>null</c>.
        /// </summary>
        internal void AppendString(string? text)
        {
            if (text == null)
            {
                Append("null"u8);
                return;
            }

            // The longest escape sequence has six characters.
            EnsureCapacity((text.Length * 6) + 2);
            _buffer[_length++] = (byte)'"';

            for (int i = 0; i < text.Length; i++)
            {
                char value = text[i];

                if (IsWrittenAsIs(value))
                {
                    _buffer[_length++] = (byte)value;
                    continue;
                }

                switch (value)
                {
                    case '\b':
                        AppendEscape((byte)'b');
                        continue;

                    case '\t':
                        AppendEscape((byte)'t');
                        continue;

                    case '\n':
                        AppendEscape((byte)'n');
                        continue;

                    case '\f':
                        AppendEscape((byte)'f');
                        continue;

                    case '\r':
                        AppendEscape((byte)'r');
                        continue;

                    case '\\':
                        AppendEscape((byte)'\\');
                        continue;
                }

                if (char.IsSurrogate(value))
                {
                    if (char.IsHighSurrogate(value) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        // A character outside the basic plane is written as its two halves.
                        AppendUnicodeEscape(value);
                        AppendUnicodeEscape(text[++i]);
                        continue;
                    }

                    // Half a character is not a character.
                    value = '\uFFFD';
                }

                AppendUnicodeEscape(value);
            }

            _buffer[_length++] = (byte)'"';
        }

        /// <summary>
        /// Appends a date and time as a string in the round-trip format, such as
        /// <c>"2026-12-27T02:28:56.0494975-08:00"</c>. The zeros at the end of the fraction of
        /// the second are left out, and with them the fraction itself when it is zero.
        /// </summary>
        internal void AppendDateTimeOffset(DateTimeOffset value)
        {
            AppendByte((byte)'"');
            AppendDigits(value.Year, 4);
            AppendByte((byte)'-');
            AppendDigits(value.Month, 2);
            AppendByte((byte)'-');
            AppendDigits(value.Day, 2);
            AppendByte((byte)'T');
            AppendDigits(value.Hour, 2);
            AppendByte((byte)':');
            AppendDigits(value.Minute, 2);
            AppendByte((byte)':');
            AppendDigits(value.Second, 2);

            int fraction = (int)(value.Ticks % TicksPerSecond);
            if (fraction != 0)
            {
                int digits = 7;
                while (fraction % 10 == 0)
                {
                    fraction /= 10;
                    digits--;
                }

                AppendByte((byte)'.');
                AppendDigits(fraction, digits);
            }

            long offsetMinutes = value.Offset.Ticks / (60L * TicksPerSecond);
            if (offsetMinutes < 0)
            {
                AppendByte((byte)'-');
                offsetMinutes = -offsetMinutes;
            }
            else
            {
                AppendByte((byte)'+');
            }

            AppendDigits(offsetMinutes / 60, 2);
            AppendByte((byte)':');
            AppendDigits(offsetMinutes % 60, 2);
            AppendByte((byte)'"');
        }

        internal readonly byte[] ToArray()
        {
            return _buffer.AsSpan(0, _length).ToArray();
        }

        // System.Text.Json writes the printable ASCII characters as they are, except those that
        // mean something to JSON, HTML or script. Everything else it escapes.
        private static bool IsWrittenAsIs(char value)
        {
            if (value < 0x20 || value > 0x7E)
            {
                return false;
            }

            switch (value)
            {
                case '"':
                case '&':
                case '\'':
                case '+':
                case '<':
                case '>':
                case '\\':
                case '`':
                    return false;

                default:
                    return true;
            }
        }

        private static byte HexadecimalDigit(int value)
        {
            return (byte)(value < 10 ? '0' + value : 'A' + value - 10);
        }

        private void AppendByte(byte value)
        {
            EnsureCapacity(1);
            _buffer[_length++] = value;
        }

        // The callers of the next two have made room already.
        private void AppendEscape(byte value)
        {
            _buffer[_length++] = (byte)'\\';
            _buffer[_length++] = value;
        }

        private void AppendUnicodeEscape(char value)
        {
            _buffer[_length++] = (byte)'\\';
            _buffer[_length++] = (byte)'u';
            _buffer[_length++] = HexadecimalDigit(value >> 12);
            _buffer[_length++] = HexadecimalDigit((value >> 8) & 0xF);
            _buffer[_length++] = HexadecimalDigit((value >> 4) & 0xF);
            _buffer[_length++] = HexadecimalDigit(value & 0xF);
        }

        // Appends a number that is not negative, with zeros in front to make up the width.
        private void AppendDigits(long value, int width)
        {
            int count = 1;
            for (long rest = value; rest >= 10; rest /= 10)
            {
                count++;
            }

            if (count < width)
            {
                count = width;
            }

            EnsureCapacity(count);

            for (int i = count - 1; i >= 0; i--)
            {
                _buffer[_length + i] = (byte)('0' + (value % 10));
                value /= 10;
            }

            _length += count;
        }

        private void EnsureCapacity(int additional)
        {
            if (_length + additional > _buffer.Length)
            {
                Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _length + additional));
            }
        }
    }
}
