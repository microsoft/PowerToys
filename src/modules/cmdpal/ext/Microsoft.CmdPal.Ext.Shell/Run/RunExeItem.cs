// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Common.Commands;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Shell;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using static Microsoft.CommandPalette.Extensions.Toolkit.ShellHelpers;

namespace Microsoft.CmdPal.Ext.Run;

internal sealed partial class RunExeItem : FileItem
{
    // FileItem takes care of our Icon for us.
    private readonly Action<string>? _addToHistory;
    private readonly ITelemetryService? _telemetryService;

    internal RunCommandSource Source { get; init; }

    internal string FullExePath { get; private set; }

    internal string Exe { get; private set; }

    private string _args = string.Empty;

    private string FullString => string.IsNullOrEmpty(_args) ? Exe : $"{Exe} {_args}";

    // We're using a lazy to populate the commands once, only once they're
    // asked for.
    // You could also just do something like
    // public override IContextItem[] MoreCommands => BuildContextMenu();
    // to build it every time it is asked for, but only when asked
    private readonly Lazy<IContextItem[]> _lazyMoreCommands;

    public override IContextItem[] MoreCommands => _lazyMoreCommands.Value;

    public RunExeItem(
        string exe,
        string args,
        string fullExePath,
        Action<string>? addToHistory,
        ITelemetryService? telemetryService = null)
        : base(fullPath: fullExePath, isDirectory: false)
    {
        FullExePath = fullExePath;
        Exe = exe;
        Subtitle = FullExePath;

        _addToHistory = addToHistory;
        _telemetryService = telemetryService;

        UpdateArgs(args);

        var command = new AnonymousCommand(Run)
        {
            Name = ResourceLoaderInstance.GetString("generic_run_command"),
            Result = CommandResult.Dismiss(),
        };
        Command = command;

        // Use a lazy to populate the MoreCommands for Run items
        _lazyMoreCommands = new Lazy<IContextItem[]>(() =>
        {
            return BuildContextMenu(
                FullExePath,
                new AnonymousCommand(RunAsAdmin)
                {
                    Name = ResourceLoaderInstance.GetString("Run_run_as_administrator"),
                    Icon = Icons.AdminIcon,
                },
                new AnonymousCommand(RunAsOther)
                {
                    Name = ResourceLoaderInstance.GetString("Run_run_as_user"),
                    Icon = Icons.UserIcon,
                },
                showRunAs: !Directory.Exists(FullExePath));
        });
    }

    internal void UpdateArgs(string args)
    {
        _args = args;
        Title = string.IsNullOrEmpty(_args) ? Exe : Exe + " " + _args; // todo! you're smarter than this
    }

    public void Run()
    {
        var success = OpenInShell(FullExePath, _args);
        if (success)
        {
            _addToHistory?.Invoke(FullString);
        }

        _telemetryService?.LogRunCommand(Source, ShellRunAsType.None, success);
    }

    public void RunAsAdmin()
    {
        var success = OpenInShell(FullExePath, _args, runAs: ShellHelpers.ShellRunAsType.Administrator);
        if (success)
        {
            _addToHistory?.Invoke(FullString);
        }

        _telemetryService?.LogRunCommand(Source, ShellRunAsType.Administrator, success);
    }

    public void RunAsOther()
    {
        var success = OpenInShell(FullExePath, _args, runAs: ShellHelpers.ShellRunAsType.OtherUser);
        if (success)
        {
            _addToHistory?.Invoke(FullString);
        }

        _telemetryService?.LogRunCommand(Source, ShellRunAsType.OtherUser, success);
    }

    internal static IContextItem[] BuildContextMenu(
        string fullExePath,
        ICommand runAsAdminCommand,
        ICommand? runAsOtherUserCommand,
        bool showRunAs)
    {
        List<IContextItem> items = new();
        if (showRunAs)
        {
            items.Add(new CommandContextItem(runAsAdminCommand) { RequestedShortcut = WellKnownKeyChords.RunAsAdministrator });
            if (runAsOtherUserCommand is not null)
            {
                items.Add(new CommandContextItem(runAsOtherUserCommand));
            }

            items.Add(new Separator());
        }

        items.Add(new CommandContextItem(new OpenWithCommand(fullExePath)));
        items.Add(new CommandContextItem(new ShowFileInFolderCommand(fullExePath)));
        items.Add(new CommandContextItem(new CopyPathCommand(fullExePath)));
        items.Add(new CommandContextItem(new OpenInConsoleCommand(fullExePath)));
        items.Add(new CommandContextItem(new OpenPropertiesCommand(fullExePath)));

        return items.ToArray();
    }
}
