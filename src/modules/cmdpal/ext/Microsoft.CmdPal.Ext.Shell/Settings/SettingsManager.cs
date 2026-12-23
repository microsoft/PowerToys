// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Ext.Run;
using Microsoft.CmdPal.Ext.Shell.Properties;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.Ext.Shell.Helpers;

public class SettingsManager : JsonSettingsManager, ISettingsInterface
{
    private const string DirectAction = "direct";
    private const string ShellAction = "shell";
    private const string AppDefaultAction = DirectAction;

    private static readonly string _namespace = "shell";

    private static string Namespaced(string propertyName) => $"{_namespace}.{propertyName}";

    private static readonly List<ChoiceSetSetting.Choice> _choices = RunSettings.Choices
        .Select(choice => new ChoiceSetSetting.Choice(choice.Title, choice.Shell.ToString("D")))
        .ToList();

    private readonly ChoiceSetSetting _defaultAction = new(
        Namespaced(nameof(DefaultAction)),
        Resources.default_action,
        Resources.default_action_description,
        [
            new(Resources.default_action_default, "default"),
            new(Resources.default_action_direct, DirectAction),
            new(Resources.default_action_shell, ShellAction),
        ])
    {
        IgnoreUnknownValue = true,
    };

    private readonly ToggleSetting _leaveShellOpen = new(
        Namespaced(nameof(LeaveShellOpen)),
        Resources.leave_shell_open,
        Resources.leave_shell_open,
        false);

    private readonly ChoiceSetSetting _shellCommandExecution = new(
        Namespaced(nameof(ShellCommandExecution)),
        Resources.shell_command_execution,
        Resources.shell_command_execution_description,
        _choices)
    {
        // The former direct-run option ("2") now uses the default shell for the alternate action.
        IgnoreUnknownValue = true,
    };

    private string DefaultAction => _defaultAction.Value is DirectAction or ShellAction ? _defaultAction.Value : AppDefaultAction;

    public bool LeaveShellOpen => _leaveShellOpen.Value;

    public string ShellCommandExecution => _shellCommandExecution.Value ?? string.Empty;

    public bool RunAsAdministrator { get; set; }

    public Dictionary<string, int> Count { get; } = [];

    public void AddCmdHistory(string cmdName) => Count[cmdName] = Count.TryGetValue(cmdName, out var currentCount) ? currentCount + 1 : 1;

    internal static string SettingsJsonPath()
    {
        var directory = Utilities.BaseSettingsPath("Microsoft.CmdPal");
        Directory.CreateDirectory(directory);

        return Path.Combine(directory, $"{_namespace}.settings.json");
    }

    internal RunSettings GetRunSettings()
    {
        return new RunSettings(Enum.Parse<ExecutionShell>(ShellCommandExecution), DefaultAction == ShellAction, LeaveShellOpen);
    }

    public SettingsManager()
        : this(SettingsJsonPath())
    {
    }

    internal SettingsManager(string filePath)
    {
        FilePath = filePath;

        Settings.Add(_defaultAction);
        Settings.Add(_shellCommandExecution);
        Settings.Add(_leaveShellOpen);

        LoadSettings();

        Settings.SettingsChanged += (s, a) => this.SaveSettings();
    }
}
