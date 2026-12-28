// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

using Awake.Core.Models;

namespace Awake.Core
{
    /// <summary>
    /// Understands the command lines Awake is started with nearly every time, without the
    /// command line library.
    /// </summary>
    /// <remarks>
    /// <para>System.CommandLine defines what Awake's command line means, and it is thorough:
    /// options can be bundled, values can be attached with '=' or ':', arguments can come from
    /// response files, help can be asked for in several ways, and mistakes are explained. All of
    /// that is kept. It is also by far the most expensive thing Awake did while starting, to
    /// arrive, almost always, at the same few values.</para>
    /// <para>So this parser handles only command lines whose meaning leaves no room for doubt:
    /// each argument is exactly one of Awake's option names, followed where it applies by a plain
    /// value. For those it produces the values System.CommandLine produces. The moment anything
    /// else shows up, including everything that is wrong, it steps aside and
    /// <see cref="CommandLineFallback"/> parses the arguments as before. A unit test runs both
    /// over the same command lines and compares.</para>
    /// </remarks>
    internal static class FastArgumentParser
    {
        private const int UsePtConfig = 0;
        private const int DisplayOn = 1;
        private const int TimeLimit = 2;
        private const int Pid = 3;
        private const int ExpireAt = 4;
        private const int UseParentPid = 5;

        /// <summary>
        /// Parses the arguments when they are in the plain form.
        /// </summary>
        /// <returns>false when the arguments have to go to System.CommandLine.</returns>
        internal static bool TryParse(string[] args, out LaunchOptions options)
        {
            options = default;
            options.ExpireAt = string.Empty;

            int seen = 0;

            for (int i = 0; i < args.Length; i++)
            {
                int option = Identify(args[i]);
                if (option < 0 || (seen & (1 << option)) != 0)
                {
                    return false;
                }

                seen |= 1 << option;
                string? next = i + 1 < args.Length ? args[i + 1] : null;

                switch (option)
                {
                    case TimeLimit:
                        if (next == null || !TryParseNumber(next, uint.MaxValue, out options.TimeLimit))
                        {
                            return false;
                        }

                        i++;
                        break;

                    case Pid:
                        if (next == null || !TryParseNumber(next, int.MaxValue, out uint pid))
                        {
                            return false;
                        }

                        options.Pid = (int)pid;
                        i++;
                        break;

                    case ExpireAt:
                        if (next == null || !IsPlainValue(next) || !DateTimeOffset.TryParse(next, out _))
                        {
                            return false;
                        }

                        options.ExpireAt = next;
                        i++;
                        break;

                    default:
                        // A switch. It may be followed by "true" or "false"; anything else has to
                        // be the next option.
                        bool value = true;
                        if (next != null)
                        {
                            if (next.Equals("true", StringComparison.OrdinalIgnoreCase))
                            {
                                i++;
                            }
                            else if (next.Equals("false", StringComparison.OrdinalIgnoreCase))
                            {
                                value = false;
                                i++;
                            }
                            else if (Identify(next) < 0)
                            {
                                return false;
                            }
                        }

                        if (option == UsePtConfig)
                        {
                            options.UsePtConfig = value;
                        }
                        else if (option == DisplayOn)
                        {
                            options.DisplayOn = value;
                        }
                        else
                        {
                            options.UseParentPid = value;
                        }

                        break;
                }
            }

            return true;
        }

        private static int Identify(string argument)
        {
            return argument switch
            {
                LaunchOptions.UsePtConfigName or LaunchOptions.UsePtConfigAlias => UsePtConfig,
                LaunchOptions.DisplayOnName or LaunchOptions.DisplayOnAlias => DisplayOn,
                LaunchOptions.TimeLimitName or LaunchOptions.TimeLimitAlias => TimeLimit,
                LaunchOptions.PidName or LaunchOptions.PidAlias => Pid,
                LaunchOptions.ExpireAtName or LaunchOptions.ExpireAtAlias => ExpireAt,
                LaunchOptions.UseParentPidName or LaunchOptions.UseParentPidAlias => UseParentPid,
                _ => -1,
            };
        }

        // Digits and nothing else. Signs, spaces and separators are left to System.CommandLine.
        private static bool TryParseNumber(string text, uint maximum, out uint value)
        {
            value = 0;

            if (text.Length == 0 || text.Length > 10)
            {
                return false;
            }

            ulong result = 0;
            for (int i = 0; i < text.Length; i++)
            {
                uint digit = (uint)(text[i] - '0');
                if (digit > 9)
                {
                    return false;
                }

                result = (result * 10) + digit;
            }

            if (result > maximum)
            {
                return false;
            }

            value = (uint)result;
            return true;
        }

        // A value that System.CommandLine cannot take for anything but a value: it starts with a
        // letter or a digit, which rules out options, response files and directives.
        private static bool IsPlainValue(string text)
        {
            return text.Length != 0 && char.IsAsciiLetterOrDigit(text[0]);
        }
    }
}
