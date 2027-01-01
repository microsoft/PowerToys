// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace PowerScripts.Client;

/// <summary>Global advanced access scopes shared by the execution engine and configuration UI.</summary>
public sealed class SandboxAccessSettings
{
    /// <summary>Gets or sets additional file grants and blocks.</summary>
    public SandboxFilesystemAccess Filesystem { get; set; } = new();

    /// <summary>Gets or sets Windows desktop and host-action permissions.</summary>
    public SandboxDesktopAccess Desktop { get; set; } = new();

    /// <summary>Gets a value indicating whether any scope broadens access and requires risk acceptance.</summary>
    [JsonIgnore]
    public bool HasGrants =>
        Filesystem.ReadOnlyPaths.Count > 0 || Filesystem.ReadWritePaths.Count > 0 ||
        Desktop.HasGrants;

    /// <summary>Gets a value indicating whether explicit filesystem rules are configured.</summary>
    [JsonIgnore]
    public bool HasFilesystemRules =>
        Filesystem.ReadOnlyPaths.Count > 0 || Filesystem.ReadWritePaths.Count > 0 ||
        Filesystem.BlockedPaths.Count > 0 || Filesystem.WriteBlockedPaths.Count > 0;

    /// <summary>Creates normalized independent collections, including safe defaults for missing sections.</summary>
    public SandboxAccessSettings Clone() => new()
    {
        Filesystem = new()
        {
            ReadOnlyPaths = Copy(Filesystem?.ReadOnlyPaths),
            ReadWritePaths = Copy(Filesystem?.ReadWritePaths),
            BlockedPaths = Copy(Filesystem?.BlockedPaths),
            WriteBlockedPaths = Copy(Filesystem?.WriteBlockedPaths),
        },
        Desktop = new()
        {
            AllowWindowInteraction = Desktop?.AllowWindowInteraction ?? false,
            AllowInputSimulation = Desktop?.AllowInputSimulation ?? false,
            AllowNotifications = Desktop?.AllowNotifications ?? false,
            AllowDialogs = Desktop?.AllowDialogs ?? false,
            AllowApplicationLaunch = Desktop?.AllowApplicationLaunch ?? false,
            AllowRegistryAccess = Desktop?.AllowRegistryAccess ?? false,
            AllowedApplications = Copy(Desktop?.AllowedApplications),
            AllowedFilePaths = Copy(Desktop?.AllowedFilePaths),
            AllowedUrlHosts = Copy(Desktop?.AllowedUrlHosts),
            RegistryReadKeys = Copy(Desktop?.RegistryReadKeys),
            RegistryWriteKeys = Copy(Desktop?.RegistryWriteKeys),
        },
    };

    /// <summary>Removes all exceptions while preserving tightening blocklists.</summary>
    public SandboxAccessSettings WithoutGrants()
    {
        var result = Clone();
        result.Filesystem.ReadOnlyPaths.Clear();
        result.Filesystem.ReadWritePaths.Clear();
        result.Desktop = new();
        return result;
    }

    private static List<string> Copy(IEnumerable<string>? values) =>
        (values ?? Array.Empty<string>())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
