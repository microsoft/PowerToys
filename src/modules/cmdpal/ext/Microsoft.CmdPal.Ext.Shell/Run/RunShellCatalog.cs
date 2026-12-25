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

    internal IReadOnlyDictionary<string, string> NeedsTemplate { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<TerminalRegistration> Registrations { get; init; } = [];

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
        return DetectLocal(null, cancellationToken);
    }

    internal static RunShellCatalog DetectLocal(RunShellSelection? selection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var git = selection is null || selection.Shell.Kind == ExecutionShell.GitBash
            ? ReadRegistry(@"HKEY_CURRENT_USER\Software\GitForWindows", "InstallPath")
                ?? ReadRegistry(@"HKEY_LOCAL_MACHINE\Software\GitForWindows", "InstallPath")
            : null;
        var distro = selection is null || selection.Shell.Kind == ExecutionShell.Wsl
            ? ReadRegistry(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Lxss", "DefaultDistribution")
            : null;

        return Detect(
            Environment.GetEnvironmentVariable("PATH") ?? string.Empty,
            programs,
            local,
            git,
            !string.IsNullOrWhiteSpace(distro),
            CreateFileProbe(cancellationToken),
            selection);
    }

    private static Func<string, bool> CreateFileProbe(CancellationToken cancellationToken)
    {
        // A mapped drive on PATH can stall provider startup when its share is offline.
        var networkDrives = new Dictionary<char, bool>();
        return path =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var drive = char.ToUpperInvariant(path[0]);
            if (!networkDrives.TryGetValue(drive, out var network))
            {
                network = new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network;
                networkDrives.Add(drive, network);
            }

            return !network && File.Exists(path);
        };
    }

    internal static RunShellCatalog Detect(
        string path,
        string programs,
        string local,
        string? git,
        bool hasDistribution,
        Func<string, bool> exists,
        RunShellSelection? selection = null)
    {
        // Ignore relative and UNC entries. In particular, never probe the app's working directory.
        var directories = path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => Environment.ExpandEnvironmentVariables(entry.Trim('"')))
            .Where(IsLocalPath)
            .Select(entry => Path.TrimEndingDirectorySeparator(Path.GetFullPath(entry)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var windowsApps = Path.Combine(local, "Microsoft", "WindowsApps");
        var appsPrefix = windowsApps + Path.DirectorySeparatorChar;
        var standaloneDirectories = directories.Where(dir =>
            !dir.Equals(windowsApps, StringComparison.OrdinalIgnoreCase) &&
            !dir.StartsWith(appsPrefix, StringComparison.OrdinalIgnoreCase));
        var shells = new List<RunShell>(Inbox);
        var hosts = new List<RunTerminal> { default };

        AddShell(ExecutionShell.PowerShellSeven, "pwsh.exe", Path.Combine(programs, "PowerShell", "7"), windowsApps);
        var gitDirectories = new[] { git, Path.Combine(programs, "Git"), Path.Combine(local, "Programs", "Git") }
            .Where(dir => !string.IsNullOrEmpty(dir))
            .Select(dir => Path.Combine(dir!, "bin"))
            .Concat(directories.Where(dir => dir.EndsWith(@"\Git\bin", StringComparison.OrdinalIgnoreCase)))
            .Concat(directories.Where(dir => dir.EndsWith(@"\Git\cmd", StringComparison.OrdinalIgnoreCase))
                .Select(dir => Path.Combine(Path.GetDirectoryName(dir)!, "bin")));

        // System32\bash.exe is the WSL compatibility launcher, not Git Bash.
        if (selection is null || selection.Shell.Kind == ExecutionShell.GitBash)
        {
            var bash = gitDirectories.Where(IsLocalPath).Select(dir => Path.Combine(dir, "bash.exe")).FirstOrDefault(ShellExists);
            if (bash is not null)
            {
                shells.Add(new RunShell(ExecutionShell.GitBash, bash));
            }
        }

        if (hasDistribution)
        {
            AddShell(ExecutionShell.Wsl, "wsl.exe", Environment.SystemDirectory);
        }

        AddShell(ExecutionShell.Nushell, "nu.exe", Path.Combine(programs, "nu", "bin"), Path.Combine(programs, "Nushell"));

        var consoleHost = Path.Combine(Environment.SystemDirectory, "conhost.exe");
        if (CheckHost(TerminalHost.ConsoleHost) && HostExists(consoleHost))
        {
            hosts.Add(new RunTerminal(TerminalHost.ConsoleHost, consoleHost));
        }

        // A family-specific alias still identifies its edition if Windows returns an incomplete catalog.
        foreach (var (family, kind, alias) in LegacyHosts)
        {
            if (CheckHost(kind) && PackageAlias(windowsApps, family, alias, HostExists) is { } executable)
            {
                hosts.Add(new RunTerminal(kind, executable));
            }
        }

        // Keep shared aliases separate from standalone executables even when WindowsApps
        // or a package subdirectory occurs first on PATH.
        AddAlias(TerminalHost.TerminalAlias, "wt.exe");
        AddStandalone(TerminalHost.TerminalStandalone, "wt.exe");
        AddStandalone(TerminalHost.WezTerm, "wezterm-gui.exe", Path.Combine(programs, "WezTerm"));
        AddStandalone(TerminalHost.WezTerm, "wezterm.exe", Path.Combine(programs, "WezTerm"));
        AddStandalone(TerminalHost.Alacritty, "alacritty.exe", Path.Combine(programs, "Alacritty"));
        if (directories.Contains(windowsApps, StringComparer.OrdinalIgnoreCase))
        {
            AddAlias(TerminalHost.WezTermAlias, "wezterm-gui.exe");
            AddAlias(TerminalHost.WezTermAlias, "wezterm.exe");
            AddAlias(TerminalHost.AlacrittyAlias, "alacritty.exe");
        }

        // A cached registration must still have its exact, supported family-specific alias.
        if (selection?.Host.PackageFamily is { } package && selection.HostPath is not null &&
            package.Contains('_') && package.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_') &&
            !LegacyHosts.Any(entry => string.Equals(entry.Family, package, StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var (alias, kind) in Launchers)
            {
                if (PackageAlias(windowsApps, package, alias, HostExists) is { } executable)
                {
                    hosts.Add(new RunTerminal(kind, executable, selection.Host.Name, PackageFamily: package));
                    break;
                }
            }
        }

        return new RunShellCatalog(shells, hosts);

        // Only probe paths constructed by normal discovery. Never execute a path read from the cache.
        bool ShellExists(string candidate)
        {
            return (selection?.ShellPath is null || string.Equals(candidate, selection.ShellPath, StringComparison.OrdinalIgnoreCase)) && exists(candidate);
        }

        bool HostExists(string candidate)
        {
            return (selection?.HostPath is null || string.Equals(candidate, selection.HostPath, StringComparison.OrdinalIgnoreCase)) && exists(candidate);
        }

        bool CheckHost(TerminalHost kind)
        {
            return selection is null || (selection.Host.PackageFamily is null && selection.Host.Kind == kind);
        }

        void AddShell(ExecutionShell kind, string file, params string[] locations)
        {
            var candidates = locations.Where(IsLocalPath).Concat(directories).Select(dir => Path.Combine(dir, file));
            if ((selection is null || selection.Shell.Kind == kind) && candidates.FirstOrDefault(ShellExists) is { } executable)
            {
                shells.Add(new RunShell(kind, executable));
            }
        }

        void AddAlias(TerminalHost kind, string file)
        {
            var alias = Path.Combine(windowsApps, file);
            if (CheckHost(kind) && !hosts.Any(host => host.Kind == kind) && IsLocalPath(alias) && HostExists(alias))
            {
                hosts.Add(new RunTerminal(kind, alias));
            }
        }

        void AddStandalone(TerminalHost kind, string file, params string[] locations)
        {
            var candidates = locations.Where(IsLocalPath).Concat(standaloneDirectories).Select(dir => Path.Combine(dir, file));
            if (CheckHost(kind) && !hosts.Any(host => host.Kind == kind) && candidates.FirstOrDefault(HostExists) is { } executable)
            {
                hosts.Add(new RunTerminal(kind, executable));
            }
        }
    }

    internal static RunShellCatalog FromRegistrations(IEnumerable<TerminalRegistration> registered, string local, Func<string, bool> exists)
    {
        var windowsApps = Path.Combine(local, "Microsoft", "WindowsApps");
        var hosts = new List<RunTerminal> { default };
        var needsTemplate = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var registrations = registered.ToArray();
        foreach (var registration in registrations)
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
                var id = legacy.Family is null ? RunTerminal.PackagePrefix + family : legacy.Kind.ToString();
                needsTemplate[id] = registration.DisplayName;
            }
        }

        return new RunShellCatalog(Inbox, hosts) { NeedsTemplate = needsTemplate, Registrations = registrations };
    }

    internal RunShellCatalog LocalChoices()
    {
        return new RunShellCatalog(Shells, Hosts.Where(host => host.PackageFamily is null).ToArray());
    }

    internal RunShellCatalog RegisteredChoices()
    {
        return new RunShellCatalog(Inbox, Hosts.Where(host => host.PackageFamily is not null).ToArray())
        {
            NeedsTemplate = NeedsTemplate,
            Registrations = Registrations,
        };
    }

    private bool CoversHost(string id)
    {
        return NeedsTemplate.ContainsKey(id) || Hosts.Any(host => string.Equals(host.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    internal RunShellCatalog Merge(RunShellCatalog other)
    {
        // Registered and standalone apps can share a launch protocol but have distinct saved IDs.
        var hosts = Hosts.Concat(other.Hosts.Where(host => !NeedsTemplate.ContainsKey(host.Id)))
            .DistinctBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new RunShellCatalog(Shells.Concat(other.Shells).DistinctBy(item => item.Id).ToArray(), hosts)
        {
            NeedsTemplate = NeedsTemplate.Concat(other.NeedsTemplate.Where(entry => !CoversHost(entry.Key)))
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.OrdinalIgnoreCase),
            Registrations = Registrations.Concat(other.Registrations)
                .DistinctBy(item => item.FamilyName, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            IsPartial = IsPartial || other.IsPartial,
        };
    }

    internal RunTerminal ResolveSystemHost()
    {
        // Read the preference on invocation so a change in Windows Settings takes effect
        // without restarting CmdPal. The executable must come from registered discovery.
        const string startup = @"HKEY_CURRENT_USER\Console\%%Startup";
        if (Registrations.Count == 0 ||
            !Guid.TryParse(ReadRegistry(startup, "DelegationConsole"), out var console) ||
            !Guid.TryParse(ReadRegistry(startup, "DelegationTerminal"), out var terminal))
        {
            return default;
        }

        var host = FindSystemHost(console, terminal);
        return File.Exists(host.Executable) ? host : default;
    }

    internal RunTerminal FindSystemHost(Guid console, Guid terminal)
    {
        if (console == Guid.Empty || terminal == Guid.Empty)
        {
            return default;
        }

        var registration = Registrations.FirstOrDefault(item => item.ConsoleClassId == console && item.ClassId == terminal);
        if (registration is null)
        {
            return default;
        }

        var legacy = LegacyHosts.FirstOrDefault(entry => string.Equals(entry.Family, registration.FamilyName, StringComparison.OrdinalIgnoreCase));
        var id = legacy.Family is null ? RunTerminal.PackagePrefix + registration.FamilyName : legacy.Kind.ToString();
        return Hosts.FirstOrDefault(host => string.Equals(host.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    internal IEnumerable<RunTerminal> VisibleHosts(string? selectedId)
    {
        // Hide redundant shared aliases only in the picker. A saved alias must keep working
        // if a new edition is installed or its package registration arrives later.
        var kinds = Hosts.Select(host => host.Kind).ToHashSet();
        foreach (var host in Hosts)
        {
            var redundant = host.Kind switch
            {
                TerminalHost.TerminalAlias => kinds.Contains(TerminalHost.Terminal) || kinds.Contains(TerminalHost.TerminalPreview) ||
                    kinds.Contains(TerminalHost.TerminalCanary) || kinds.Contains(TerminalHost.TerminalStandalone),
                TerminalHost.WezTermAlias => kinds.Contains(TerminalHost.WezTerm),
                TerminalHost.AlacrittyAlias => kinds.Contains(TerminalHost.Alacritty),
                _ => false,
            };
            if (!redundant || host.Id == selectedId)
            {
                yield return host;
            }
        }
    }

    internal static string? ExpectedFamily(RunTerminal host)
    {
        return host.PackageFamily ?? LegacyHosts.FirstOrDefault(entry => entry.Kind == host.Kind).Family;
    }

    private static string? PackageAlias(string windowsApps, string family, string alias, Func<string, bool> exists)
    {
        var executable = Path.Combine(windowsApps, family, alias);
        return IsLocalPath(executable) && exists(executable) ? executable : null;
    }

    internal static string MigrateHostId(string id, string path)
    {
        // Old PATH searches could select a shared alias, a package's own alias or a standalone tool.
        if (id is not (nameof(TerminalHost.TerminalAlias) or nameof(TerminalHost.WezTerm) or nameof(TerminalHost.Alacritty)))
        {
            return id;
        }

        const string apps = @"\Microsoft\WindowsApps";
        var directory = Path.GetDirectoryName(path);
        if (directory?.EndsWith(apps, StringComparison.OrdinalIgnoreCase) == true)
        {
            return id switch
            {
                nameof(TerminalHost.WezTerm) => nameof(TerminalHost.WezTermAlias),
                nameof(TerminalHost.Alacritty) => nameof(TerminalHost.AlacrittyAlias),
                _ => id,
            };
        }

        if (Path.GetDirectoryName(directory)?.EndsWith(apps, StringComparison.OrdinalIgnoreCase) == true)
        {
            var family = Path.GetFileName(directory);
            var legacy = LegacyHosts.FirstOrDefault(entry => string.Equals(entry.Family, family, StringComparison.OrdinalIgnoreCase)
                && string.Equals(entry.Alias, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase));
            return legacy.Family is null ? RunTerminal.PackagePrefix + family : legacy.Kind.ToString();
        }

        return id == nameof(TerminalHost.TerminalAlias) && path.EndsWith(@"\wt.exe", StringComparison.OrdinalIgnoreCase)
            ? nameof(TerminalHost.TerminalStandalone)
            : id;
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
