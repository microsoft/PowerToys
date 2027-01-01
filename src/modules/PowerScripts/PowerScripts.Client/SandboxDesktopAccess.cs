// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace PowerScripts.Client;

/// <summary>Windows-only desktop exceptions and scopes for approved terminal host actions.</summary>
public sealed class SandboxDesktopAccess
{
    /// <summary>Gets or sets a value indicating whether other jobs' windows and atoms are accessible.</summary>
    public bool AllowWindowInteraction { get; set; }

    /// <summary>Gets or sets a value indicating whether synthetic input is permitted.</summary>
    public bool AllowInputSimulation { get; set; }

    /// <summary>Gets or sets a value indicating whether approved host notifications are permitted.</summary>
    public bool AllowNotifications { get; set; }

    /// <summary>Gets or sets a value indicating whether approved host dialogs are permitted.</summary>
    public bool AllowDialogs { get; set; }

    /// <summary>Gets or sets a value indicating whether scoped host application launching is permitted.</summary>
    public bool AllowApplicationLaunch { get; set; }

    /// <summary>Gets or sets a value indicating whether scoped host registry access is permitted.</summary>
    public bool AllowRegistryAccess { get; set; }

    /// <summary>Gets or sets explicit executable paths approved for host launching.</summary>
    public List<string> AllowedApplications { get; set; } = new();

    /// <summary>Gets or sets file scopes approved for opening with an approved host application.</summary>
    public List<string> AllowedFilePaths { get; set; } = new();

    /// <summary>Gets or sets exact URL hosts approved for opening with an approved host application.</summary>
    public List<string> AllowedUrlHosts { get; set; } = new();

    /// <summary>Gets or sets HKCU application subkeys approved for host reading.</summary>
    public List<string> RegistryReadKeys { get; set; } = new();

    /// <summary>Gets or sets HKCU application subkeys approved for host writing.</summary>
    public List<string> RegistryWriteKeys { get; set; } = new();

    /// <summary>Gets a value indicating whether any desktop exception or host-action scope is configured.</summary>
    [JsonIgnore]
    public bool HasGrants =>
        AllowWindowInteraction || AllowInputSimulation || AllowNotifications || AllowDialogs ||
        AllowApplicationLaunch || AllowRegistryAccess ||
        AllowedApplications.Count > 0 || AllowedFilePaths.Count > 0 || AllowedUrlHosts.Count > 0 ||
        RegistryReadKeys.Count > 0 || RegistryWriteKeys.Count > 0;
}
