// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

using Awake.Core.Native;

namespace Awake.Core
{
    /// <summary>
    /// Writes the Awake log.
    /// </summary>
    /// <remarks>
    /// <para>The file, its location and the format of every entry are the ones the shared PowerToys
    /// logger (ManagedCommon.Logger) produces, so existing tooling and bug report instructions keep
    /// working: <c>%LOCALAPPDATA%\Microsoft\PowerToys\Awake\Logs\[version]\Log_[date].log</c>.</para>
    /// <para>What differs is when the work happens. Logging an entry only records it in memory, which
    /// costs a few nanoseconds; the entries are formatted and written to disk in one go when
    /// <see cref="Flush"/> runs. While Awake starts, the entries are held back, so that nothing on
    /// the way to keeping the computer awake waits for the log file; they are written as soon as
    /// Awake is up, see <see cref="Release"/>. From then on Awake writes what it has before it waits
    /// for another program and when it is done with what it was doing. Errors are written right
    /// away, always, and everything is before Awake exits.</para>
    /// <para>The console window that Awake opens when it is started on its own shows the same
    /// entries. A console window belongs to its user: while they select text in it, scroll it or
    /// have its output paused, Windows holds back whoever writes to it, for as long as that goes
    /// on. Awake has one thread to do its work on, so that thread never writes to the console. It
    /// leaves the text for a thread of the Windows thread pool, borrowed for as long as there is
    /// text to show: whatever state the window is in, Awake keeps the computer awake and answers
    /// its tray icon.</para>
    /// </remarks>
    internal static class Logger
    {
        // How much text may wait for a console window that does not take any, and how much of it
        // is kept once that is reached. The log file has all of it either way.
        internal const int MaximumConsoleBacklog = 64 * 1024;
        internal const int ConsoleBacklogKept = 32 * 1024;
        internal const string ConsoleBacklogNote = "    [...] The console window did not take text for a while. The log file has the entries left out here.\r\n";

        private const string LogFolderName = "Logs";

        private const string InfoLevel = "Info";
        private const string ErrorLevel = "Error";

        // The most characters handed to the console in one call.
        private const int ConsoleChunkLength = 8 * 1024;

        private const long TicksPerDay = 864_000_000_000;

        // The difference between the FILETIME epoch (1601) and the DateTime epoch (0001), in ticks.
        private const long FileTimeOffset = 504_911_232_000_000_000;

        private static readonly Lock _gate = new();

        private static Entry[] _entries = new Entry[64];
        private static int _count;

        // Whether the entries being logged are also meant for the console window, the window
        // itself, the text that waits to be shown in it (the window is opened after Awake has
        // started), and whether a thread pool thread is showing it.
        private static bool _consoleEnabled;
        private static bool _consolePaused;
        private static nint _console;
        private static StringBuilder? _consolePending;
        private static bool _consoleWriting;

        private static nint _file;
        private static string? _logDirectory;

        // Whether entries wait for Awake to be up before they are written.
        private static bool _held = true;

        internal static void LogInfo(string? message, [CallerMemberName] string memberName = "", [CallerFilePath] string sourceFilePath = "", [CallerLineNumber] int sourceLineNumber = 0)
        {
            Add(InfoLevel, message, memberName, sourceFilePath, sourceLineNumber);
        }

        internal static void LogError(string? message, [CallerMemberName] string memberName = "", [CallerFilePath] string sourceFilePath = "", [CallerLineNumber] int sourceLineNumber = 0)
        {
            Add(ErrorLevel, message, memberName, sourceFilePath, sourceLineNumber);
        }

        /// <summary>
        /// Marks the point from which entries are also shown in the console window that Awake opens
        /// when it is started on its own. The window itself is created later, see
        /// <see cref="AttachConsole"/>; entries logged in between are shown as soon as it exists.
        /// </summary>
        internal static void BeginConsoleOutput()
        {
            lock (_gate)
            {
                _consoleEnabled = true;
            }
        }

        /// <summary>
        /// Keeps the entries logged from now on out of the console window, or lets them in again.
        /// </summary>
        internal static void PauseConsoleOutput(bool pause)
        {
            lock (_gate)
            {
                _consolePaused = pause;
            }
        }

        /// <summary>
        /// Sets the console window that shows the entries, and has it show the ones that have been
        /// waiting for it.
        /// </summary>
        internal static void AttachConsole(nint consoleOutputHandle)
        {
            Flush();

            lock (_gate)
            {
                _console = consoleOutputHandle;
                StartConsoleWriter();
            }
        }

        /// <summary>
        /// Ends the holding back of entries while Awake starts: writes the ones there are, and has
        /// <see cref="FlushUnlessHeld"/> write the ones to come.
        /// </summary>
        internal static void Release()
        {
            _held = false;
            Flush();
        }

        /// <summary>
        /// Writes the pending entries, unless Awake is still starting. Called before Awake waits
        /// for another program, which can take long, and when it is done with a message: what the
        /// log file says is then never behind by more than what Awake is doing at the moment.
        /// </summary>
        internal static void FlushUnlessHeld()
        {
            if (!_held && _count != 0)
            {
                Flush();
            }
        }

        /// <summary>
        /// Returns the folder that holds the log folders of every Awake version.
        /// </summary>
        internal static string GetLogRootDirectory()
        {
            return Path.Combine(Constants.GetAppDataDirectory(), Constants.AppName, LogFolderName);
        }

        /// <summary>
        /// Returns the folder for this version's log files, the same one ManagedCommon.Logger uses.
        /// </summary>
        internal static string GetLogDirectory()
        {
            return _logDirectory ??= GetLogDirectory(Constants.GetAppDataDirectory());
        }

        /// <summary>
        /// Returns the folder for this version's log files below the given PowerToys data folder.
        /// </summary>
        internal static string GetLogDirectory(string appDataDirectory)
        {
            return Path.Combine(appDataDirectory, Constants.AppName, LogFolderName, Constants.GetVersion());
        }

        /// <summary>
        /// Formats the pending entries and appends them to the log file, and has the console window
        /// show them when there is one.
        /// </summary>
        internal static void Flush()
        {
            lock (_gate)
            {
                if (_count == 0)
                {
                    return;
                }

                try
                {
                    StringBuilder fileText = new(_count * 96);
                    bool consoleText = false;

                    for (int i = 0; i < _count; i++)
                    {
                        int start = fileText.Length;
                        Format(fileText, in _entries[i]);

                        if (_entries[i].Console)
                        {
                            (_consolePending ??= new StringBuilder()).Append(fileText, start, fileText.Length - start);
                            consoleText = true;
                        }
                    }

                    if (consoleText)
                    {
                        LimitConsoleBacklog(_consolePending!);
                        StartConsoleWriter();
                    }

                    string content = fileText.ToString();
                    WriteToFile(content, _entries[0].UtcTicks);

                    // Whoever debugs Awake sees the entries as well, as with the shared logger.
                    if (Debugger.IsAttached)
                    {
                        Debugger.Log(0, null, content);
                    }
                }
                catch (Exception)
                {
                    // Logging must never take Awake down.
                }

                Array.Clear(_entries, 0, _count);
                _count = 0;
            }
        }

        /// <summary>
        /// Appends an entry to the text, exactly as ManagedCommon.Logger writes it; a unit test
        /// holds the two against each other.
        /// </summary>
        /// <example><code>
        /// [12:34:56.7890123] [Info] Program.cs::Main::42
        ///     The message.
        /// </code></example>
        /// <param name="text">The text to append to.</param>
        /// <param name="timeOfDay">The local time of the entry, in ticks since midnight.</param>
        /// <param name="level">The kind of entry.</param>
        /// <param name="message">What the entry says.</param>
        /// <param name="memberName">The member that logged the entry.</param>
        /// <param name="sourceFilePath">The source file of that member.</param>
        /// <param name="sourceLineNumber">The line in that file.</param>
        internal static void FormatEntry(StringBuilder text, long timeOfDay, string level, string? message, string memberName, string sourceFilePath, int sourceLineNumber)
        {
            int hours = (int)(timeOfDay / 36_000_000_000);
            int minutes = (int)((timeOfDay / 600_000_000) % 60);
            int seconds = (int)((timeOfDay / 10_000_000) % 60);
            int fraction = (int)(timeOfDay % 10_000_000);

            text.Append('[');
            AppendPadded(text, hours, 2);
            text.Append(':');
            AppendPadded(text, minutes, 2);
            text.Append(':');
            AppendPadded(text, seconds, 2);

            // As a time span writes itself: without the fraction of a second when there is none.
            if (fraction != 0)
            {
                text.Append('.');
                AppendPadded(text, fraction, 7);
            }

            text.Append("] [").Append(level).Append("] ");

            string fileName = Path.GetFileName(sourceFilePath);
            text.Append(string.IsNullOrEmpty(fileName) ? "Unknown" : fileName);
            text.Append("::").Append(memberName).Append("::");
            AppendPadded(text, sourceLineNumber, 1);
            text.Append("\r\n");

            // An entry with an empty message has the heading only. One with no message at all gets
            // its second line, with nothing on it: so the shared logger has it.
            if (message == null || message.Length != 0)
            {
                text.Append("    ").Append(message).Append("\r\n");
            }
        }

        /// <summary>
        /// Keeps the text that waits for a console window within bounds. A window that takes no
        /// text for long must not make Awake hold on to ever more of it: the oldest entries are
        /// let go, and the window says so.
        /// </summary>
        internal static void LimitConsoleBacklog(StringBuilder pending)
        {
            if (pending.Length <= MaximumConsoleBacklog)
            {
                return;
            }

            string text = pending.ToString();

            // An entry begins on a line of its own, with the bracket in front of its time.
            int cut = text.IndexOf("\n[", text.Length - ConsoleBacklogKept, StringComparison.Ordinal);

            pending.Clear();
            pending.Append(ConsoleBacklogNote);

            if (cut >= 0)
            {
                pending.Append(text, cut + 1, text.Length - cut - 1);
            }
        }

        private static void Add(string level, string? message, string memberName, string sourceFilePath, int sourceLineNumber)
        {
            lock (_gate)
            {
                if (_count == _entries.Length)
                {
                    Array.Resize(ref _entries, _count * 2);
                }

                ref Entry entry = ref _entries[_count++];
                entry.UtcTicks = DateTime.UtcNow.Ticks;
                entry.Level = level;
                entry.Message = message;
                entry.MemberName = memberName;
                entry.SourceFilePath = sourceFilePath;
                entry.SourceLineNumber = sourceLineNumber;
                entry.Console = _consoleEnabled && !_consolePaused;
            }

            // Errors are worth the write right now: something is wrong and Awake might not get the
            // chance to write them later.
            if (ReferenceEquals(level, ErrorLevel))
            {
                Flush();
            }
        }

        private static void Format(StringBuilder text, in Entry entry)
        {
            FormatEntry(text, ToLocalTicks(entry.UtcTicks) % TicksPerDay, entry.Level, entry.Message, entry.MemberName, entry.SourceFilePath, entry.SourceLineNumber);
        }

        private static void AppendPadded(StringBuilder text, int value, int width)
        {
            Span<char> digits = stackalloc char[10];
            int position = digits.Length;

            do
            {
                digits[--position] = (char)('0' + (value % 10));
                value /= 10;
            }
            while (value != 0);

            while (digits.Length - position < width)
            {
                digits[--position] = '0';
            }

            text.Append(digits.Slice(position));
        }

        private static unsafe long ToLocalTicks(long utcTicks)
        {
            long fileTime = utcTicks - FileTimeOffset;
            long localFileTime;
            return Bridge.FileTimeToLocalFileTime(&fileTime, &localFileTime) != 0 ? localFileTime + FileTimeOffset : utcTicks;
        }

        // Has a thread of the Windows thread pool show the waiting text, unless one is at it
        // already. Called with the gate held.
        private static unsafe void StartConsoleWriter()
        {
            if (_console == 0 || _consoleWriting || _consolePending == null || _consolePending.Length == 0)
            {
                return;
            }

            // Should this fail, the text stays where it is and goes with what is logged next.
            _consoleWriting = Bridge.TrySubmitThreadpoolCallback(&WriteConsoleBacklog, null, null) != 0;
        }

        // Runs on a thread of the Windows thread pool, and for as long as the console window takes
        // to accept the text. See the remarks on the class.
        [UnmanagedCallersOnly]
        private static unsafe void WriteConsoleBacklog(nint instance, nint context)
        {
            try
            {
                while (true)
                {
                    string text;
                    nint console;

                    lock (_gate)
                    {
                        StringBuilder? pending = _consolePending;
                        if (pending == null || pending.Length == 0)
                        {
                            _consoleWriting = false;
                            return;
                        }

                        text = pending.ToString();
                        console = _console;

                        // What grew to hold a backlog is not kept for the usual line or two.
                        _consolePending = null;
                    }

                    fixed (char* chars = text)
                    {
                        for (int offset = 0; offset < text.Length; offset += ConsoleChunkLength)
                        {
                            uint written;
                            if (Bridge.WriteConsoleW(console, chars + offset, (uint)Math.Min(ConsoleChunkLength, text.Length - offset), &written, null) == 0)
                            {
                                // The window is gone, and the rest of the text with it.
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Logging must never take Awake down.
                lock (_gate)
                {
                    _consoleWriting = false;
                }
            }
        }

        private static unsafe void WriteToFile(string content, long firstEntryUtcTicks)
        {
            if (_file == 0)
            {
                _file = OpenLogFile(firstEntryUtcTicks);
                if (_file == 0)
                {
                    // Nothing to write to, for now. The entries that come next try again.
                    return;
                }
            }

            int byteCount = Encoding.UTF8.GetByteCount(content);
            byte[] bytes = new byte[byteCount];
            Encoding.UTF8.GetBytes(content, 0, content.Length, bytes, 0);

            fixed (byte* data = bytes)
            {
                uint written;
                if (Bridge.WriteFile(_file, data, (uint)byteCount, &written, null) == 0)
                {
                    // This file takes no more. The entries that come next open one anew.
                    _ = Bridge.CloseHandle(_file);
                    _file = 0;
                }
            }
        }

        // The log file is opened for appending and shared for reading and writing, so that a second
        // Awake process (which only reports that Awake is already running) appends to the same file.
        private static nint OpenLogFile(long firstEntryUtcTicks)
        {
            string directory = GetLogDirectory();
            Directory.CreateDirectory(directory);

            DateTime date = new(ToLocalTicks(firstEntryUtcTicks));
            StringBuilder name = new("Log_", 24);
            AppendPadded(name, date.Year, 4);
            name.Append('-');
            AppendPadded(name, date.Month, 2);
            name.Append('-');
            AppendPadded(name, date.Day, 2);
            name.Append(".log");

            nint file = OpenForAppending(Path.Combine(directory, name.ToString()), out int error);

            if (file == 0 && error == Native.Constants.ERROR_SHARING_VIOLATION)
            {
                // Another program has the file open and lets nobody write to it: one that copies
                // the logs, for example. The shared logger then writes to a file of its own, named
                // like the one it could not have with something unique in front, and so does Awake.
                file = OpenForAppending(Path.Combine(directory, Guid.NewGuid().ToString() + name.ToString()), out _);
            }

            return file;
        }

        private static unsafe nint OpenForAppending(string path, out int error)
        {
            fixed (char* pathChars = path)
            {
                nint handle = Bridge.CreateFileW(
                    pathChars,
                    Native.Constants.FILE_APPEND_DATA,
                    Native.Constants.FILE_SHARE_READ | Native.Constants.FILE_SHARE_WRITE,
                    null,
                    Native.Constants.OPEN_ALWAYS,
                    Native.Constants.FILE_ATTRIBUTE_NORMAL,
                    0);

                if (handle == Native.Constants.INVALID_HANDLE_VALUE)
                {
                    error = Marshal.GetLastSystemError();
                    return 0;
                }

                error = 0;
                return handle;
            }
        }

        private struct Entry
        {
            public long UtcTicks;
            public string Level;
            public string? Message;
            public string MemberName;
            public string SourceFilePath;
            public int SourceLineNumber;
            public bool Console;
        }
    }
}
