// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.Ext.Shell.Helpers;
using Microsoft.CmdPal.Ext.Shell.Properties;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using static Microsoft.CommandPalette.Extensions.Toolkit.ShellHelpers;

namespace Microsoft.CmdPal.Ext.Run;

// Only the executable pair, fixed arguments and action are approved. Never keep query text in the session cache.
internal sealed partial record RunApproval(
    RunExecutableResolver.Identity Shell,
    RunExecutableResolver.Identity? Host,
    string ShellId,
    string HostId,
    string? ShellFlags,
    string? HostFlags,
    ShellRunAsType Action)
{
    internal static RunApproval Create(
        RunShell shell,
        RunTerminal host,
        RunExecutableResolver.Identity shellFile,
        RunExecutableResolver.Identity? hostFile,
        ShellRunAsType action)
    {
        return new RunApproval(
            shellFile,
            hostFile,
            shell.Id,
            host.Id,
            shell.Kind == ExecutionShell.Custom ? ShellArgumentBuilder.BuildArguments(shell.Arguments ?? []) : null,
            host.Kind == TerminalHost.Custom ? ShellArgumentBuilder.BuildArguments(host.Arguments ?? []) : null,
            action);
    }

    internal CommandResult Confirm(Func<ICommandResult> accept)
    {
        var title = Action switch
        {
            ShellRunAsType.Administrator => Resources.run_trust_admin,
            ShellRunAsType.OtherUser => Resources.run_trust_user,
            _ => Resources.run_trust_normal,
        };
        var shell = Describe(Shell, ShellFlags);
        var host = Host is null ? Resources.host_system : Describe(Host, HostFlags);
        return CommandResult.Confirm(new ConfirmationArgs
        {
            Title = title,
            Description = $"{Resources.run_trust_description}\n\n{Resources.shell_command_execution}\n{shell}\n\n{Resources.terminal_host}\n{host}",
            PrimaryCommand = new ApproveCommand(accept),
            IsPrimaryCommandCritical = true,
        });
    }

    private static string Describe(RunExecutableResolver.Identity file, string? flags)
    {
        var target = file.AppUserModelId is null ? file.Target : $"{file.LaunchPath}\n{file.Target}\n{file.AppUserModelId}";
        return string.IsNullOrEmpty(flags) ? target : $"{target}\n{flags}";
    }

    private sealed partial class ApproveCommand : InvokableCommand
    {
        private Func<ICommandResult>? _accept;

        internal ApproveCommand(Func<ICommandResult> accept)
        {
            _accept = accept;
            Name = Resources.run_trust_accept;
        }

        public override ICommandResult Invoke()
        {
            return Interlocked.Exchange(ref _accept, null)?.Invoke() ?? CommandResult.KeepOpen();
        }
    }
}
