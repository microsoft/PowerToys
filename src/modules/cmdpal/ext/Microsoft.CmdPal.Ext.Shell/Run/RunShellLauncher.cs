// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Text;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.Ext.Shell.Helpers;

namespace Microsoft.CmdPal.Ext.Run;

internal static class RunShellLauncher
{
    internal static ProcessStartInfo? CreateStartInfo(RunShell shell, RunTerminal host, string command, bool keepOpen)
    {
        if (string.IsNullOrEmpty(shell.Executable) ||
            (host.Kind != TerminalHost.System && string.IsNullOrEmpty(host.Executable)) ||
            (shell.Kind == ExecutionShell.Custom && !File.Exists(shell.Executable)) ||
            (host.Kind == TerminalHost.Custom && !File.Exists(host.Executable)))
        {
            return null;
        }

        // cmd.exe consumes the rest of the command line verbatim after /s /c or /s /k.
        if (shell.Kind == ExecutionShell.Cmd && host.Kind == TerminalHost.System)
        {
            return new ProcessStartInfo(shell.Executable, $"/s {(keepOpen ? "/k" : "/c")} \"{command}\"");
        }

        var args = ShellArguments(shell, command, keepOpen, host);
        if (host.Kind == TerminalHost.System)
        {
            return new ProcessStartInfo(shell.Executable, ShellArgumentBuilder.BuildArguments(args));
        }

        string[] hosted = host.Kind switch
        {
            TerminalHost.ConsoleHost => ["--", shell.Executable, .. args],

            // Terminal splits commands on semicolons even inside quoted arguments.
            _ when host.UsesTerminalArguments => [EscapeSeparator(shell.Executable), .. args.Select(EscapeSeparator)],
            TerminalHost.WezTerm or TerminalHost.WezTermAlias => ["start", "--always-new-process", "--", shell.Executable, .. args],
            TerminalHost.Alacritty or TerminalHost.AlacrittyAlias => ["-e", shell.Executable, .. args],
            TerminalHost.Custom => [.. host.Arguments!, shell.Executable, .. args],
            _ => throw new ArgumentOutOfRangeException(nameof(host)),
        };

        return new ProcessStartInfo(host.Executable!, ShellArgumentBuilder.BuildArguments(hosted));
    }

    private static string EscapeSeparator(string value)
    {
        return value.Replace(";", @"\;", StringComparison.Ordinal);
    }

    private static string[] ShellArguments(RunShell shell, string command, bool keepOpen, RunTerminal host)
    {
        switch (shell.Kind)
        {
            case ExecutionShell.Cmd:
                var cmdOption = keepOpen ? "/k" : "/c";
                if (host.Kind == TerminalHost.ConsoleHost && command.Contains('"'))
                {
                    // Console Host quotes each argument again. Keep quoted paths separate when that
                    // reproduces the original text, so cmd does not see backslashes before the quotes.
                    var tokens = CommandLineParser.ParseArguments(command);
                    if (ShellArgumentBuilder.BuildArguments(tokens) == command)
                    {
                        return [cmdOption, .. tokens];
                    }
                }

                return ["/s", cmdOption, command];
            case ExecutionShell.Powershell:
            case ExecutionShell.PowerShellSeven:
                // Encoding prevents Terminal from reinterpreting quotes and separators in scripts.
                var encode = host.UsesTerminalArguments;
                var option = encode ? "-EncodedCommand" : "-Command";
                var script = encode ? Convert.ToBase64String(Encoding.Unicode.GetBytes(command)) : command;
                return keepOpen ? ["-NoExit", option, script] : [option, script];
            case ExecutionShell.GitBash:
                return ["-c", keepOpen ? command + "\nexec bash -i" : command];
            case ExecutionShell.Wsl:
                return ["--exec", "/bin/sh", "-c", keepOpen ? command + "\nexec \"${SHELL:-/bin/sh}\" -i" : command];
            case ExecutionShell.Nushell:
                return [keepOpen ? "-e" : "-c", command];
            case ExecutionShell.Custom:
                return [.. shell.Arguments!, command];
            default:
                throw new ArgumentOutOfRangeException(nameof(shell));
        }
    }
}
