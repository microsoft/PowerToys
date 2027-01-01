// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace PowerDisplay.Common.Drivers
{
    /// <summary>
    /// Monitor display information structure produced by QueryDisplayConfig.
    /// Used by MonitorManager during discovery and by both controllers. Immutable value
    /// type — populated once by <see cref="DisplayConfigInventory"/> and read-only thereafter.
    /// </summary>
    public readonly record struct MonitorDisplayInfo
    {
        /// <summary>
        /// Gets the monitor device path (e.g., "\\?\DISPLAY#DELA1D8#...").
        /// This is unique per target and used as the primary key.
        /// </summary>
        public string DevicePath { get; init; }

        /// <summary>
        /// Gets the GDI device name (e.g., "\\.\DISPLAY1").
        /// This is used to match with GetMonitorInfo results from HMONITOR.
        /// In mirror mode, multiple targets may share the same GDI name.
        /// </summary>
        public string GdiDeviceName { get; init; }

        /// <summary>
        /// Gets the friendly display name from EDID.
        /// </summary>
        public string FriendlyName { get; init; }

        /// <summary>
        /// Gets the 1-based monitor number derived from the active <c>QueryDisplayConfig</c>
        /// path priority order (<c>paths[0] = 1</c>, <c>paths[1] = 2</c>, etc.).
        /// Note: Windows does not expose a documented public API for the exact numbers shown
        /// by Windows Settings → System → Display → "Identify", so this index may differ from
        /// Windows Settings numbering on some multi-monitor topologies.
        /// </summary>
        public int MonitorNumber { get; init; }

        /// <summary>
        /// Gets the path's target refresh rate in Hz (DISPLAYCONFIG_PATH_TARGET_INFO.refreshRate),
        /// or 0 if unspecified. This is the desktop (virtual) rate, the same kind of value
        /// EnumDisplaySettings lists, not the physical signal rate of the target mode.
        /// </summary>
        public double RefreshRate { get; init; }
    }
}
