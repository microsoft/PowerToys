// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using PowerScripts.Client;

namespace PowerScripts.Core.Security;

/// <summary>Validates bounded global scopes without resolving hostnames or weakening native containment.</summary>
public static class SandboxAccessPolicy
{
    private const int MaximumEntries = 128;

    public static void Validate(SandboxAccessSettings access)
    {
        ArgumentNullException.ThrowIfNull(access);
        foreach (var paths in new[]
        {
            access.Filesystem.ReadOnlyPaths, access.Filesystem.ReadWritePaths,
            access.Filesystem.BlockedPaths, access.Filesystem.WriteBlockedPaths,
            access.Desktop.AllowedApplications, access.Desktop.AllowedFilePaths,
        })
        {
            CheckCount(paths);
            foreach (var path in paths)
            {
                _ = NormalizePath(path);
            }
        }

        CheckCount(access.Desktop.AllowedUrlHosts);
        foreach (var host in access.Desktop.AllowedUrlHosts)
        {
            _ = NormalizeHost(host);
        }

        foreach (var keys in new[] { access.Desktop.RegistryReadKeys, access.Desktop.RegistryWriteKeys })
        {
            CheckCount(keys);
            foreach (var key in keys)
            {
                _ = NormalizeRegistryKey(key);
            }
        }

        foreach (var application in access.Desktop.AllowedApplications)
        {
            if (!Path.GetExtension(application).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Approved host applications must be explicit .exe paths.");
            }
        }

        foreach (var path in access.Filesystem.ReadOnlyPaths.Concat(access.Filesystem.ReadWritePaths))
        {
            if (NormalizePath(path).Equals(Path.GetPathRoot(Path.GetFullPath(path)), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("MXC drive-root grants do not cascade. Select a specific file or folder rather than a drive root.");
            }
        }
    }

    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 32767 || path.IndexOfAny(['\0', '*', '?']) >= 0 ||
            !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
            path.AsSpan(2).Contains(':'))
        {
            throw new InvalidDataException("Access rules require absolute local paths without wildcards, device paths or alternate data streams.");
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    public static bool IsSameOrChild(string path, string parent)
    {
        path = NormalizePath(path);
        parent = NormalizePath(parent);
        return path.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public static bool MatchesPath(string path, IEnumerable<string> scopes) =>
        scopes.Any(scope => IsSameOrChild(path, scope));

    internal static void RequireExistingPath(string path)
    {
        path = NormalizePath(path);
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            throw new InvalidDataException($"An access-rule path does not exist: {path}");
        }

        for (var current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Host access scopes cannot traverse symbolic links or junctions.");
            }
        }
    }

    public static void ValidateExistingPath(string path) => RequireExistingPath(path);

    public static string NormalizeHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253 || host.IndexOfAny(['\0', '/', '\\', ':', '*', '?', '@']) >= 0 ||
            Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            throw new InvalidDataException("Approved URL hosts must be exact DNS names or IP addresses, not URLs or wildcard patterns.");
        }

        return new IdnMapping().GetAscii(host.TrimEnd('.')).ToLowerInvariant();
    }

    public static string NormalizeRegistryKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 1024 || key.IndexOfAny(['\0', '*', '?', '/']) >= 0)
        {
            throw new InvalidDataException("Registry scopes require an explicit HKCU subkey without wildcards.");
        }

        key = key.Replace("HKCU:", "HKCU", StringComparison.OrdinalIgnoreCase).TrimEnd('\\');
        var parts = key.Split('\\');
        if (parts.Length < 3 || !parts[0].Equals("HKCU", StringComparison.OrdinalIgnoreCase) ||
            parts.Any(part => string.IsNullOrWhiteSpace(part) || part is "." or ".."))
        {
            throw new InvalidDataException("Registry scopes must name a specific HKCU application subkey, not a whole hive.");
        }

        return "HKCU\\" + string.Join('\\', parts.Skip(1));
    }

    public static bool MatchesRegistryKey(string key, IEnumerable<string> scopes)
    {
        key = NormalizeRegistryKey(key);
        return scopes.Select(NormalizeRegistryKey).Any(scope =>
            key.Equals(scope, StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith(scope + '\\', StringComparison.OrdinalIgnoreCase));
    }

    private static void CheckCount(IReadOnlyCollection<string> entries)
    {
        if (entries.Count > MaximumEntries)
        {
            throw new InvalidDataException("An advanced access list cannot contain more than 128 entries.");
        }
    }
}
