// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PowerScripts.Client;
using PowerScripts.Core.Cli;
using PowerScripts.Core.Execution;
using PowerScripts.Core.Manifest;
using PowerScripts.Core.Storage;

namespace PowerScripts.Core.Security;

/// <summary>
/// Builds a stable-schema MXC request and launches the native <c>wxc-exec.exe</c>. The executor
/// itself is launched through <see cref="ProcessRunner"/>'s secure launcher, preserving the
/// elevated-host de-elevation guarantee before any sandbox setup occurs.
/// </summary>
public static class MxcProcessRunner
{
    public const string ExecutorEnvironmentVariable = "POWERSCRIPTS_MXC_EXECUTOR";
    public const string WorkspaceEnvironmentVariable = "POWERSCRIPTS_MXC_WORKSPACE";
    public const int UnavailableExitCode = 125;
    public const int LaunchFailedExitCode = 127;

    private const string SchemaVersion = "0.8.0-alpha";
    private static readonly TimeSpan RetainedOutputLifetime = TimeSpan.FromDays(1);
    private const string OwnershipMarker = ".powertoys-powerscripts-run";

    private static readonly JsonSerializerOptions JsonOptions = new(
)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Runs one target inside MXC. The optional seams keep failure/config tests independent from an
    /// installed MXC binary and from real child processes.
    /// </summary>
    public static ProcessRunResult Run(
        ProcessStartInfo target,
        ProcessExecutionContext context,
        MxcEffectivePolicy policy,
        MxcSettings settings,
        string? standardInput = null,
        int timeoutMs = 0,
        IProcessLauncher? launcher = null,
        Func<MxcSettings, string?>? executorResolver = null,
        Func<string>? runDirectoryFactory = null)
    {
        if (settings.PlatformSupport is { Status: MxcSupportStatus.Unsupported } support)
        {
            var message = $"The script sandbox is required but unavailable. {support.Reason} " +
                "To run without sandbox protection, turn it off in PowerScripts settings and confirm the warning.";
            return new ProcessRunResult(UnavailableExitCode, string.Empty, message);
        }

        executorResolver ??= ResolveExecutor;
        var executorPath = executorResolver(settings);
        if (string.IsNullOrWhiteSpace(executorPath))
        {
            return new ProcessRunResult(
                UnavailableExitCode,
                string.Empty,
                "PowerScripts refused to run this script: MXC is enabled, but wxc-exec.exe is unavailable. " + "The bundled MXC runtime is missing. Repair or reinstall PowerToys, or rebuild PowerScripts.Host.");
        }

        launcher ??= ProcessRunner.SecureLauncher;
        string? runDirectory = null;
        string? configPath = null;
        var preserveWorkspace = false;
        var elapsed = Stopwatch.StartNew();

        try
        {
            runDirectory = runDirectoryFactory is null ? CreateRunDirectory(context) : runDirectoryFactory();
            var workspace = Path.Combine(runDirectory, "workspace");
            Directory.CreateDirectory(workspace);

            EnsureWorkspaceOutsideScripts(context, workspace);

            var resolvedTarget = ResolveCommandPath(target.FileName) ?? target.FileName;
            var configJson = BuildConfigurationJson(target, resolvedTarget, context, policy, workspace, timeoutMs);
            configPath = Path.Combine(runDirectory, "mxc-config.json");
            File.WriteAllText(configPath, configJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var executor = new ProcessStartInfo
            {
                FileName = executorPath,
                WorkingDirectory = runDirectory,
                StandardInputEncoding = target.StandardInputEncoding,
                StandardOutputEncoding = target.StandardOutputEncoding,
                StandardErrorEncoding = target.StandardErrorEncoding,
            };
            executor.ArgumentList.Add(configPath);
            executor.ArgumentList.Add("--");
            executor.ArgumentList.Add(resolvedTarget);
            foreach (var argument in target.ArgumentList)
            {
                executor.ArgumentList.Add(argument);
            }

            // MXC owns the contained timeout. A small outer grace period lets it tear down the
            // container and return its normal timeout result before the host kills wxc-exec itself.
            var executorTimeout = timeoutMs > 0 ? checked(timeoutMs + 5000) : 0;
            var result = launcher.Run(executor, standardInput, executorTimeout);
            if (result.ExitCode == 0 && context.HostCli is { } hostCli)
            {
                var remaining = timeoutMs > 0 ? timeoutMs - elapsed.Elapsed.TotalMilliseconds : 0;
                var hostResult = timeoutMs > 0 && remaining <= 0
                    ? new ProcessRunResult(
                        124,
                        string.Empty,
                        "Script timed out before the approved host CLI action could start.")
                    : hostCli.Run(result.StdOut, workspace, timeoutMs > 0 ? Math.Max(1, (int)remaining) : 0);
                result = hostResult with { StdErr = result.StdErr + hostResult.StdErr };
            }

            if (result.ExitCode == 0 && context.HostAction is { } hostAction)
            {
                var remaining = timeoutMs > 0 ? timeoutMs - (int)elapsed.ElapsedMilliseconds : 0;
                var hostResult = timeoutMs > 0 && remaining <= 0
                    ? new ProcessRunResult(124, string.Empty, "Script timed out before its host action.")
                    : hostAction.Run(result.StdOut, workspace, remaining);
                result = hostResult with { StdErr = result.StdErr + hostResult.StdErr };
            }

            if (result.ExitCode == 0 && context.ReturnsFiles)
            {
                try
                {
                    var output = PythonTransformResult.Parse(result.StdOut, PowerScriptDataFormat.Files);
                    ValidateOutputFiles(output.FilePaths!, context, policy, workspace);
                }
                catch (Exception ex) when (ex is InvalidDataException or JsonException)
                {
                    return new ProcessRunResult(2, string.Empty, $"Invalid script output: {ex.Message}");
                }
            }

            // Produced files commonly live below cwd/TEMP. Keep successful non-empty workspaces so
            // returned paths remain valid after this method returns; stale runs are pruned later.
            preserveWorkspace = result.ExitCode == 0 &&
                                Directory.EnumerateFileSystemEntries(workspace).Any();
            return result;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
            Win32Exception or InvalidOperationException or ArgumentException or OverflowException)
        {
            return new ProcessRunResult(
                LaunchFailedExitCode,
                string.Empty,
                $"PowerScripts refused to run this script because MXC configuration or startup failed: {ex.Message}");
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(runDirectory))
            {
                try
                {
                    if (preserveWorkspace)
                    {
                        if (!string.IsNullOrWhiteSpace(configPath) && File.Exists(configPath))
                        {
                            File.Delete(configPath);
                        }
                    }
                    else if (Directory.Exists(runDirectory))
                    {
                        Directory.Delete(runDirectory, recursive: true);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The run has already ended; cleanup is best effort and never triggers a direct fallback.
                }
            }
        }
    }

    internal static void ValidateOutputFiles(IEnumerable<string> paths, ProcessExecutionContext context, MxcEffectivePolicy policy, string workspace)
    {
        var filesystem = policy.Access.Filesystem;
        var allowed = filesystem.ReadWritePaths.Concat(filesystem.ReadOnlyPaths).Concat(context.InputPaths).Append(workspace);
        foreach (var path in paths)
        {
            var normalized = SandboxAccessPolicy.NormalizePath(path);
            if (!string.Equals(path, normalized, StringComparison.OrdinalIgnoreCase) ||
                SandboxAccessPolicy.MatchesPath(path, filesystem.BlockedPaths) ||
                (policy.IsEnabled(MxcPolicies.Filesystem) && !SandboxAccessPolicy.MatchesPath(path, allowed)))
            {
                throw new InvalidDataException("File results must be inside this run's workspace or an authorized file scope.");
            }

            SandboxAccessPolicy.RequireExistingPath(path);
            if (!File.Exists(path))
            {
                throw new InvalidDataException("File results must refer to existing files.");
            }
        }
    }

    /// <summary>Creates the schema 0.8 request without launching MXC.</summary>
    public static string BuildConfigurationJson(
        ProcessStartInfo target,
        string resolvedTargetPath,
        ProcessExecutionContext context,
        MxcEffectivePolicy policy,
        string workspace,
        int timeoutMs)
    {
        if (!policy.Enabled)
        {
            throw new InvalidOperationException("An MXC configuration cannot be built when MXC is disabled.");
        }

        EnsureWorkspaceOutsideScripts(context, workspace);
        SandboxAccessPolicy.Validate(policy.Access);
        ValidateFilesystemScopes(target, resolvedTargetPath, context, policy, workspace);

        var process = new Dictionary<string, object?>
        {
            ["cwd"] = workspace,
            ["env"] = BuildSanitizedEnvironment(target, resolvedTargetPath, workspace, context.HostCli?.Token),
            ["timeout"] = timeoutMs,
        };

        var config = new Dictionary<string, object?>
        {
            ["version"] = SchemaVersion,
            ["containerId"] = "powerscripts-" + Guid.NewGuid().ToString("N"),
            ["containment"] = "processcontainer",
            ["fallback"] = new Dictionary<string, object?> { ["allowDaclMutation"] = false },
            ["process"] = process,
            ["lifecycle"] = new Dictionary<string, object?>
            {
                ["destroyOnExit"] = true,
                ["preservePolicy"] = false,
            },
        };

        var restrictFilesystem = policy.IsEnabled(MxcPolicies.Filesystem);
        config["filesystem"] = new Dictionary<string, object?>
        {
            ["readonlyPaths"] = BuildReadonlyPaths(target, resolvedTargetPath, context, policy, workspace),
            ["readwritePaths"] = restrictFilesystem
                ? new[] { Path.GetFullPath(workspace) }.Concat(policy.Access.Filesystem.ReadWritePaths).ToArray()
                : BuildHostFilesystemReadwritePaths(workspace).Concat(policy.Access.Filesystem.ReadWritePaths).ToArray(),
            ["deniedPaths"] = policy.Access.Filesystem.BlockedPaths,
        };

        config["network"] = new Dictionary<string, object?>
        {
            ["egress"] = new Dictionary<string, object?>
            {
                ["default"] = policy.IsEnabled(MxcPolicies.Network) ? "deny" : "allow",
            },
            ["ingress"] = new Dictionary<string, object?>
            {
                ["default"] = "deny",
                ["hostLoopback"] = "deny",
            },
        };

        var processContainer = new Dictionary<string, object?>();
        if (policy.IsEnabled(MxcPolicies.LeastPrivilege))
        {
            processContainer["leastPrivilege"] = true;
        }

        var restrictUi = policy.IsEnabled(MxcPolicies.Ui);
        config["ui"] = new Dictionary<string, object?>
        {
            // PowerShell initializes Win32k even without showing UI. Omission would disable it.
            ["disable"] = false,
            ["clipboard"] = restrictUi ? "none" : "all",
            ["injection"] = !restrictUi || policy.Access.Desktop.AllowInputSimulation,
        };
        processContainer["ui"] = new Dictionary<string, object?>
        {
            ["isolation"] = restrictUi && !policy.Access.Desktop.AllowWindowInteraction ? "container" : "desktop",
            ["desktopSystemControl"] = !restrictUi,
            ["systemSettings"] = policy.IsEnabled(MxcPolicies.SystemSettings) ? "none" : "all",
            ["ime"] = !restrictUi,
        };

        if (processContainer.Count > 0)
        {
            config["processContainer"] = processContainer;
        }

        return JsonSerializer.Serialize(config, JsonOptions);
    }

    /// <summary>
    /// Resolves <c>wxc-exec.exe</c> in priority order: explicit setting, environment override,
    /// adjacent to the host, then PATH.
    /// </summary>
    public static string? ResolveExecutor(MxcSettings settings) =>
        ResolveExecutor(
            settings,
            Environment.GetEnvironmentVariable(ExecutorEnvironmentVariable),
            AppContext.BaseDirectory,
            Environment.GetEnvironmentVariable("PATH"));

    public static string? ResolveExecutor(
        MxcSettings settings,
        string? environmentOverride,
        string appBaseDirectory,
        string? pathEnvironment)
    {
        foreach (var candidate in new[]
        {
            settings.ExecutorPath,
            environmentOverride,
            Path.Combine(appBaseDirectory, "wxc-exec.exe"),
        })
        {
            var resolved = ResolveCandidate(candidate, pathEnvironment);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        return FindOnPath("wxc-exec.exe", pathEnvironment);
    }

    internal static string CreateRunDirectory(ProcessExecutionContext context, string? root = null)
    {
        root ??= Path.Combine(Path.GetTempPath(), "PowerScripts", "runs");
        EnsureWorkspaceOutsideScripts(context, root);
        Directory.CreateDirectory(root);
        SandboxAccessPolicy.RequireExistingPath(root);
        DeleteStaleRunDirectories(root);
        return CreateOwnedRunDirectory(root);
    }

    internal static string CreateOwnedRunDirectory(string root)
    {
        var path = Path.Combine(root, "mxc-" + Guid.NewGuid().ToString("N"));
        if (Directory.Exists(path))
        {
            throw new IOException("The PowerScripts run directory already exists.");
        }

        Directory.CreateDirectory(path);
        using var marker = new FileStream(Path.Combine(path, OwnershipMarker), FileMode.CreateNew, FileAccess.Write);
        marker.Write(Encoding.UTF8.GetBytes(Path.GetFullPath(path)));
        return path;
    }

    internal static void DeleteStaleRunDirectories(string root, TimeSpan? retention = null)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        var cutoff = DateTime.UtcNow - (retention ?? RetainedOutputLifetime);
        SandboxAccessPolicy.RequireExistingPath(root);
        foreach (var directory in Directory.EnumerateDirectories(root, "mxc-*"))
        {
            try
            {
                var marker = new FileInfo(Path.Combine(directory, OwnershipMarker));
                if (Directory.GetLastWriteTimeUtc(directory) < cutoff &&
                    !File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint) &&
                    marker.Exists && !marker.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                    marker.Length == Encoding.UTF8.GetByteCount(Path.GetFullPath(directory)) &&
                    File.ReadAllText(marker.FullName).Equals(Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"PowerScripts could not remove the stale MXC run directory '{directory}': {ex.Message}");
            }
        }
    }

    internal static void EnsureWorkspaceOutsideScripts(ProcessExecutionContext context, string workspace)
    {
        foreach (var protectedRoot in new[] { context.ScriptsRoot, context.ScriptDirectory })
        {
            if (!string.IsNullOrWhiteSpace(protectedRoot) &&
                (IsSameOrChild(protectedRoot, workspace) || IsSameOrChild(workspace, protectedRoot)))
            {
                throw new InvalidOperationException(
                    "The MXC temporary workspace overlaps the configured scripts directory.");
            }
        }
    }

    private static List<string> BuildReadonlyPaths(
        ProcessStartInfo target,
        string resolvedTargetPath,
        ProcessExecutionContext context,
        MxcEffectivePolicy policy,
        string workspace)
    {
        var filesystem = policy.Access.Filesystem;
        var paths = new HashSet<string>(BuildRequiredReadOnlyPaths(target, resolvedTargetPath, context, policy.Access.Desktop.AllowedApplications), StringComparer.OrdinalIgnoreCase);
        foreach (var path in filesystem.ReadOnlyPaths)
        {
            AddExistingPath(paths, path);
        }

        var restrictFilesystem = policy.IsEnabled(MxcPolicies.Filesystem);
        if (restrictFilesystem)
        {
            foreach (var inputPath in context.InputPaths)
            {
                if (!SandboxAccessPolicy.MatchesPath(inputPath, filesystem.ReadWritePaths))
                {
                    AddExistingPath(paths, inputPath);
                }
            }
        }

        if (filesystem.WriteBlockedPaths.Count > 0)
        {
            // MXC implements a write block as a read grant. Only narrow an independent grant;
            // volume roots permit traversal, not recursive access to everything on the drive.
            var readableScopes = paths.Concat(filesystem.ReadWritePaths).Append(workspace).Select(Path.GetFullPath)
                .Where(path => Path.GetDirectoryName(path) is not null).ToArray();
            foreach (var blocked in filesystem.WriteBlockedPaths)
            {
                if (!SandboxAccessPolicy.MatchesPath(blocked, readableScopes))
                {
                    throw new InvalidDataException($"Block Write requires an independently readable path: {blocked}. To deny both reads and writes, use Block Read.");
                }

                AddExistingPath(paths, blocked);
            }
        }

        if (restrictFilesystem)
        {
            foreach (var path in paths.ToArray().Concat(filesystem.ReadWritePaths))
            {
                AddExistingPath(paths, Path.GetPathRoot(path));
            }
        }

        return paths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<string> BuildRequiredReadOnlyPaths(
        ProcessStartInfo target,
        string resolvedTargetPath,
        ProcessExecutionContext context,
        IEnumerable<string> applications)
    {
        var paths = new HashSet<string>(BuildProtectedScriptPaths(context), StringComparer.OrdinalIgnoreCase);

        AddExistingPath(paths, AppContext.BaseDirectory);
        AddExistingPath(paths, Environment.SystemDirectory);
        if (SettingsStore.Current is FileSettingsStore store)
        {
            AddExistingPath(paths, store.BaseDirectory);
        }

        foreach (var application in applications)
        {
            AddExistingPath(paths, application);
        }

        if (Path.IsPathRooted(resolvedTargetPath))
        {
            AddExistingPath(
                paths,
                Directory.Exists(resolvedTargetPath) ? resolvedTargetPath : Path.GetDirectoryName(resolvedTargetPath));
        }

        if (!string.IsNullOrWhiteSpace(target.WorkingDirectory))
        {
            AddExistingPath(paths, target.WorkingDirectory);
        }

        if (context.HostCli is { } hostCli)
        {
            foreach (var path in hostCli.RequiredReadOnlyPaths)
            {
                AddExistingPath(paths, path);
            }
        }

        return paths.ToList();
    }

    /// <summary>Checks global rules against known protected paths before saving; invocation-specific paths are checked again at execution.</summary>
    public static void ValidateAccessSettings(SandboxAccessSettings access, string scriptsRoot)
    {
        SandboxAccessPolicy.Validate(access);
        ValidateFilesystemScopes(
            new ProcessStartInfo(),
            string.Empty,
            new ProcessExecutionContext { ScriptsRoot = scriptsRoot },
            access,
            workspace: null);
    }

    private static void ValidateFilesystemScopes(
        ProcessStartInfo target,
        string resolvedTargetPath,
        ProcessExecutionContext context,
        MxcEffectivePolicy policy,
        string workspace) =>
        ValidateFilesystemScopes(target, resolvedTargetPath, context, policy.Access, workspace);

    private static void ValidateFilesystemScopes(
        ProcessStartInfo target,
        string resolvedTargetPath,
        ProcessExecutionContext context,
        SandboxAccessSettings access,
        string? workspace)
    {
        var filesystem = access.Filesystem;
        foreach (var path in filesystem.ReadOnlyPaths.Concat(filesystem.ReadWritePaths).Concat(filesystem.BlockedPaths).Concat(filesystem.WriteBlockedPaths))
        {
            SandboxAccessPolicy.RequireExistingPath(path);
        }

        var protectedPaths = BuildRequiredReadOnlyPaths(target, resolvedTargetPath, context, access.Desktop.AllowedApplications);
        foreach (var writable in filesystem.ReadWritePaths)
        {
            if (protectedPaths.Any(path => SandboxAccessPolicy.IsSameOrChild(writable, path)) ||
                SandboxAccessPolicy.MatchesPath(writable, filesystem.WriteBlockedPaths))
            {
                throw new InvalidDataException("A writable rule cannot target the protected script/settings/runtime/CLI paths or a write-blocked scope.");
            }
        }

        var required = workspace is null ? protectedPaths : protectedPaths.Append(workspace);
        foreach (var blocked in filesystem.BlockedPaths)
        {
            if (required.Any(path => SandboxAccessPolicy.IsSameOrChild(path, blocked) || SandboxAccessPolicy.IsSameOrChild(blocked, path)) ||
                context.InputPaths.Any(path => SandboxAccessPolicy.IsSameOrChild(path, blocked)))
            {
                throw new InvalidDataException("A read block conflicts with the required script/runtime/CLI paths, workspace, or declared input.");
            }
        }

        if (workspace is not null && SandboxAccessPolicy.MatchesPath(workspace, filesystem.WriteBlockedPaths))
        {
            throw new InvalidDataException("The per-run workspace cannot be write-blocked.");
        }
    }

    private static List<string> BuildProtectedScriptPaths(ProcessExecutionContext context)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddExistingPath(paths, context.ScriptsRoot);
        AddExistingPath(paths, context.ScriptDirectory);
        return paths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<string> BuildHostFilesystemReadwritePaths(string workspace)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in Environment.GetLogicalDrives())
        {
            AddExistingPath(paths, root);
        }

        AddExistingPath(paths, workspace);
        return paths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<string> BuildSanitizedEnvironment(
        ProcessStartInfo target,
        string resolvedTargetPath,
        string workspace,
        string? hostCliToken)
    {
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CopyEnvironment(target, environment, "SystemRoot");
        CopyEnvironment(target, environment, "WINDIR");
        CopyEnvironment(target, environment, "ComSpec");
        CopyEnvironment(target, environment, "LOCALAPPDATA");
        CopyEnvironment(target, environment, "PATHEXT");
        CopyEnvironment(target, environment, ScriptExecutor.FilesEnvironmentVariable);

        environment["TEMP"] = workspace;
        environment["TMP"] = workspace;
        environment[WorkspaceEnvironmentVariable] = workspace;
        CopyEnvironment(target, environment, HostActionInvocation.EnvironmentVariable);
        if (hostCliToken is not null)
        {
            environment[HostCliBroker.EnvironmentVariable] = hostCliToken;
        }

        var pathDirectories = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase)
        {
            Environment.SystemDirectory,
        };
        if (Path.IsPathRooted(resolvedTargetPath) && Path.GetDirectoryName(resolvedTargetPath) is { Length: > 0 } targetDirectory)
        {
            pathDirectories.Add(targetDirectory);
        }

        environment["PATH"] = string.Join(Path.PathSeparator, pathDirectories.Where(Directory.Exists));
        return environment
            .OrderBy(
                entry => entry.Key,
                StringComparer.OrdinalIgnoreCase)
            .Select(
                entry => $"{entry.Key}={entry.Value}")
            .ToList();
    }

    private static void CopyEnvironment(
        ProcessStartInfo source,
        IDictionary<string, string> destination,
        string name)
    {
        if (source.Environment.TryGetValue(name, out var value) && !string.IsNullOrEmpty(value))
        {
            destination[name] = value;
        }
    }

    private static void AddExistingPath(ISet<string> paths, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var fullPath = Path.GetFullPath(path);
        if (File.Exists(fullPath) || Directory.Exists(fullPath))
        {
            paths.Add(fullPath);
        }
    }

    private static bool IsSameOrChild(string root, string candidate)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(candidate));
        return relative == "." ||
            (!Path.IsPathRooted(relative) &&
             !relative.Equals("..", StringComparison.Ordinal) &&
             !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    private static string? ResolveCandidate(string? candidate, string? pathEnvironment)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return null;
        }

        candidate = Environment.ExpandEnvironmentVariables(candidate.Trim().Trim('"'));
        if (File.Exists(candidate))
        {
            return Path.GetFullPath(candidate);
        }

        return Path.GetDirectoryName(candidate) is null
            ? FindOnPath(
                candidate,
                pathEnvironment)
            : null;
    }

    private static string? ResolveCommandPath(string command)
    {
        if (File.Exists(command))
        {
            return Path.GetFullPath(command);
        }

        return Path.GetDirectoryName(command) is null
            ? FindOnPath(
                command,
                Environment.GetEnvironmentVariable("PATH"))
            : null;
    }

    private static string? FindOnPath(string fileName, string? pathEnvironment)
    {
        if (string.IsNullOrWhiteSpace(pathEnvironment))
        {
            return null;
        }

        var extensions = Path.HasExtension(
            fileName)
            ? new[] { string.Empty }
            : (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT;.COM")
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var directory in pathEnvironment.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var extension in extensions)
            {
                try
                {
                    var candidate = Path.Combine(directory.Trim('"'), fileName + extension);
                    if (File.Exists(candidate))
                    {
                        return Path.GetFullPath(candidate);
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    // Ignore malformed PATH entries.
                }
            }
        }

        return null;
    }
}
