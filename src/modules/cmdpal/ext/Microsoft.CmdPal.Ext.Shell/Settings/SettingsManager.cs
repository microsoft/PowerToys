// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;
using System.Text.Json.Nodes;
using Microsoft.CmdPal.Ext.Run;
using Microsoft.CmdPal.Ext.Shell.Properties;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.Ext.Shell.Helpers;

public class SettingsManager : JsonSettingsManager, ISettingsInterface
{
    private const string DirectAction = "direct";
    private const string ShellAction = "shell";
    private const string AppDefaultAction = DirectAction;
    private const string Namespace = "shell";
    private const string PreviousRunAsKey = "shell.ShowRunAsInRunWith";
    private const string SelectionCacheKey = "shell.SelectionCache";
    private const string ExecutablePattern = """^[ \t]*(?i:"(?:[a-z]:\\|%[^%]+%\\)[^"\r\n]+\.exe"|(?:[a-z]:\\|%[^%]+%\\)[^\s"]+\.exe)""";
    private const string FlagsPattern = @"(?:[ \t]+(?!""?\{(?:command|args|shell)\}""?(?:\s|$))\S+)*[ \t]+";

    private static readonly CompositeFormat TemplateHintFormat = CompositeFormat.Parse(Resources.terminal_template_hint);
    private static readonly CompositeFormat UnavailableFormat = CompositeFormat.Parse(Resources.unavailable_choice);

    private readonly ChoiceSetSetting _shellCommandExecution;
    private readonly ChoiceSetSetting _terminalHost;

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

    private readonly ToggleSetting _showAdminInRunWith = new(
        Namespaced(nameof(RunSettings.ShowAdminInRunWith)),
        Resources.show_admin_in_run_with,
        Resources.show_admin_in_run_with,
        false);

    private readonly ToggleSetting _showDifferentUserInRunWith = new(
        Namespaced(nameof(RunSettings.ShowDifferentUserInRunWith)),
        Resources.show_different_user_in_run_with,
        Resources.show_different_user_in_run_with,
        false);

    private readonly KeyValueListSetting _customShells = CustomList(
        "CustomShells",
        Resources.custom_shells,
        Resources.custom_shells_description,
        Resources.custom_shell_placeholder,
        @"\{command\}\s*$",
        Resources.custom_shell_error);

    private readonly KeyValueListSetting _customHosts = CustomList(
        "CustomTerminalHosts",
        Resources.custom_hosts,
        Resources.custom_hosts_description,
        Resources.custom_host_placeholder,
        @"\{shell\}\s+\{args\}\s*$",
        Resources.custom_host_error);

    private JsonObject? _selectionCache;
    private IReadOnlyList<RunShell> _shells = Array.Empty<RunShell>();
    private IReadOnlyList<RunTerminal> _hosts = Array.Empty<RunTerminal>();

    internal RunShellCatalog Installed { get; private set; }

    private string DefaultAction => _defaultAction.Value is DirectAction or ShellAction ? _defaultAction.Value : AppDefaultAction;

    public bool LeaveShellOpen => _leaveShellOpen.Value;

    public string ShellCommandExecution => _shellCommandExecution.Value ?? string.Empty;

    public bool RunAsAdministrator { get; set; }

    public Dictionary<string, int> Count { get; } = [];

    public void AddCmdHistory(string cmdName) => Count[cmdName] = Count.TryGetValue(cmdName, out var currentCount) ? currentCount + 1 : 1;

    public SettingsManager()
        : this(SettingsJsonPath())
    {
    }

    internal SettingsManager(string filePath, RunShellCatalog? installed = null)
    {
        FilePath = filePath;
        Installed = installed ?? RunShellCatalog.Initial;
        _shellCommandExecution = new ChoiceSetSetting(
            Namespaced(nameof(ShellCommandExecution)),
            Resources.shell_command_execution,
            Resources.shell_command_execution_description,
            [new(RunShell.CommandPrompt.Name, RunShell.CommandPrompt.Id)]);
        _terminalHost = new ChoiceSetSetting(
            Namespaced("TerminalHost"),
            Resources.terminal_host,
            Resources.terminal_host_description,
            [new(Resources.host_system, nameof(TerminalHost.System))]);

        Settings.Add(_defaultAction);
        Settings.Add(_shellCommandExecution);
        Settings.Add(_terminalHost);
        Settings.Add(_leaveShellOpen);
        Settings.Add(_showAdminInRunWith);
        Settings.Add(_showDifferentUserInRunWith);
        Settings.Add(_customShells);
        Settings.Add(_customHosts);

        LoadSettings();
        Settings.SettingsChanged += (s, a) => SaveSettings();
    }

    internal static string SettingsJsonPath()
    {
        var directory = Utilities.BaseSettingsPath("Microsoft.CmdPal");
        Directory.CreateDirectory(directory);

        return Path.Combine(directory, $"{Namespace}.settings.json");
    }

    public override void LoadSettings()
    {
        _selectionCache = null;
        base.LoadSettings();
        RefreshChoices(Installed);
    }

    protected override void LoadAdditionalSettings(JsonObject settings)
    {
        // Respect either individual choice if the old combined setting is still present.
        if (settings[PreviousRunAsKey] is JsonValue previous && previous.TryGetValue<string>(out var value) && value == "true")
        {
            foreach (var toggle in new[] { _showAdminInRunWith, _showDifferentUserInRunWith })
            {
                if (!settings.ContainsKey(toggle.Key))
                {
                    toggle.Value = true;
                }
            }
        }

        _selectionCache = settings[SelectionCacheKey] as JsonObject;

        if (_selectionCache is not null && _terminalHost.Value is { } id && CachedString("hostId") == id && CachedString("hostPath") is { } path)
        {
            _terminalHost.Value = RunShellCatalog.MigrateHostId(id, path);
            _selectionCache["hostId"] = _terminalHost.Value;
        }

        // Old selections encoded Terminal and the shell in one number. An explicit host takes precedence.
        var shell = ShellCommandExecution switch
        {
            "3" => ExecutionShell.Powershell,
            "4" => ExecutionShell.PowerShellSeven,
            "5" => ExecutionShell.Cmd,
            _ => (ExecutionShell?)null,
        };

        if (shell.HasValue)
        {
            _shellCommandExecution.Value = shell.Value.ToString("D");
            if (!settings.ContainsKey(_terminalHost.Key))
            {
                _terminalHost.Value = nameof(TerminalHost.Terminal);
            }
        }
    }

    protected override void SaveAdditionalSettings(JsonObject settings)
    {
        settings.Remove(PreviousRunAsKey);
        var selection = GetSelection();
        var shell = selection.Shell;
        var host = selection.Host;
        var cache = new JsonObject();

        // Custom templates are already persisted. Never copy their arguments or command text.
        if (shell.Kind is ExecutionShell.PowerShellSeven or ExecutionShell.GitBash or ExecutionShell.Wsl or ExecutionShell.Nushell)
        {
            cache["shellId"] = shell.Id;
            cache["shellPath"] = shell.Executable.Length != 0 ? shell.Executable : selection.ShellPath;
        }

        if (host.PackageFamily is not null || host.Kind is not (TerminalHost.System or TerminalHost.Custom))
        {
            cache["hostId"] = host.Id;
            cache["hostPath"] = host.Executable ?? selection.HostPath;
            if (host.PackageFamily is not null)
            {
                cache["hostName"] = host.Name;
            }
        }

        _selectionCache = cache;
        if (cache.Count == 0)
        {
            settings.Remove(SelectionCacheKey);
        }
        else
        {
            settings[SelectionCacheKey] = cache;
        }
    }

    private string? CachedString(string key)
    {
        return _selectionCache?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    internal RunShellSelection GetSelection()
    {
        var settings = GetRunSettings();
        return new RunShellSelection(
            settings.Shell,
            settings.Host,
            CachedString("shellId") == settings.Shell.Id ? CachedString("shellPath") : null,
            CachedString("hostId") == settings.Host.Id ? CachedString("hostPath") : null);
    }

    public override void SaveSettings()
    {
        RefreshChoices(Installed);
        base.SaveSettings();
    }

    internal RunSettings GetRunSettings()
    {
        var shell = _shells.FirstOrDefault(item => item.Id == ShellCommandExecution);
        var host = _hosts.FirstOrDefault(item => item.Id == _terminalHost.Value);
        var choices = shell?.Executable.Length == 0 ? _shells.Where(item => item != shell).ToArray() : _shells;
        return new RunSettings(
            shell,
            DefaultAction == ShellAction,
            LeaveShellOpen,
            host,
            choices,
            Installed.ResolveSystemHost,
            _showAdminInRunWith.Value,
            _showDifferentUserInRunWith.Value);
    }

    internal void UpdateCatalog(RunShellCatalog catalog)
    {
        RefreshChoices(catalog);
        Installed = catalog;
    }

    private void RefreshChoices(RunShellCatalog catalog)
    {
        _customHosts.Description = catalog.NeedsTemplate.Count == 0
            ? Resources.custom_hosts_description
            : Resources.custom_hosts_description + " " + string.Format(System.Globalization.CultureInfo.CurrentCulture, TemplateHintFormat, string.Join(", ", catalog.NeedsTemplate.Values.Distinct(StringComparer.OrdinalIgnoreCase)));

        var shells = new List<RunShell>(catalog.Shells);
        var hosts = catalog.VisibleHosts(_terminalHost.Value).ToList();
        foreach (var (name, value) in _customShells.Value ?? [])
        {
            if (RunShellCatalog.ParseShell(name, value) is { } shell && !shells.Any(item => item.Id == shell.Id))
            {
                shells.Add(shell);
            }
        }

        foreach (var (name, value) in _customHosts.Value ?? [])
        {
            if (RunShellCatalog.ParseHost(name, value) is { } host && !hosts.Any(item => item.Id == host.Id))
            {
                hosts.Add(host);
            }
        }

        // A missing installation or deleted template must never run the command in another interpreter.
        if (!shells.Any(item => item.Id == ShellCommandExecution))
        {
            if (ShellCommandExecution.StartsWith(RunShell.CustomPrefix, StringComparison.Ordinal))
            {
                shells.Add(new RunShell(ExecutionShell.Custom, string.Empty, ShellCommandExecution[RunShell.CustomPrefix.Length..]));
            }
            else if (ShellCommandExecution is "6" or "7" or "8" or "9")
            {
                shells.Add(new RunShell(Enum.Parse<ExecutionShell>(ShellCommandExecution), string.Empty));
            }
            else
            {
                _shellCommandExecution.Value = RunShell.CommandPrompt.Id;
            }
        }

        if (_terminalHost.Value is { } selected && !hosts.Any(item => item.Id == selected))
        {
            if (selected.StartsWith(RunShell.CustomPrefix, StringComparison.Ordinal))
            {
                hosts.Add(new RunTerminal(TerminalHost.Custom, null, selected[RunShell.CustomPrefix.Length..]));
            }
            else if (selected.StartsWith(RunTerminal.PackagePrefix, StringComparison.Ordinal))
            {
                var family = selected[RunTerminal.PackagePrefix.Length..];
                var name = CachedString("hostId") == selected ? CachedString("hostName") : null;
                hosts.Add(new RunTerminal(TerminalHost.Custom, null, name ?? family, PackageFamily: family));
            }
            else if (selected != nameof(TerminalHost.Custom) && Enum.IsDefined(typeof(TerminalHost), selected))
            {
                hosts.Add(new RunTerminal(Enum.Parse<TerminalHost>(selected), null));
            }
            else
            {
                _terminalHost.Value = nameof(TerminalHost.System);
            }
        }

        _shells = shells;
        _hosts = hosts;
        _shellCommandExecution.Choices.Clear();
        _terminalHost.Choices.Clear();
        foreach (var shell in shells)
        {
            _shellCommandExecution.Choices.Add(new(ChoiceLabel(shell.Name, shell.Executable.Length != 0), shell.Id));
        }

        foreach (var host in hosts)
        {
            _terminalHost.Choices.Add(new(ChoiceLabel(host.Name, host.Kind == TerminalHost.System || host.Executable is not null), host.Id));
        }
    }

    private static string ChoiceLabel(string name, bool available)
    {
        return available ? name : string.Format(System.Globalization.CultureInfo.CurrentCulture, UnavailableFormat, name);
    }

    private static KeyValueListSetting CustomList(string key, string title, string description, string placeholder, string suffix, string error)
    {
        return new KeyValueListSetting(Namespaced(key), title, description, [])
        {
            PreventDuplicateKeys = true,
            KeyPlaceholder = Resources.custom_name,
            MissingKeyErrorMessage = Resources.custom_name_error,
            DuplicateKeyErrorMessage = Resources.custom_duplicate,
            KeyValidationPattern = @"^[^\s,](?:[^,\r\n]*[^\s,])?$",
            KeyValidationErrorMessage = Resources.custom_name_error,
            ValuePlaceholder = placeholder,
            ValueValidationPattern = ExecutablePattern + FlagsPattern + suffix,
            ValueValidationErrorMessage = error,
        };
    }

    private static string Namespaced(string propertyName)
    {
        return $"{Namespace}.{propertyName}";
    }
}
