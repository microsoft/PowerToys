// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Text;
using Microsoft.CmdPal.Ext.Shell.Helpers;
using Microsoft.CmdPal.Ext.Shell.Properties;

namespace Microsoft.CmdPal.Ext.Run;

internal readonly record struct RunSettings(
    RunShell? SelectedShell,
    bool UseShellByDefault,
    bool LeaveShellOpen,
    RunTerminal Host = default,
    IReadOnlyList<RunShell>? AvailableShells = null,
    Func<RunTerminal>? ResolveSystemHost = null,
    bool ShowAdminInRunWith = false,
    bool ShowDifferentUserInRunWith = false)
{
    internal RunShell Shell => SelectedShell ?? RunShell.CommandPrompt;

    internal RunShell? Primary => UseShellByDefault ? Shell : null;

    internal RunShell? Secondary => UseShellByDefault ? null : Shell;

    internal IReadOnlyList<RunShell> Choices => AvailableShells ?? RunShellCatalog.Inbox;
}

internal sealed record RunShell(ExecutionShell Kind, string Executable, string? CustomName = null, string[]? Arguments = null)
{
    internal const string CustomPrefix = "custom:";

    private static readonly CompositeFormat NamedShellFormat = CompositeFormat.Parse(Resources.run_in_named_shell);

    internal static readonly RunShell CommandPrompt = new(ExecutionShell.Cmd, Path.Combine(Environment.SystemDirectory, "cmd.exe"));
    internal static readonly RunShell WindowsPowerShell = new(ExecutionShell.Powershell, Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"));

    internal string Id => CustomName is null ? Kind.ToString("D") : CustomPrefix + CustomName;

    internal string Name => Kind switch
    {
        ExecutionShell.Cmd => Resources.shell_command_prompt,
        ExecutionShell.Powershell => Resources.shell_windows_powershell,
        ExecutionShell.PowerShellSeven => Resources.shell_powershell_seven,
        ExecutionShell.GitBash => Resources.shell_git_bash,
        ExecutionShell.Wsl => Resources.shell_wsl,
        ExecutionShell.Nushell => Resources.shell_nushell,
        _ => CustomName ?? Resources.shell_unavailable,
    };

    internal string ActionName => Kind switch
    {
        ExecutionShell.Cmd => Resources.run_command_in_command_prompt,
        ExecutionShell.Powershell => Resources.run_command_in_powershell,
        ExecutionShell.PowerShellSeven => Resources.run_command_in_powershell_seven,
        _ => string.Format(CultureInfo.CurrentCulture, NamedShellFormat, Name),
    };
}

internal enum TerminalHost
{
    System,
    ConsoleHost,
    Terminal,
    TerminalAlias,
    TerminalStandalone,
    TerminalPreview,
    TerminalCanary,
    IntelligentTerminal,
    WezTerm,
    WezTermAlias,
    Alacritty,
    AlacrittyAlias,
    Custom,
}

internal readonly record struct RunTerminal(
    TerminalHost Kind,
    string? Executable,
    string? DisplayName = null,
    string[]? Arguments = null,
    string? PackageFamily = null)
{
    internal const string PackagePrefix = "package:";

    internal string Id => PackageFamily is not null ? PackagePrefix + PackageFamily :
        Kind == TerminalHost.Custom ? RunShell.CustomPrefix + DisplayName : Kind.ToString();

    internal bool UsesTerminalArguments => Kind is TerminalHost.Terminal or TerminalHost.TerminalAlias or TerminalHost.TerminalStandalone or TerminalHost.TerminalPreview or TerminalHost.TerminalCanary or TerminalHost.IntelligentTerminal;

    internal string Name => DisplayName ?? Kind switch
    {
        TerminalHost.Custom => Resources.host_unavailable,
        TerminalHost.ConsoleHost => Resources.host_console,
        TerminalHost.Terminal => Resources.host_terminal,
        TerminalHost.TerminalAlias => Resources.host_terminal_alias,
        TerminalHost.TerminalStandalone => Resources.host_terminal_standalone,
        TerminalHost.TerminalPreview => Resources.host_terminal_preview,
        TerminalHost.TerminalCanary => Resources.host_terminal_canary,
        TerminalHost.IntelligentTerminal => Resources.host_intelligent_terminal,
        TerminalHost.WezTerm => Resources.host_wezterm,
        TerminalHost.WezTermAlias => Resources.host_wezterm_alias,
        TerminalHost.Alacritty => Resources.host_alacritty,
        TerminalHost.AlacrittyAlias => Resources.host_alacritty_alias,
        _ => Resources.host_system,
    };
}
