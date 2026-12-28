// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.CommandLine;
using System.CommandLine.Parsing;

using Awake.Core.Models;
using Awake.Properties;
using Awake.Telemetry;

namespace Awake.Core
{
    /// <summary>
    /// Awake's command line as System.CommandLine defines it.
    /// </summary>
    /// <remarks>
    /// This is where help is printed, mistakes are reported and every form of the command line
    /// that <see cref="FastArgumentParser"/> does not take on gets parsed. It lives in a class of
    /// its own so that the command line library is only loaded when it is needed.
    /// </remarks>
    internal static class CommandLineFallback
    {
        /// <summary>
        /// Parses the arguments.
        /// </summary>
        /// <returns>true when Awake is to run with <paramref name="options"/>; false when the
        /// command line has been answered (help was shown, or errors were reported) and Awake is
        /// to exit with <paramref name="exitCode"/>.</returns>
        internal static bool TryParse(string[] args, out LaunchOptions options, out int exitCode)
        {
            RootCommand rootCommand = BuildRootCommand(
                out Option<bool> configOption,
                out Option<bool> displayOption,
                out Option<uint> timeOption,
                out Option<int> pidOption,
                out Option<string> expireAtOption,
                out Option<bool> parentPidOption);

            ParseResult parseResult = rootCommand.Parse(args);

            options = default;
            options.ExpireAt = string.Empty;

            if (HasHelpToken(parseResult))
            {
                // Print help and exit.
                exitCode = parseResult.Invoke();
                return false;
            }

            if (parseResult.Errors.Count > 0)
            {
                // Shows errors and returns non-zero.
                TelemetryWriter.Write(TelemetryEventKind.CliCommandFailed);
                exitCode = parseResult.Invoke();
                return false;
            }

            if (parseResult.Action != rootCommand.Action)
            {
                exitCode = parseResult.Invoke();
                return false;
            }

            options.UsePtConfig = parseResult.GetValue(configOption);
            options.DisplayOn = parseResult.GetValue(displayOption);
            options.TimeLimit = parseResult.GetValue(timeOption);
            options.Pid = parseResult.GetValue(pidOption);
            options.ExpireAt = parseResult.GetValue(expireAtOption) ?? string.Empty;
            options.UseParentPid = parseResult.GetValue(parentPidOption);

            exitCode = 0;
            return true;
        }

        internal static RootCommand BuildRootCommand(
            out Option<bool> configOption,
            out Option<bool> displayOption,
            out Option<uint> timeOption,
            out Option<int> pidOption,
            out Option<string> expireAtOption,
            out Option<bool> parentPidOption)
        {
            configOption = new(LaunchOptions.UsePtConfigName, LaunchOptions.UsePtConfigAlias)
            {
                Description = Resources.AWAKE_CMD_HELP_CONFIG_OPTION,
                DefaultValueFactory = _ => false,
                Arity = ArgumentArity.ZeroOrOne,
                Required = false,
            };

            displayOption = new(LaunchOptions.DisplayOnName, LaunchOptions.DisplayOnAlias)
            {
                Description = Resources.AWAKE_CMD_HELP_DISPLAY_OPTION,
                DefaultValueFactory = _ => false,
                Arity = ArgumentArity.ZeroOrOne,
                Required = false,
            };

            timeOption = new(LaunchOptions.TimeLimitName, LaunchOptions.TimeLimitAlias)
            {
                Description = Resources.AWAKE_CMD_HELP_TIME_OPTION,
                DefaultValueFactory = _ => 0,
                Arity = ArgumentArity.ExactlyOne,
                Required = false,
            };

            pidOption = new(LaunchOptions.PidName, LaunchOptions.PidAlias)
            {
                Description = Resources.AWAKE_CMD_HELP_PID_OPTION,
                DefaultValueFactory = _ => 0,
                Arity = ArgumentArity.ZeroOrOne,
                Required = false,
            };

            expireAtOption = new(LaunchOptions.ExpireAtName, LaunchOptions.ExpireAtAlias)
            {
                Description = Resources.AWAKE_CMD_HELP_EXPIRE_AT_OPTION,
                DefaultValueFactory = _ => string.Empty,
                Arity = ArgumentArity.ZeroOrOne,
                Required = false,
            };

            parentPidOption = new(LaunchOptions.UseParentPidName, LaunchOptions.UseParentPidAlias)
            {
                Description = Resources.AWAKE_CMD_PARENT_PID_OPTION,
                DefaultValueFactory = _ => false,
                Arity = ArgumentArity.ZeroOrOne,
                Required = false,
            };

            timeOption.Validators.Add(result =>
            {
                if (result.Tokens.Count != 0 && !uint.TryParse(result.Tokens[0].Value, out _))
                {
                    string errorMessage = $"Interval in {LaunchOptions.TimeLimitName} could not be parsed correctly. Check that the value is valid and doesn't exceed 4,294,967,295. Value used: {result.Tokens[0].Value}.";
                    Logger.LogError(errorMessage);
                    result.AddError(errorMessage);
                }
            });

            pidOption.Validators.Add(result =>
            {
                if (result.Tokens.Count != 0 && !int.TryParse(result.Tokens[0].Value, out _))
                {
                    string errorMessage = $"PID value in {LaunchOptions.PidName} could not be parsed correctly. Check that the value is valid and falls within the boundaries of Windows PID process limits. Value used: {result.Tokens[0].Value}.";
                    Logger.LogError(errorMessage);
                    result.AddError(errorMessage);
                }
            });

            expireAtOption.Validators.Add(result =>
            {
                if (result.Tokens.Count != 0 && !DateTimeOffset.TryParse(result.Tokens[0].Value, out _))
                {
                    string errorMessage = $"Date and time value in {LaunchOptions.ExpireAtName} could not be parsed correctly. Check that the value is valid date and time. Refer to https://aka.ms/powertoys/awake for format examples. Value used: {result.Tokens[0].Value}.";
                    Logger.LogError(errorMessage);
                    result.AddError(errorMessage);
                }
            });

            RootCommand rootCommand =
            [
                configOption,
                displayOption,
                timeOption,
                pidOption,
                expireAtOption,
                parentPidOption,
            ];

            rootCommand.Description = Constants.AppName;

            // The action does nothing: the options are read from the parse result. It is set so
            // that a parse result that calls for something else (the version, a directive) can be
            // told apart.
            rootCommand.SetAction(static _ => { });

            return rootCommand;
        }

        private static bool HasHelpToken(ParseResult parseResult)
        {
            foreach (Token token in parseResult.Tokens)
            {
                string value = token.Value.ToLowerInvariant();
                if (value is "--help" or "-h" or "-?")
                {
                    return true;
                }
            }

            return false;
        }
    }
}
