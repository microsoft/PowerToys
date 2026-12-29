// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.CommandLine;
using System.Globalization;
using System.IO;
using System.Linq;

using Awake.Core.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class CommandLineTests
{
    [TestMethod]
    [DataRow("90", 90u)]
    [DataRow("90s", 90u)]
    [DataRow("30m", 1800u)]
    [DataRow("2h", 7200u)]
    [DataRow("1h30m", 5400u)]
    [DataRow("1H30M", 5400u)]
    [DataRow("2h3m4s", 7384u)]
    [DataRow("4294967295", uint.MaxValue)]
    public void Duration_IsANumberOfSecondsOrATimeWithUnits(string text, uint seconds)
    {
        Assert.AreEqual(seconds, ParseWithoutErrors(text).GetValue(CommandLine.Duration));
        Assert.AreEqual(seconds, ParseWithoutErrors("--time-limit " + text).GetValue(CommandLine.TimeLimit));
    }

    [TestMethod]
    [DataRow("1h30")]
    [DataRow("30x")]
    [DataRow("h")]
    [DataRow("1.5h")]
    [DataRow("0m")]
    [DataRow("4294967296")]
    [DataRow("1193047h")]
    [DataRow("1d")]
    [DataRow("-1")]
    public void Duration_ThatMakesNoSense_IsAnError(string text)
    {
        Assert.HasCount(1, Parse(text).Errors);
        Assert.HasCount(1, Parse("--time-limit " + text).Errors);
    }

    [TestMethod]
    public void Zero_IsATimeLimitButNoDuration()
    {
        Assert.HasCount(1, Parse("0").Errors);
        Assert.AreEqual(0u, ParseWithoutErrors("--time-limit 0").GetValue(CommandLine.TimeLimit));
    }

    [TestMethod]
    [DataRow("18:00", "2026-12-28T18:00:00")]
    [DataRow("17:00", "2026-12-29T17:00:00")]
    [DataRow("08:30", "2026-12-29T08:30:00")]
    [DataRow("6:15 PM", "2026-12-28T18:15:00")]
    [DataRow("2026-12-31 08:30", "2026-12-31T08:30:00")]
    [DataRow("2026-12-31T08:30:00", "2026-12-31T08:30:00")]
    [DataRow("2026-12-27T18:00:00", "2026-12-27T18:00:00")]
    public void End_WithoutADate_IsTodayOrTomorrow(string text, string expected)
    {
        DateTimeOffset now = new(new DateTime(2026, 12, 28, 17, 0, 0));

        Assert.IsTrue(CommandLine.TryParseEnd(text, now, out DateTimeOffset end));
        Assert.AreEqual(DateTime.Parse(expected, CultureInfo.InvariantCulture), end.DateTime);
    }

    [TestMethod]
    public void End_WithAnOffset_KeepsIt()
    {
        // No time zone has this offset, so it cannot come from this computer.
        Assert.IsTrue(CommandLine.TryParseEnd("12:00+01:23", DateTimeOffset.Now, out DateTimeOffset end));
        Assert.AreEqual(new TimeSpan(1, 23, 0), end.Offset);
    }

    [TestMethod]
    [DataRow("not-a-date")]
    [DataRow("2000-01-01T00:00:00Z")]
    public void End_ThatIsNoTimeOrInThePast_IsAnError(string text)
    {
        Assert.HasCount(1, Parse("--expire-at " + text).Errors);
    }

    [TestMethod]
    [DataRow("30m", null)]
    [DataRow("30m --display-on", true)]
    [DataRow("--display-on 30m", true)]
    [DataRow("-d true 30m", true)]
    [DataRow("--display-on false 30m", false)]
    [DataRow("30m --display-on=false", false)]
    public void DisplayOn_LeavesTheDurationAlone(string arguments, bool? isDisplayOn)
    {
        ParseResult result = ParseWithoutErrors(arguments);

        Assert.AreEqual(isDisplayOn, result.GetValue(CommandLine.DisplayOn));
        Assert.AreEqual(1800u, result.GetValue(CommandLine.Duration));
    }

    [TestMethod]
    [DataRow("", nameof(TrayCommands.TC_MODE_INDEFINITE), 0)]
    [DataRow("--time-limit 0 --display-on", nameof(TrayCommands.TC_MODE_INDEFINITE), 0)]
    [DataRow("2h", nameof(TrayCommands.TC_MODE_TIMED), 7200)]
    [DataRow("--time-limit 90", nameof(TrayCommands.TC_MODE_TIMED), 90)]
    [DataRow("2h --until 2100-01-01T00:00:00Z", nameof(TrayCommands.TC_MODE_EXPIRABLE), 4102444800)]
    [DataRow("off", nameof(TrayCommands.TC_MODE_PASSIVE), 0)]
    public void Mode_FollowsFromTheArguments(string arguments, string mode, long value)
    {
        Assert.AreEqual((Enum.Parse<TrayCommands>(mode), value), CommandLine.GetMode(ParseWithoutErrors(arguments)));
    }

    [TestMethod]
    public void Status_IsACommand()
    {
        Assert.AreSame(CommandLine.Status, ParseWithoutErrors("status").CommandResult.Command);
    }

    [TestMethod]
    public void RunnerArguments_AreUnderstood()
    {
        ParseResult result = ParseWithoutErrors("--use-pt-config --pid 1234");

        Assert.IsTrue(result.GetValue(CommandLine.UsePtConfig));
        Assert.AreEqual(1234, result.GetValue(CommandLine.Pid));
    }

    [TestMethod]
    public void MistypedOption_IsReportedAsSuch()
    {
        ParseResult result = Parse("--displays-on");

        Assert.HasCount(1, result.Errors);
        Assert.AreEqual("--displays-on", result.UnmatchedTokens.Single());
    }

    [TestMethod]
    public void Help_StartsWithTheVersionAndTheBuildAndEndsWithExamples()
    {
        using StringWriter output = new();

        Assert.AreEqual(0, Parse("--help").Invoke(new() { Output = output }));
        Assert.MatchesRegex(@"^PowerToys Awake v\d+\.\d+\.\d+ \([A-Z]+_\d{8}\)\r\n", output.ToString());
        Assert.Contains("--pid 1234", output.ToString());
    }

    [TestMethod]
    public void Errors_DoNotComeWithAllOfTheHelp()
    {
        using StringWriter output = new();
        using StringWriter error = new();

        Assert.AreEqual(1, Parse("30x").Invoke(new() { Output = output, Error = error }));
        Assert.Contains("30x", error.ToString());
        Assert.Contains("--help", error.ToString());
        Assert.AreEqual(string.Empty, output.ToString());
    }

    private static ParseResult Parse(string arguments) => CommandLine.BuildRootCommand(_ => 0).Parse(arguments);

    private static ParseResult ParseWithoutErrors(string arguments)
    {
        ParseResult result = Parse(arguments);
        Assert.IsEmpty(result.Errors);
        return result;
    }
}
