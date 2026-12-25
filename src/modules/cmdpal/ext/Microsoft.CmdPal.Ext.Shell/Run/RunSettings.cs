// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using Microsoft.CmdPal.Ext.Shell.Helpers;
using Microsoft.CmdPal.Ext.Shell.Properties;

namespace Microsoft.CmdPal.Ext.Run;

internal readonly record struct RunSettings(ExecutionShell Shell, bool UseShellByDefault, bool LeaveShellOpen)
{
    internal static ImmutableArray<(ExecutionShell Shell, string Title)> Choices { get; } =
    [
        (ExecutionShell.Cmd, Resources.run_command_in_command_prompt),
        (ExecutionShell.Powershell, Resources.run_command_in_powershell),
        (ExecutionShell.PowerShellSeven, Resources.run_command_in_powershell_seven),
        (ExecutionShell.WindowsTerminalCmd, Resources.run_command_in_windows_terminal_cmd),
        (ExecutionShell.WindowsTerminalPowerShell, Resources.run_command_in_windows_terminal_powershell),
        (ExecutionShell.WindowsTerminalPowerShellSeven, Resources.run_command_in_windows_terminal_powershell_seven),
    ];

    internal ExecutionShell Primary => UseShellByDefault ? Shell : ExecutionShell.RunCommand;

    internal ExecutionShell Secondary => UseShellByDefault ? ExecutionShell.RunCommand : Shell;
}
