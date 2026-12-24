// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Common.Helpers;
using Microsoft.CmdPal.Ext.Shell.Helpers;
using Microsoft.Win32;

namespace Microsoft.CmdPal.Ext.Run;

internal sealed record RunShellCatalog(IReadOnlyList<RunShell> Shells, IReadOnlyList<RunTerminal> Hosts)
{
    internal static readonly RunShell[] Inbox = [RunShell.CommandPrompt, RunShell.WindowsPowerShell];

    internal static readonly RunShellCatalog Initial = new(Inbox, new RunTerminal[] { default });

    // These families already have persisted choice IDs. Other registrations use their package family.
    private static readonly (string Family, TerminalHost Kind, string Alias)[] LegacyHosts =
    [
        ("Microsoft.WindowsTerminal_8wekyb3d8bbwe", TerminalHost.Terminal, "wt.exe"),
        ("Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe", TerminalHost.TerminalPreview, "wt.exe"),
        ("Microsoft.WindowsTerminalCanary_8wekyb3d8bbwe", TerminalHost.TerminalCanary, "wt.exe"),
        ("Microsoft.IntelligentTerminal_8wekyb3d8bbwe", TerminalHost.IntelligentTerminal, "wtai.exe"),
    ];

    private static readonly (string Alias, TerminalHost Kind)[] Launchers =
    [
        ("wt.exe", TerminalHost.Terminal),
        ("wtai.exe", TerminalHost.IntelligentTerminal),
        ("wezterm-gui.exe", TerminalHost.WezTerm),
        ("wezterm.exe", TerminalHost.WezTerm),
        ("alacritty.exe", TerminalHost.Alacritty),
    ];

    internal string[] NeedsTemplate { get; init; } = [];

    internal bool IsPartial { get; init; }

    internal static async Task<RunShellCatalog> DetectRegisteredAsync(CancellationToken cancellationToken)
    {
        var (registrations, isPartial) = await TerminalRegistration.FindAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return FromRegistrations(registrations, local, CreateFileProbe(cancellationToken)) with { IsPartial = isPartial };
    }

    internal static RunShellCatalog DetectLocal(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var git = ReadRegistry(@"HKEY_CURRENT_USER\Software\GitForWindows", "InstallPath")
            ?? ReadRegistry(@"HKEY_LOCAL_MACHINE\Software\GitForWindows", "InstallPath");
        var distro = ReadRegistry(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Lxss", "DefaultDistribution");

        return Detect(
            Environment.GetEnvironmentVariable("PATH") ?? string.Empty,
            programs,
            local,
            git,
            !string.IsNullOrWhiteSpace(distro),
            CreateFileProbe(cancellationToken));
    }

    private static Func<string, bool> CreateFileProbe(CancellationToken cancellationToken)
    {
        // A mapped drive on PATH can stall provider startup when its share is offline.
        var networkDrives = DriveInfo.GetDrives()
            .Where(drive => drive.DriveType == DriveType.Network)
            .Select(drive => drive.Name[0])
            .ToHashSet();

        return path =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return !networkDrives.Contains(char.ToUpperInvariant(path[0])) && File.Exists(path);
        };
    }

    internal static RunShellCatalog Detect(
        string path,
        string programs,
        string local,
        string? git,
        bool hasDistribution,
        Func<string, bool> exists)
    {
        // Ignore relative and UNC entries. In particular, never probe the app's working directory.
        var directories = path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => Environment.ExpandEnvironmentVariables(entry.Trim('"')))
            .Where(IsLocalPath)
            .Select(Path.TrimEndingDirectorySeparator)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var windowsApps = Path.Combine(local, "Microsoft", "WindowsApps");
        var shells = new List<RunShell>(Inbox);
        var hosts = new List<RunTerminal> { default };

        AddShell(ExecutionShell.PowerShellSeven, Find("pwsh.exe", Path.Combine(programs, "PowerShell", "7"), windowsApps));
        var gitDirectories = new[] { git, Path.Combine(programs, "Git"), Path.Combine(local, "Programs", "Git") }
            .Where(dir => !string.IsNullOrEmpty(dir))
            .Select(dir => Path.Combine(dir!, "bin"))
            .Concat(directories.Where(dir => dir.EndsWith(@"\Git\bin", StringComparison.OrdinalIgnoreCase)))
            .Concat(directories.Where(dir => dir.EndsWith(@"\Git\cmd", StringComparison.OrdinalIgnoreCase))
                .Select(dir => Path.Combine(Path.GetDirectoryName(dir)!, "bin")));

        // System32\bash.exe is the WSL compatibility launcher, not Git Bash.
        AddShell(ExecutionShell.GitBash, gitDirectories.Where(IsLocalPath)
            .Select(dir => Path.Combine(dir, "bash.exe")).FirstOrDefault(exists));
        if (hasDistribution)
        {
            AddShell(ExecutionShell.Wsl, Find("wsl.exe", Environment.SystemDirectory));
        }

        AddShell(ExecutionShell.Nushell, Find("nu.exe", Path.Combine(programs, "nu", "bin"), Path.Combine(programs, "Nushell")));

        var consoleHost = Path.Combine(Environment.SystemDirectory, "conhost.exe");
        if (exists(consoleHost))
        {
            hosts.Add(new RunTerminal(TerminalHost.ConsoleHost, consoleHost));
        }

        // A family-specific alias still identifies its edition if Windows returns an incomplete catalog.
        foreach (var (family, kind, alias) in LegacyHosts)
        {
            AddHost(kind, PackageAlias(windowsApps, family, alias, exists));
        }

        // The shared wt.exe may redirect to any edition. Never use it for the saved stable Terminal ID.
        if (!hosts.Any(IsTerminalEdition))
        {
            AddHost(TerminalHost.TerminalAlias, Find("wt.exe", windowsApps));
        }

        AddHost(TerminalHost.WezTerm, Find("wezterm-gui.exe", Path.Combine(programs, "WezTerm")) ?? Find("wezterm.exe", Path.Combine(programs, "WezTerm")));
        AddHost(TerminalHost.Alacritty, Find("alacritty.exe", Path.Combine(programs, "Alacritty")));
        return new RunShellCatalog(shells, hosts);

        string? Find(string executable, params string[] locations)
        {
            return locations.Where(IsLocalPath).Concat(directories).Select(dir => Path.Combine(dir, executable)).FirstOrDefault(exists);
        }

        void AddShell(ExecutionShell kind, string? executable)
        {
            if (executable is not null)
            {
                shells.Add(new RunShell(kind, executable));
            }
        }

        void AddHost(TerminalHost kind, string? executable)
        {
            if (executable is not null)
            {
                hosts.Add(new RunTerminal(kind, executable));
            }
        }
    }

    internal static RunShellCatalog FromRegistrations(IEnumerable<TerminalRegistration> registered, string local, Func<string, bool> exists)
    {
        var windowsApps = Path.Combine(local, "Microsoft", "WindowsApps");
        var hosts = new List<RunTerminal> { default };
        var needsTemplate = new List<string>();
        foreach (var registration in registered)
        {
            var family = registration.FamilyName;
            var legacy = LegacyHosts.FirstOrDefault(entry => string.Equals(entry.Family, family, StringComparison.OrdinalIgnoreCase));
            var found = false;
            foreach (var (alias, kind) in Launchers)
            {
                if ((legacy.Family is not null && alias != legacy.Alias) || PackageAlias(windowsApps, family, alias, exists) is not { } executable)
                {
                    continue;
                }

                hosts.Add(legacy.Family is null
                    ? new RunTerminal(kind, executable, registration.DisplayName, PackageFamily: family)
                    : new RunTerminal(legacy.Kind, executable));
                found = true;
                break;
            }

            if (!found)
            {
                needsTemplate.Add(registration.DisplayName);
            }
        }

        return new RunShellCatalog(Inbox, hosts) { NeedsTemplate = needsTemplate.ToArray() };
    }

    internal RunShellCatalog Merge(RunShellCatalog other)
    {
        // Registered and standalone apps can share a launch protocol but have distinct saved IDs.
        var hasEdition = Hosts.Any(IsTerminalEdition) || other.Hosts.Any(IsTerminalEdition);
        var hosts = Hosts.Concat(other.Hosts)
            .Where(item => !hasEdition || item.Kind != TerminalHost.TerminalAlias)
            .DistinctBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new RunShellCatalog(Shells.Concat(other.Shells).DistinctBy(item => item.Id).ToArray(), hosts)
        {
            NeedsTemplate = NeedsTemplate.Union(other.NeedsTemplate, StringComparer.OrdinalIgnoreCase).ToArray(),
            IsPartial = IsPartial || other.IsPartial,
        };
    }

    private static bool IsTerminalEdition(RunTerminal host)
    {
        return host.Kind is TerminalHost.Terminal or TerminalHost.TerminalPreview or TerminalHost.TerminalCanary;
    }

    private static string? PackageAlias(string windowsApps, string family, string alias, Func<string, bool> exists)
    {
        var executable = Path.Combine(windowsApps, family, alias);
        return IsLocalPath(executable) && exists(executable) ? executable : null;
    }

    internal static RunShell? ParseShell(string name, string template)
    {
        var tokens = ParseTemplate(name, template, "{command}");
        return tokens is null ? null : new RunShell(ExecutionShell.Custom, tokens[0], name, tokens[1..^1]);
    }

    internal static RunTerminal? ParseHost(string name, string template)
    {
        var tokens = ParseTemplate(name, template, "{shell}", "{args}");
        return tokens is null ? null : new RunTerminal(TerminalHost.Custom, tokens[0], name, tokens[1..^2]);
    }

    private static string[]? ParseTemplate(string name, string template, params ReadOnlySpan<string> suffix)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.Contains(',') ||
            string.IsNullOrWhiteSpace(template) || template.AsSpan().ContainsAny('\0', '\r', '\n'))
        {
            return null;
        }

        // Only fixed flags precede the placeholders. User input is appended after parsing the template.
        var tokens = CommandLineParser.Parse(template.Trim());
        if (tokens.Length <= suffix.Length || !tokens.AsSpan(^suffix.Length..).SequenceEqual(suffix))
        {
            return null;
        }

        foreach (var flag in tokens.AsSpan(1, tokens.Length - suffix.Length - 1))
        {
            if (flag is "{command}" or "{shell}" or "{args}")
            {
                return null;
            }
        }

        var executable = Environment.ExpandEnvironmentVariables(tokens[0]);
        if (!IsLocalPath(executable) || !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        tokens[0] = executable;
        return tokens;
    }

    private static bool IsLocalPath(string path)
    {
        return Path.IsPathFullyQualified(path) && char.IsAsciiLetter(path[0]) && path[1] == ':';
    }

    private static string? ReadRegistry(string key, string value)
    {
        try
        {
            return Registry.GetValue(key, value, null) as string;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
