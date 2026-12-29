// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using System.Globalization;
using System.IO;
using System.Xml;

using Awake.Core;
using Awake.Core.Models;
using Awake.Properties;

namespace Awake;

/// <summary>
/// The arguments Awake understands.
/// </summary>
internal static class CommandLine
{
    // What the installer puts on the PATH: it runs Awake and waits for it.
    internal const string Name = "PowerToys.Awake.CLI";

    internal static readonly Argument<uint?> Duration = new("duration")
    {
        Description = Resources.AWAKE_CMD_HELP_DURATION,
        Arity = ArgumentArity.ZeroOrOne,
        CustomParser = result => result.Tokens is [Token token]
            ? ParseDuration(result, token.Value, $"'{token.Value}' is not a duration. Use a number of seconds or a time like 30m, 2h or 1h30m.")
            : null,
        Validators =
        {
            // What looks like an option is a mistyped one. The parser suggests what it may have been.
            result =>
            {
                if (result.Tokens is [{ Value: ['-', ..] }])
                {
                    result.OnlyTake(0);
                }
            },
        },
    };

    internal static readonly Option<uint?> TimeLimit = new("--time-limit", "-t")
    {
        Description = Resources.AWAKE_CMD_HELP_TIME_OPTION,
        HelpName = "duration",
        CustomParser = result =>
        {
            string text = result.Tokens[0].Value;

            // This has always meant no limit.
            return text == "0" ? 0 : ParseDuration(result, text, $"Interval in --time-limit could not be parsed correctly. Check that the value is valid and doesn't exceed 4,294,967,295. Value used: {text}.");
        },
    };

    internal static readonly Option<DateTimeOffset?> ExpireAt = new("--expire-at", "-e", "--until")
    {
        Description = Resources.AWAKE_CMD_HELP_EXPIRE_AT_OPTION,
        HelpName = "time",
        CustomParser = ParseEnd,
    };

    internal static readonly Option<bool?> DisplayOn = new("--display-on", "-d") { Description = Resources.AWAKE_CMD_HELP_DISPLAY_OPTION };

    internal static readonly Option<int> Pid = new("--pid", "-p") { Description = Resources.AWAKE_CMD_HELP_PID_OPTION, HelpName = "id", CustomParser = ParsePid };

    internal static readonly Option<bool> UseParentPid = new("--use-parent-pid", "-u") { Description = Resources.AWAKE_CMD_PARENT_PID_OPTION };

    internal static readonly Option<bool> NoConsole = new("--no-console", "-n") { Description = Resources.AWAKE_CMD_HELP_NO_CONSOLE_OPTION };

    internal static readonly Option<bool> UsePtConfig = new("--use-pt-config", "-c") { Description = Resources.AWAKE_CMD_HELP_CONFIG_OPTION };

    internal static readonly Command Off = new("off", Resources.AWAKE_CMD_HELP_OFF);

    internal static readonly Command Status = new("status", Resources.AWAKE_CMD_HELP_STATUS);

    internal static Command BuildCommand(Func<ParseResult, int> run)
    {
        HelpOption help = new();
        help.Action = new HelpWithExamples((HelpAction)help.Action!);

        Command command = new(Name, Resources.AWAKE_CMD_HELP_DESCRIPTION)
        {
            Duration, TimeLimit, ExpireAt, DisplayOn, Pid, UseParentPid, NoConsole, UsePtConfig, help, new VersionOption(), Off, Status,
        };

        command.SetAction(run);
        Off.SetAction(run);
        Status.SetAction(run);

        return command;
    }

    /// <summary>
    /// Gets what <see cref="Manager.OnTrayCommand"/> is to do. An end goes before a duration.
    /// </summary>
    internal static (TrayCommands Mode, long Value) GetMode(ParseResult options)
    {
        if (options.CommandResult.Command == Off)
        {
            return (TrayCommands.TC_MODE_PASSIVE, 0);
        }

        if (options.GetValue(ExpireAt) is DateTimeOffset end)
        {
            return (TrayCommands.TC_MODE_EXPIRABLE, end.ToUnixTimeSeconds());
        }

        return (options.GetValue(Duration) ?? options.GetValue(TimeLimit)) is uint seconds and > 0
            ? (TrayCommands.TC_MODE_TIMED, seconds)
            : (TrayCommands.TC_MODE_INDEFINITE, 0);
    }

    /// <summary>
    /// Reads a number of seconds, or a time like 30m, 2h or 1h30m.
    /// </summary>
    internal static bool TryParseDuration(string text, out uint seconds)
    {
        if (uint.TryParse(text, out seconds))
        {
            return seconds > 0;
        }

        try
        {
            // This is how ISO 8601 writes a duration, except for the PT in front.
            double total = XmlConvert.ToTimeSpan("PT" + text.ToUpperInvariant()).TotalSeconds;
            seconds = (uint)total;
            return total is >= 1 and <= uint.MaxValue;
        }
        catch (Exception e) when (e is FormatException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the time at which to stop. Without a date, it is today or tomorrow.
    /// </summary>
    internal static bool TryParseEnd(string text, DateTimeOffset now, out DateTimeOffset end)
    {
        if (!DateTimeOffset.TryParse(text, out end))
        {
            return false;
        }

        // A time with an offset, such as 12:00Z, is fine as it is.
        if (DateTime.TryParse(text, null, DateTimeStyles.NoCurrentDateDefault, out DateTime time) && time.Kind == DateTimeKind.Unspecified && time.Date == default)
        {
            end = Manager.GetNext(time.TimeOfDay, now);
        }

        return true;
    }

    private static uint? ParseDuration(ArgumentResult result, string text, string error)
    {
        if (TryParseDuration(text, out uint seconds))
        {
            return seconds;
        }

        result.AddError(error);
        return null;
    }

    private static DateTimeOffset? ParseEnd(ArgumentResult result)
    {
        string text = result.Tokens[0].Value;
        DateTimeOffset now = DateTimeOffset.Now;

        if (!TryParseEnd(text, now, out DateTimeOffset end))
        {
            result.AddError($"Date and time value in --expire-at could not be parsed correctly. Check that the value is valid date and time. Refer to https://aka.ms/powertoys/awake for format examples. Value used: {text}.");
        }
        else if (end <= now)
        {
            result.AddError($"Date and time value in --expire-at must be in the future. Value used: {text}.");
        }

        return end;
    }

    private static int ParsePid(ArgumentResult result)
    {
        string text = result.Tokens[0].Value;

        if (!int.TryParse(text, out int processId))
        {
            result.AddError($"PID value in --pid could not be parsed correctly. Check that the value is valid and falls within the boundaries of Windows PID process limits. Value used: {text}.");
        }

        return processId;
    }

    private sealed class HelpWithExamples(HelpAction help) : SynchronousCommandLineAction
    {
        public override bool ClearsParseErrors => true;

        public override int Invoke(ParseResult parseResult)
        {
            if (parseResult.Errors.Count > 0)
            {
                // Below the errors, all of the help would only hide them.
                parseResult.InvocationConfiguration.Error.WriteLine(Resources.AWAKE_CMD_SEE_HELP);
                return 1;
            }

            TextWriter output = parseResult.InvocationConfiguration.Output;
            output.WriteLine($"{Constants.Title} ({Constants.BuildId})");
            output.WriteLine();

            int exitCode = help.Invoke(parseResult);

            output.WriteLine($"""
                {Resources.AWAKE_CMD_HELP_EXAMPLES}
                  {Name} 1h30m
                  {Name} --until 18:00 --display-on
                  {Name} off
                  {Name} --pid 1234
                """);

            return exitCode;
        }
    }
}
