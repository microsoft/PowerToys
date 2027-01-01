// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace PowerDisplay.Common.Services;

/// <summary>
/// Summary of topology and numbering changes observed during a lightweight display-mode refresh.
/// </summary>
public readonly record struct DisplayModeRefreshResult
{
    /// <summary>
    /// Gets a value indicating whether any monitor's GDI display source changed.
    /// </summary>
    public bool DisplaySourcesChanged { get; init; }

    /// <summary>
    /// Gets a value indicating whether one or more previously discovered monitors were removed
    /// because they were absent from a complete active-path topology snapshot.
    /// </summary>
    public bool RemovedAnyMonitors { get; init; }

    /// <summary>
    /// Gets a value indicating whether any discovered monitor's live <c>MonitorNumber</c> changed
    /// (including hidden monitors) or a monitor was removed.
    /// </summary>
    public bool MonitorNumbersChanged { get; init; }

    /// <summary>
    /// Gets a value indicating whether a complete topology snapshot reported an active display
    /// target that was not present in the previous complete snapshot.
    /// </summary>
    public bool HasNewActiveDisplays { get; init; }
}
