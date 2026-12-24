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

    // Probe known locations once when the provider loads. Never run a shell to discover it.
    internal static RunShellCatalog Detect()
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var git = ReadRegistry(@"HKEY_CURRENT_USER\Software\GitForWindows", "InstallPath")
            ?? ReadRegistry(@"HKEY_LOCAL_MACHINE\Software\GitForWindows", "InstallPath");
        var distro = ReadRegistry(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Lxss", "DefaultDistribution");

        // A mapped drive on PATH can stall provider startup when its share is offline.
        var networkDrives = DriveInfo.GetDrives()
            .Where(drive => drive.DriveType == DriveType.Network)
            .Select(drive => drive.Name[0])
            .ToHashSet();

        return Detect(
            Environment.GetEnvironmentVariable("PATH") ?? string.Empty,
            programs,
            local,
            git,
            !string.IsNullOrWhiteSpace(distro),
            path => !networkDrives.Contains(char.ToUpperInvariant(path[0])) && File.Exists(path));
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

        // The global wt.exe alias may point to any installed channel. Package aliases pin the choice
        // across updates without storing a versioned installation directory.
        var stable = PackageAlias("Microsoft.WindowsTerminal_8wekyb3d8bbwe", "wt.exe");
        var preview = PackageAlias("Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe", "wt.exe");
        var canary = PackageAlias("Microsoft.WindowsTerminalCanary_8wekyb3d8bbwe", "wt.exe");
        if (stable is null && preview is null && canary is null)
        {
            stable = Find("wt.exe", windowsApps);
        }

        AddHost(TerminalHost.Terminal, stable);
        AddHost(TerminalHost.TerminalPreview, preview);
        AddHost(TerminalHost.TerminalCanary, canary);
        AddHost(TerminalHost.IntelligentTerminal, PackageAlias("Microsoft.IntelligentTerminal_8wekyb3d8bbwe", "wtai.exe"));
        AddHost(TerminalHost.WezTerm, Find("wezterm-gui.exe", Path.Combine(programs, "WezTerm")) ?? Find("wezterm.exe", Path.Combine(programs, "WezTerm")));
        AddHost(TerminalHost.Alacritty, Find("alacritty.exe", Path.Combine(programs, "Alacritty")));
        return new RunShellCatalog(shells, hosts);

        string? PackageAlias(string family, string alias)
        {
            var executable = Path.Combine(windowsApps, family, alias);
            return IsLocalPath(executable) && exists(executable) ? executable : null;
        }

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
