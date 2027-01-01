// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace PowerScripts.Client;

/// <summary>Additional host paths; required script and runtime protections are never stored here.</summary>
public sealed class SandboxFilesystemAccess
{
    /// <summary>Gets or sets additional readable paths.</summary>
    public List<string> ReadOnlyPaths { get; set; } = new();

    /// <summary>Gets or sets additional writable paths.</summary>
    public List<string> ReadWritePaths { get; set; } = new();

    /// <summary>Gets or sets paths that must be inaccessible.</summary>
    public List<string> BlockedPaths { get; set; } = new();

    /// <summary>Gets or sets paths that must remain read-only.</summary>
    public List<string> WriteBlockedPaths { get; set; } = new();
}
