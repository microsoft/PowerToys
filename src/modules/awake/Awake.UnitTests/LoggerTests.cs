// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using AwakeLogger = Awake.Core.Logger;
using SharedLogger = ManagedCommon.Logger;

namespace Awake.UnitTests;

/// <summary>
/// Awake writes its log without the shared PowerToys logger. These tests hold what it writes,
/// and where, against that logger.
/// </summary>
[TestClass]
public class LoggerTests
{
    private const string MemberName = "SetIndefiniteKeepAwake";
    private const string SourceFilePath = @"C:\src\PowerToys\src\modules\awake\Awake\Core\Manager.cs";
    private const int SourceLineNumber = 91;

    [TestMethod]
    public void GetLogDirectory_IsTheFolderOfTheSharedLogger()
    {
        // What Awake called the shared logger with.
        string expected = SharedLogger.LogDirectoryPath(Path.Combine("\\", "Awake", "Logs"));

        Assert.AreEqual(expected, AwakeLogger.GetLogDirectory());
        Assert.AreEqual(Path.GetDirectoryName(expected), AwakeLogger.GetLogRootDirectory());
    }

    [TestMethod]
    public void FormatEntry_WritesWhatTheSharedLoggerWrites()
    {
        AssertSameEntry("Info", "Indefinite keep-awake starting, invoked by Main...");
        AssertSameEntry("Error", "Could not create a power request. Error code: 5");
    }

    [TestMethod]
    public void FormatEntry_WithoutMessage_WritesTheHeadingOnly()
    {
        AssertSameEntry("Info", string.Empty);
    }

    [TestMethod]
    public void FormatEntry_WithNoMessageAtAll_WritesAnEmptySecondLine()
    {
        // Not the same to the shared logger as a message without text.
        AssertSameEntry("Info", null);
        AssertSameEntry("Error", null);
    }

    [TestMethod]
    public void FormatEntry_WithSeveralLines_IndentsTheFirst()
    {
        AssertSameEntry("Error", "System.InvalidOperationException: No.\r\n   at Awake.Program.Main(String[] args)");
    }

    [TestMethod]
    public void FormatEntry_PadsTheTime()
    {
        StringBuilder text = new();

        // 01:02:03.0000040
        long timeOfDay = (1 * TimeSpan.TicksPerHour) + (2 * TimeSpan.TicksPerMinute) + (3 * TimeSpan.TicksPerSecond) + 40;
        AwakeLogger.FormatEntry(text, timeOfDay, "Info", "Text.", "Member", @"X:\File.cs", 7);

        Assert.AreEqual("[01:02:03.0000040] [Info] File.cs::Member::7\r\n    Text.\r\n", text.ToString());
    }

    [TestMethod]
    [DataRow(0L)]
    [DataRow(10_000_000L)]
    [DataRow(37_230_000_000L)]
    [DataRow(863_990_000_000L)]
    public void FormatEntry_OnTheSecond_WritesTheTimeAsATimeSpanDoes(long timeOfDay)
    {
        // The shared logger has a time span write itself, which leaves out the fraction of a
        // second when there is none. One entry in ten million is logged at such a moment.
        StringBuilder text = new();

        AwakeLogger.FormatEntry(text, timeOfDay, "Info", "Text.", "Member", @"X:\File.cs", 7);

        string time = new TimeSpan(timeOfDay).ToString();

        Assert.DoesNotContain(".", time);
        Assert.AreEqual("[" + time + "] [Info] File.cs::Member::7\r\n    Text.\r\n", text.ToString());
    }

    [TestMethod]
    [DataRow(1L)]
    [DataRow(9_999_999L)]
    [DataRow(37_230_000_001L)]
    [DataRow(863_999_999_999L)]
    public void FormatEntry_WithinOneSecond_WritesTheTimeAsATimeSpanDoes(long timeOfDay)
    {
        StringBuilder text = new();

        AwakeLogger.FormatEntry(text, timeOfDay, "Info", "Text.", "Member", @"X:\File.cs", 7);

        Assert.AreEqual("[" + new TimeSpan(timeOfDay).ToString() + "] [Info] File.cs::Member::7\r\n    Text.\r\n", text.ToString());
    }

    [TestMethod]
    public void FormatEntry_WithoutSourceFile_SaysUnknown()
    {
        StringBuilder text = new();

        AwakeLogger.FormatEntry(text, 40, "Info", "Text.", "Member", string.Empty, 0);

        Assert.AreEqual("[00:00:00.0000040] [Info] Unknown::Member::0\r\n    Text.\r\n", text.ToString());
    }

    [TestMethod]
    public void LimitConsoleBacklog_LeavesAShortBacklogAlone()
    {
        string entries = CreateEntries(AwakeLogger.MaximumConsoleBacklog / 2);
        StringBuilder pending = new(entries);

        AwakeLogger.LimitConsoleBacklog(pending);

        Assert.AreEqual(entries, pending.ToString());
    }

    [TestMethod]
    public void LimitConsoleBacklog_KeepsTheNewestEntriesOfALongOne()
    {
        string entries = CreateEntries(AwakeLogger.MaximumConsoleBacklog * 3);
        StringBuilder pending = new(entries);

        AwakeLogger.LimitConsoleBacklog(pending);

        string kept = pending.ToString();

        // The window is told that something is missing, and what follows are whole entries: the
        // last ones there were.
        Assert.StartsWith(AwakeLogger.ConsoleBacklogNote, kept);

        string rest = kept.Substring(AwakeLogger.ConsoleBacklogNote.Length);

        Assert.StartsWith("[", rest);
        Assert.EndsWith(rest, entries);
        Assert.IsLessThanOrEqualTo(AwakeLogger.ConsoleBacklogKept, rest.Length);
        Assert.IsGreaterThan(AwakeLogger.ConsoleBacklogKept / 2, rest.Length);
    }

    [TestMethod]
    public void LimitConsoleBacklog_WithoutAnEntryToStartAt_KeepsTheNoteOnly()
    {
        StringBuilder pending = new(new string('x', AwakeLogger.MaximumConsoleBacklog + 1));

        AwakeLogger.LimitConsoleBacklog(pending);

        Assert.AreEqual(AwakeLogger.ConsoleBacklogNote, pending.ToString());
    }

    private static string CreateEntries(int minimumLength)
    {
        StringBuilder text = new();

        for (int i = 0; text.Length < minimumLength; i++)
        {
            AwakeLogger.FormatEntry(text, i * TimeSpan.TicksPerSecond, "Info", "Entry " + i.ToString(CultureInfo.InvariantCulture) + ".", MemberName, SourceFilePath, i);
        }

        return text.ToString();
    }

    // Has the shared logger write an entry, and Awake write the same entry with the time the
    // shared logger gave it.
    private static void AssertSameEntry(string level, string? message)
    {
        string expected = WriteWithSharedLogger(level, message);

        string time = expected.Substring(1, expected.IndexOf(']', StringComparison.Ordinal) - 1);
        TimeSpan timeOfDay = TimeSpan.ParseExact(time, "c", CultureInfo.InvariantCulture);

        StringBuilder actual = new();
        AwakeLogger.FormatEntry(actual, timeOfDay.Ticks, level, message, MemberName, SourceFilePath, SourceLineNumber);

        Assert.AreEqual(expected, actual.ToString());
    }

    private static string WriteWithSharedLogger(string level, string? message)
    {
        // The line ends of the log file, wherever this runs.
        using StringWriter writer = new(CultureInfo.InvariantCulture) { NewLine = "\r\n" };
        using TextWriterTraceListener listener = new(writer);

        Trace.Listeners.Add(listener);
        try
        {
            if (level == "Error")
            {
                SharedLogger.LogError(message!, MemberName, SourceFilePath, SourceLineNumber);
            }
            else
            {
                SharedLogger.LogInfo(message!, MemberName, SourceFilePath, SourceLineNumber);
            }

            listener.Flush();
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        return writer.ToString();
    }
}
