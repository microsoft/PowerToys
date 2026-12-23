// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Shell;
using Microsoft.CmdPal.Ext.Shell.Helpers;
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
    private RunSettings _settings;
    private Lazy<IContextItem[]> _lazyMoreCommands;

    public override IContextItem[] MoreCommands => _lazyMoreCommands.Value;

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

        _settings = settings;
        Command = CreatePrimaryCommand(settings);
        _lazyMoreCommands = new Lazy<IContextItem[]>(() => BuildContextMenu(settings));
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
        if (_settings == settings)
        {
            return;
        }

        _settings = settings;
        _lazyMoreCommands = new Lazy<IContextItem[]>(() => BuildContextMenu(settings));
        Command = CreatePrimaryCommand(settings);
        OnPropertyChanged(nameof(MoreCommands));
    }

    private RunCommand CreatePrimaryCommand(RunSettings settings)
    {
        var shell = IsStandaloneFolderOrUri ? ExecutionShell.RunCommand : settings.Primary;
        return new RunCommand(this, shell, ShellRunAsType.None)
        {
            RecheckTarget = shell != ExecutionShell.RunCommand && (_parsed is null || IsDirectory is null),
        };
    }

    private IContextItem[] BuildContextMenu(RunSettings settings)
    {
        // CmdPal assigns Ctrl+Enter to the first visible context command.
        return
        [
            new CommandContextItem(CreateCommand(IsStandaloneFolderOrUri ? settings.Shell : settings.Secondary, ShellRunAsType.None)),
            CreateRunWithMenu(),
            .. RunExeItem.BuildContextMenu(
                FullPath,
                CreateCommand(settings.Primary, ShellRunAsType.Administrator),
                CreateCommand(settings.Primary, ShellRunAsType.OtherUser),
                showRunAs: settings.UseShellByDefault || IsDirectory != true),
        ];
    }

    private CommandContextItem CreateRunWithMenu()
    {
        // CmdPal shows the parent command as the first entry inside its submenu.
        var choices = RunSettings.Choices;
        return new CommandContextItem(CreateChoice(choices[0]))
        {
            Title = Resources.run_with,
            Icon = Icons.ShellIcon,
            MoreCommands = choices.Skip(1).Select(choice => new CommandContextItem(CreateChoice(choice))).ToArray(),
        };

        RunCommand CreateChoice((ExecutionShell Shell, string Title) choice)
        {
            return new RunCommand(this, choice.Shell, ShellRunAsType.None) { Name = choice.Title };
        }
    }

    private ICommand CreateCommand(ExecutionShell shell, ShellRunAsType runAs)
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

    private ICommandResult Execute(ExecutionShell shell, ShellRunAsType runAs, ParseCommandlineResult? resolvedTarget = null)
    {
        // A different account might not have access to the caller's profile.
        var workingDirectory = shell == ExecutionShell.RunCommand && runAs == ShellRunAsType.OtherUser
            ? string.Empty
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var success = false;
        var showError = false;
        if (shell == ExecutionShell.RunCommand && _source == RunCommandSource.RunPage && runAs != ShellRunAsType.OtherUser)
        {
            // Windows owns the Run dialog's error UI, including a canceled elevation prompt.
            success = _historyService.RunCommand(_commandLine, workingDirectory, runAs == ShellRunAsType.Administrator, 0) == 0;
        }
        else
        {
            ProcessStartInfo startInfo;
            if (shell == ExecutionShell.RunCommand)
            {
                if ((resolvedTarget ?? ResolveTarget()) is not { } target)
                {
                    _telemetryService?.LogRunCommand(_source, runAs, false);
                    return CommandResult.ShowToast(Resources.cmd_command_failed);
                }

                startInfo = new ProcessStartInfo(target.FilePath, target.Arguments ?? string.Empty);
            }
            else
            {
                // A shell needs the original text to interpret built-ins, aliases and quoting.
                var (file, arguments) = GetLaunchArguments(shell, _commandLine, _settings.LeaveShellOpen);
                startInfo = new ProcessStartInfo(file, arguments);
            }

            startInfo.WorkingDirectory = workingDirectory;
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

    private static (string File, string Arguments) GetLaunchArguments(ExecutionShell shell, string commandLine, bool keepOpen)
    {
        var useTerminal = shell is ExecutionShell.WindowsTerminalCmd or ExecutionShell.WindowsTerminalPowerShell or ExecutionShell.WindowsTerminalPowerShellSeven;
        if (shell is ExecutionShell.Cmd or ExecutionShell.WindowsTerminalCmd)
        {
            // /s strips the outer quotes and leaves quotes inside the command intact.
            var switches = keepOpen ? "/s /k" : "/s /c";
            if (useTerminal)
            {
                // Terminal splits commands on unescaped semicolons and re-quotes arguments with spaces.
                var argument = ShellArgumentBuilder.BuildArguments(commandLine.Replace(";", @"\;", StringComparison.Ordinal));
                return ("wt.exe", $"cmd.exe {switches} {argument}");
            }

            return ("cmd.exe", $"{switches} \"{commandLine}\"");
        }

        var executable = shell is ExecutionShell.PowerShellSeven or ExecutionShell.WindowsTerminalPowerShellSeven ? "pwsh.exe" : "powershell.exe";
        var noExit = keepOpen ? "-NoExit " : string.Empty;
        if (useTerminal)
        {
            // Pass the script as one argument so Terminal cannot reinterpret its quotes or semicolons.
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(commandLine));
            return ("wt.exe", $"{executable} {noExit}-EncodedCommand {encoded}");
        }

        return (executable, $"{noExit}-Command {ShellArgumentBuilder.BuildArguments(commandLine)}");
    }

    private sealed partial class RunCommand : InvokableCommand
    {
        private static readonly CompositeFormat AsAdminFormat = CompositeFormat.Parse(Resources.run_in_shell_as_admin);
        private static readonly CompositeFormat AsUserFormat = CompositeFormat.Parse(Resources.run_in_shell_as_user);

        private readonly RunCommandLineItem _item;
        private readonly ExecutionShell _shell;
        private readonly ShellRunAsType _runAs;

        internal RunCommand(RunCommandLineItem item, ExecutionShell shell, ShellRunAsType runAs)
        {
            _item = item;
            _shell = shell;
            _runAs = runAs;

            var action = shell switch
            {
                ExecutionShell.Cmd or ExecutionShell.WindowsTerminalCmd => Resources.run_command_in_command_prompt,
                ExecutionShell.Powershell or ExecutionShell.WindowsTerminalPowerShell => Resources.run_command_in_powershell,
                ExecutionShell.PowerShellSeven or ExecutionShell.WindowsTerminalPowerShellSeven => Resources.run_command_in_powershell_seven,
                _ => Resources.run_directly,
            };

            Name = runAs switch
            {
                ShellRunAsType.Administrator when shell == ExecutionShell.RunCommand => Resources.cmd_run_as_administrator,
                ShellRunAsType.OtherUser when shell == ExecutionShell.RunCommand => Resources.cmd_run_as_user,
                ShellRunAsType.Administrator => string.Format(CultureInfo.CurrentCulture, AsAdminFormat, action),
                ShellRunAsType.OtherUser => string.Format(CultureInfo.CurrentCulture, AsUserFormat, action),
                _ => action,
            };
            Icon = runAs switch
            {
                ShellRunAsType.Administrator => Icons.AdminIcon,
                ShellRunAsType.OtherUser => Icons.UserIcon,
                _ => shell == ExecutionShell.RunCommand ? Icons.RunV2Icon : Icons.ShellIcon,
            };
        }

        internal bool RecheckTarget { get; init; }

        public override ICommandResult Invoke()
        {
            // Only Enter needs to recover a folder or URI missed by the search deadline.
            if (RecheckTarget && _item.ResolveTarget() is { Success: true } target &&
                string.IsNullOrEmpty(target.Arguments) && (target.IsUri || Directory.Exists(target.FilePath)))
            {
                return _item.Execute(ExecutionShell.RunCommand, _runAs, target);
            }

            return _item.Execute(_shell, _runAs);
        }
    }
}
