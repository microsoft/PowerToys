// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Diagnostics;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Shell;
using Microsoft.CmdPal.Ext.Shell.Properties;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using static Microsoft.CommandPalette.Extensions.Toolkit.ShellHelpers;

namespace Microsoft.CmdPal.Ext.Run;

internal sealed partial class RunCommandLineItem : FileItem
{
    private const int ErrorCancelled = 1223;

    private readonly string _commandLine;
    private readonly ParseCommandlineResult _parsed;
    private readonly IRunHistoryService _historyService;
    private readonly ITelemetryService? _telemetryService;
    private readonly RunCommandSource _source;
    private readonly Action<string> _addToHistory;
    private readonly Lazy<IContextItem[]> _lazyMoreCommands;

    public override IContextItem[] MoreCommands => _lazyMoreCommands.Value;

    internal RunCommandLineItem(
        string commandLine,
        ParseCommandlineResult parsed,
        IRunHistoryService historyService,
        ITelemetryService? telemetryService,
        RunCommandSource source,
        bool isDirectory = false,
        Action<string>? addToHistory = null)
        : base(parsed.FilePath, isDirectory)
    {
        _commandLine = commandLine;
        _parsed = parsed;
        _historyService = historyService;
        _telemetryService = telemetryService;
        _source = source;
        _addToHistory = addToHistory ?? historyService.AddRunHistoryItem;

        Title = ResourceLoaderInstance.GetString("Run_command_line_command_title");
        Subtitle = commandLine;
        TextToSuggest = commandLine;

        Command = new RunCommand(this, ShellRunAsType.None);
        _lazyMoreCommands = new Lazy<IContextItem[]>(BuildContextMenu);
    }

    internal bool HasArguments => !string.IsNullOrEmpty(_parsed.Arguments);

    internal Action<ProcessStartInfo> Launch { get; init; } = static startInfo =>
    {
        using var process = Process.Start(startInfo);
    };

    internal bool HasTarget(ParseCommandlineResult parsed, bool isDirectory)
    {
        return FullPath == parsed.FilePath && _parsed.Arguments == parsed.Arguments && IsDirectory == isDirectory;
    }

    private IContextItem[] BuildContextMenu()
    {
        return RunExeItem.BuildContextMenu(
            FullPath,
            new RunCommand(this, ShellRunAsType.Administrator),
            _source == RunCommandSource.RunPage ? null : new RunCommand(this, ShellRunAsType.OtherUser),
            showRunAs: IsDirectory != true);
    }

    private ICommandResult Execute(ShellRunAsType runAs)
    {
        var success = false;
        var showError = false;
        if (_source == RunCommandSource.RunPage)
        {
            // Windows owns the Run dialog's error UI, including a canceled elevation prompt.
            success = _historyService.RunCommand(_commandLine, string.Empty, runAs == ShellRunAsType.Administrator, 0) == 0;
        }
        else
        {
            var startInfo = new ProcessStartInfo(_parsed.FilePath, _parsed.Arguments ?? string.Empty);
            startInfo.UseShellExecute = true;
            startInfo.Verb = runAs switch
            {
                ShellRunAsType.Administrator => "RunAs",
                ShellRunAsType.OtherUser => "RunAsUser",
                _ => string.Empty,
            };

            try
            {
                Launch(startInfo);
                success = true;
            }
            catch (Win32Exception ex)
            {
                showError = ex.NativeErrorCode != ErrorCancelled;
            }
        }

        if (success)
        {
            _addToHistory(_commandLine);
        }

        _telemetryService?.LogRunCommand(_source, runAs, success);
        return showError ? CommandResult.ShowToast(Resources.cmd_command_failed) : CommandResult.Dismiss();
    }

    private sealed partial class RunCommand : InvokableCommand
    {
        private readonly RunCommandLineItem _item;
        private readonly ShellRunAsType _runAs;

        internal RunCommand(RunCommandLineItem item, ShellRunAsType runAs)
        {
            _item = item;
            _runAs = runAs;

            Name = runAs switch
            {
                ShellRunAsType.Administrator => Resources.cmd_run_as_administrator,
                ShellRunAsType.OtherUser => Resources.cmd_run_as_user,
                _ => Resources.generic_run_command,
            };
            Icon = runAs switch
            {
                ShellRunAsType.Administrator => Icons.AdminIcon,
                ShellRunAsType.OtherUser => Icons.UserIcon,
                _ => Icons.RunV2Icon,
            };
        }

        public override ICommandResult Invoke()
        {
            return _item.Execute(_runAs);
        }
    }
}
