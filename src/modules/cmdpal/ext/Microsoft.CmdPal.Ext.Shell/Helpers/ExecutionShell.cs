// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.Ext.Shell.Helpers;

public enum ExecutionShell
{
    Cmd = 0,
    Powershell = 1,
    RunCommand = 2,

    // Keep the numeric values of the original combined choices for saved settings.
    WindowsTerminalPowerShell = 3,
    WindowsTerminalPowerShellSeven = 4,
    WindowsTerminalCmd = 5,
    PowerShellSeven = 6,
    GitBash = 7,
    Wsl = 8,
    Nushell = 9,
    Custom = 10,
}
