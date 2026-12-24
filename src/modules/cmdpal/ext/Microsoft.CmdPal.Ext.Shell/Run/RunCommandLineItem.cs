// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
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
    private readonly ParseCommandlineResult? _parsed;
    private readonly IRunHistoryService _historyService;
    private readonly ITelemetryService? _telemetryService;
    private readonly RunCommandSource _source;
    private readonly Action<string> _addToHistory;
    private volatile CommandMenu _menu;

    internal RunExecutableTrust Trust { get; init; } = RunExecutableTrust.Session;

    public override IContextItem[] MoreCommands => _menu.Items.Value;

    internal RunCommandLineItem(
        string commandLine,
        ParseCommandlineResult? parsed,
        RunSettings settings,
        IRunHistoryService historyService,
        ITelemetryService? telemetryService,
        RunCommandSource source,
        bool? isDirectory = false,
        Action<string>? addToHistory = null)
        : base(parsed?.FilePath ?? RunHistory.ExpandCommandLine(commandLine), isDirectory)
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

        _menu = new CommandMenu(this, settings);
        Command = CreatePrimaryCommand(settings);
    }

    internal bool HasArguments => !string.IsNullOrEmpty(_parsed?.Arguments);

    internal Action<ProcessStartInfo> Launch { get; set; } = static startInfo =>
    {
        using var process = Process.Start(startInfo);
    };

    // Enter opens a standalone folder or URI. Explicit shell actions still receive the original text.
    private bool IsStandaloneFolderOrUri => _parsed is { Success: true } target && !HasArguments && (target.IsUri || IsDirectory == true);

    internal bool HasTarget(ParseCommandlineResult? parsed, bool? isDirectory)
    {
        return _parsed?.FilePath == parsed?.FilePath && _parsed?.Arguments == parsed?.Arguments &&
            _parsed?.IsUri == parsed?.IsUri && IsDirectory == isDirectory;
    }

    internal void UpdateSettings(RunSettings settings)
    {
        if (_menu.Settings == settings)
        {
            return;
        }

        _menu = new CommandMenu(this, settings);
        Command = CreatePrimaryCommand(settings);
        OnPropertyChanged(nameof(MoreCommands));
    }

    // Discovery publishes new choices from a worker thread. Read the settings and menu as one snapshot.
    private sealed class CommandMenu
    {
        internal CommandMenu(RunCommandLineItem owner, RunSettings settings)
        {
            Settings = settings;
            Items = new Lazy<IContextItem[]>(() => owner.BuildContextMenu(settings));
        }

        internal RunSettings Settings { get; }

        internal Lazy<IContextItem[]> Items { get; }
    }

    private RunCommand CreatePrimaryCommand(RunSettings settings)
    {
        var shell = IsStandaloneFolderOrUri ? null : settings.Primary;
        return new RunCommand(this, shell, ShellRunAsType.None)
        {
            RecheckTarget = shell is not null && (_parsed is null || IsDirectory is null),
        };
    }

    private IContextItem[] BuildContextMenu(RunSettings settings)
    {
        // CmdPal assigns Ctrl+Enter to the first visible context command.
        return
        [
            new CommandContextItem(CreateCommand(IsStandaloneFolderOrUri ? settings.Shell : settings.Secondary, ShellRunAsType.None)),
            CreateRunWithMenu(settings),
            .. RunExeItem.BuildContextMenu(
                FullPath,
                CreateCommand(settings.Primary, ShellRunAsType.Administrator),
                CreateCommand(settings.Primary, ShellRunAsType.OtherUser),
                showRunAs: settings.UseShellByDefault || IsDirectory != true),
        ];
    }

    private CommandContextItem CreateRunWithMenu(RunSettings settings)
    {
        // CmdPal presents the parent command as the first shell in the submenu.
        var choices = settings.Choices;
        var items = new List<IContextItem>();
        for (var i = 0; i < choices.Count; i++)
        {
            var shell = choices[i];
            if (i > 0)
            {
                items.Add(new CommandContextItem(CreateChoice(shell)));
            }

            if (settings.ShowAdminInRunWith)
            {
                items.Add(new CommandContextItem(CreateChoice(shell, ShellRunAsType.Administrator)));
            }

            if (settings.ShowDifferentUserInRunWith)
            {
                items.Add(new CommandContextItem(CreateChoice(shell, ShellRunAsType.OtherUser)));
            }
        }

        return new CommandContextItem(CreateChoice(choices[0]))
        {
            Title = Resources.run_with,
            Icon = Icons.ShellIcon,
            MoreCommands = items.ToArray(),
        };

        RunCommand CreateChoice(RunShell shell, ShellRunAsType runAs = ShellRunAsType.None)
        {
            return new RunCommand(this, shell, runAs, isShellChoice: true);
        }
    }

    private ICommand CreateCommand(RunShell? shell, ShellRunAsType runAs)
    {
        return new RunCommand(this, shell, runAs);
    }

    private ParseCommandlineResult? ResolveTarget()
    {
        if (_parsed is not null)
        {
            return _parsed;
        }

        // A slow lookup may have timed out before it could separate the arguments from the executable.
        try
        {
            var target = _historyService.ParseCommandline(RunHistory.ExpandCommandLine(_commandLine), string.Empty);
            return target is { Success: true, FilePath.Length: > 0 } ? target : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private ICommandResult ExecuteDirect(ShellRunAsType runAs, ParseCommandlineResult? resolvedTarget = null)
    {
        if (_source == RunCommandSource.RunPage && runAs != ShellRunAsType.OtherUser)
        {
            // Windows owns the Run dialog's error UI, including a canceled elevation prompt.
            var directory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var success = _historyService.RunCommand(_commandLine, directory, runAs == ShellRunAsType.Administrator, 0) == 0;
            return Complete(runAs, success, false);
        }

        if ((resolvedTarget ?? ResolveTarget()) is not { } target)
        {
            return Complete(runAs, false, true);
        }

        return Start(new ProcessStartInfo(target.FilePath, target.Arguments ?? string.Empty), runAs, direct: true);
    }

    private ICommandResult ExecuteShell(RunSettings settings, RunShell shell, ShellRunAsType runAs, bool isShellChoice, RunApproval? confirmed = null)
    {
        var host = settings.Host;
        if (host.Kind == TerminalHost.System && runAs == ShellRunAsType.None && settings.ResolveSystemHost is { } resolve)
        {
            host = resolve();
        }

        using var shellFile = Trust.OpenShell(shell);
        using var hostFile = host.Kind == TerminalHost.System ? null : Trust.OpenHost(host);
        if (shellFile is null || (host.Kind != TerminalHost.System && hostFile is null))
        {
            return Unavailable();
        }

        var request = RunApproval.Create(shell, host, shellFile.Identity, hostFile?.Identity, runAs);
        if (confirmed is not null)
        {
            // Reopen both targets on acceptance. Never apply consent to a replacement.
            if (request != confirmed)
            {
                return Unavailable();
            }

            Trust.Approve(request);
        }
        else if (!Trust.IsApproved(request))
        {
            return request.Confirm(() =>
            {
                // A catalog refresh rebuilds the choices and templates even if the selected pair did not change.
                var latest = _menu.Settings;
                var current = isShellChoice ? latest.Choices.FirstOrDefault(choice => choice.Id == shell.Id) : latest.Shell;
                if (current is null || latest.LeaveShellOpen != settings.LeaveShellOpen ||
                    (!isShellChoice && latest.UseShellByDefault != settings.UseShellByDefault))
                {
                    return Unavailable();
                }

                return ExecuteShell(latest, current, runAs, isShellChoice, request);
            });
        }

        // Pass only the checked paths to the launcher, including the shell argument to a host.
        var resolvedShell = shell with { Executable = request.Shell.LaunchPath };
        var resolvedHost = host with { Executable = request.Host?.LaunchPath };
        var startInfo = RunShellLauncher.CreateStartInfo(resolvedShell, resolvedHost, _commandLine, settings.LeaveShellOpen);
        return startInfo is null ? Unavailable() : Start(startInfo, runAs, direct: false);

        ICommandResult Unavailable()
        {
            _telemetryService?.LogRunCommand(_source, runAs, false);
            return CommandResult.ShowToast(Resources.shell_launch_unavailable);
        }
    }

    private ICommandResult Start(ProcessStartInfo startInfo, ShellRunAsType runAs, bool direct)
    {
        // A different account might not have access to the caller's profile.
        startInfo.WorkingDirectory = direct && runAs == ShellRunAsType.OtherUser
            ? string.Empty
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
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
        }
        catch (Win32Exception ex)
        {
            return Complete(runAs, false, ex.NativeErrorCode != ErrorCancelled);
        }

        return Complete(runAs, true, false);
    }

    private ICommandResult Complete(ShellRunAsType runAs, bool success, bool showError)
    {
        if (success)
        {
            _addToHistory(_commandLine);
        }

        _telemetryService?.LogRunCommand(_source, runAs, success);
        return showError ? CommandResult.ShowToast(Resources.cmd_command_failed) : CommandResult.Dismiss();
    }

    private sealed partial class RunCommand : InvokableCommand
    {
        private static readonly CompositeFormat AsAdminFormat = CompositeFormat.Parse(Resources.run_in_shell_as_admin);
        private static readonly CompositeFormat AsUserFormat = CompositeFormat.Parse(Resources.run_in_shell_as_user);

        private static readonly CompositeFormat ShellAsAdminFormat = CompositeFormat.Parse(Resources.shell_choice_as_admin);
        private static readonly CompositeFormat ShellAsUserFormat = CompositeFormat.Parse(Resources.shell_choice_as_user);

        private readonly RunCommandLineItem _item;
        private readonly RunShell? _shell;
        private readonly ShellRunAsType _runAs;
        private readonly bool _isShellChoice;

        internal RunCommand(RunCommandLineItem item, RunShell? shell, ShellRunAsType runAs, bool isShellChoice = false)
        {
            _item = item;
            _shell = shell;
            _runAs = runAs;
            _isShellChoice = isShellChoice;

            Icon = runAs switch
            {
                ShellRunAsType.Administrator or ShellRunAsType.OtherUser when isShellChoice && shell is not null => ShellIconWithBadge.For(shell, runAs),
                ShellRunAsType.Administrator => Icons.AdminIcon,
                ShellRunAsType.OtherUser => Icons.UserIcon,
                _ => shell is null ? Icons.RunV2Icon : Icons.ForShell(shell),
            };

            if (isShellChoice && shell is not null)
            {
                Name = runAs switch
                {
                    ShellRunAsType.Administrator => string.Format(CultureInfo.CurrentCulture, ShellAsAdminFormat, shell.Name),
                    ShellRunAsType.OtherUser => string.Format(CultureInfo.CurrentCulture, ShellAsUserFormat, shell.Name),
                    _ => shell.Name,
                };

                return;
            }

            var action = shell?.ActionName ?? Resources.run_directly;

            Name = runAs switch
            {
                ShellRunAsType.Administrator when shell is null => Resources.cmd_run_as_administrator,
                ShellRunAsType.OtherUser when shell is null => Resources.cmd_run_as_user,
                ShellRunAsType.Administrator => string.Format(CultureInfo.CurrentCulture, AsAdminFormat, action),
                ShellRunAsType.OtherUser => string.Format(CultureInfo.CurrentCulture, AsUserFormat, action),
                _ => action,
            };
        }

        internal bool RecheckTarget { get; init; }

        public override ICommandResult Invoke()
        {
            // Only Enter needs to recover a folder or URI missed by the search deadline.
            if (RecheckTarget && _item.ResolveTarget() is { Success: true } target &&
                string.IsNullOrEmpty(target.Arguments) && (target.IsUri || Directory.Exists(target.FilePath)))
            {
                return _item.ExecuteDirect(_runAs, target);
            }

            return _shell is null
                ? _item.ExecuteDirect(_runAs)
                : _item.ExecuteShell(_item._menu.Settings, _shell, _runAs, _isShellChoice);
        }
    }
}
