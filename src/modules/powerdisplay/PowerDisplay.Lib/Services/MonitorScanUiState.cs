// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace PowerDisplay.Common.Services
{
    /// <summary>
    /// Visibility and interaction rules for the PowerDisplay flyout while a monitor
    /// rescan is running. Already-populated lists stay visible and usable; the
    /// full-panel scanning placeholder is reserved for a genuinely empty list.
    /// </summary>
    public static class MonitorScanUiState
    {
        /// <summary>
        /// Returns whether the monitor list should be shown. A running scan must not hide
        /// already-connected monitors.
        /// </summary>
        public static bool HasMonitors(int monitorCount) => monitorCount > 0;

        /// <summary>
        /// Returns whether the empty-state "no monitors" message should be shown.
        /// Suppressed while a scan is still running so it does not flash during startup.
        /// </summary>
        public static bool ShowNoMonitorsMessage(bool isScanning, int monitorCount)
            => !isScanning && monitorCount == 0;

        /// <summary>
        /// Returns whether the full-panel scanning placeholder should be shown.
        /// Only when there is not yet a monitor card to keep on screen.
        /// </summary>
        public static bool ShowScanningPlaceholder(bool isScanning, int monitorCount)
            => isScanning && monitorCount == 0;

        /// <summary>
        /// Returns whether a non-blocking background scanning indicator should be shown
        /// alongside an already-populated monitor list.
        /// </summary>
        public static bool ShowBackgroundScanningIndicator(bool isScanning, int monitorCount)
            => isScanning && monitorCount > 0;

        /// <summary>
        /// Returns whether monitor cards should accept input. Interaction stays enabled
        /// during a background rescan if at least one monitor is already displayed.
        /// </summary>
        public static bool IsInteractionEnabled(bool isLoading, bool isScanning, int monitorCount)
            => !isLoading && (!isScanning || monitorCount > 0);
    }
}
