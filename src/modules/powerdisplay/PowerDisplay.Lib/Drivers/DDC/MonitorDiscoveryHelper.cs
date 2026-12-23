// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using ManagedCommon;
using PowerDisplay.Common.Models;
using static PowerDisplay.Common.Drivers.NativeConstants;
using static PowerDisplay.Common.Drivers.PInvoke;
using PHYSICAL_MONITOR = PowerDisplay.Common.Drivers.PhysicalMonitor;

namespace PowerDisplay.Common.Drivers.DDC
{
    /// <summary>
    /// Helper class for discovering and creating monitor objects
    /// </summary>
    public class MonitorDiscoveryHelper
    {
        /// <summary>
        /// Get physical monitors for a logical monitor, preserving original array slot indices
        /// even when some slots contain NULL handles. Preserving slot positions prevents index
        /// shifts when matching physical handles to targets on duplicated display sources.
        /// </summary>
        /// <param name="hMonitor">Handle to the logical monitor</param>
        /// <param name="hasNullHandles">Output: true if any slot contained a NULL handle</param>
        /// <returns>
        /// Raw array returned by <c>GetPhysicalMonitorsFromHMONITOR</c> when at least one valid
        /// (non-NULL) handle is present, or null if the API call failed or all handles were NULL.
        /// </returns>
        internal PHYSICAL_MONITOR[]? GetRawPhysicalMonitors(IntPtr hMonitor, out bool hasNullHandles)
        {
            hasNullHandles = false;

            try
            {
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint numMonitors))
                {
                    Logger.LogWarning($"GetRawPhysicalMonitors: GetNumberOfPhysicalMonitorsFromHMONITOR failed for 0x{hMonitor:X}");
                    return null;
                }

                if (numMonitors == 0)
                {
                    Logger.LogWarning($"GetRawPhysicalMonitors: numMonitors is 0");
                    return null;
                }

                var physicalMonitors = new PHYSICAL_MONITOR[numMonitors];
                bool apiResult;
                unsafe
                {
                    fixed (PHYSICAL_MONITOR* ptr = physicalMonitors)
                    {
                        apiResult = GetPhysicalMonitorsFromHMONITOR(hMonitor, numMonitors, ptr);
                    }
                }

                if (!apiResult)
                {
                    Logger.LogWarning($"GetRawPhysicalMonitors: GetPhysicalMonitorsFromHMONITOR failed");
                    return null;
                }

                var validCount = 0;
                for (int i = 0; i < numMonitors; i++)
                {
                    if (physicalMonitors[i].HPhysicalMonitor == IntPtr.Zero)
                    {
                        Logger.LogWarning($"GetRawPhysicalMonitors: Monitor [{i}] has NULL handle");
                        hasNullHandles = true;
                    }
                    else
                    {
                        validCount++;
                    }
                }

                return validCount > 0 ? physicalMonitors : null;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Logger.LogError($"GetRawPhysicalMonitors: Exception: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Get physical monitors for a logical monitor.
        /// Filters out any monitors with NULL handles (Windows API bug workaround).
        /// </summary>
        /// <param name="hMonitor">Handle to the logical monitor</param>
        /// <param name="hasNullHandles">Output: true if any NULL handles were filtered out</param>
        /// <returns>Array of valid physical monitors, or null if API call failed</returns>
        internal PHYSICAL_MONITOR[]? GetPhysicalMonitors(IntPtr hMonitor, out bool hasNullHandles)
        {
            var rawMonitors = GetRawPhysicalMonitors(hMonitor, out hasNullHandles);
            if (rawMonitors == null)
            {
                return null;
            }

            if (!hasNullHandles)
            {
                return rawMonitors;
            }

            var validMonitors = new List<PHYSICAL_MONITOR>(rawMonitors.Length);
            for (int i = 0; i < rawMonitors.Length; i++)
            {
                if (rawMonitors[i].HPhysicalMonitor != IntPtr.Zero)
                {
                    validMonitors.Add(rawMonitors[i]);
                }
            }

            return validMonitors.Count > 0 ? validMonitors.ToArray() : null;
        }

        /// <summary>
        /// Create Monitor object from physical monitor and display info.
        /// Uses MonitorDisplayInfo directly from QueryDisplayConfig for stable identification.
        /// Note: Brightness is not initialized here - MonitorManager handles brightness initialization
        /// after discovery to avoid slow I2C operations during the discovery phase.
        /// </summary>
        /// <param name="physicalMonitor">Physical monitor structure with handle and description</param>
        /// <param name="monitorInfo">Display info from QueryDisplayConfig (DevicePath, FriendlyName, MonitorNumber)</param>
        /// <param name="monitorId">Canonical DevicePath-based monitor ID derived by the discovery controller</param>
        internal Monitor? CreateMonitorFromPhysical(
            PHYSICAL_MONITOR physicalMonitor,
            MonitorDisplayInfo monitorInfo,
            string monitorId)
        {
            try
            {
                // Get friendly name directly from MonitorDisplayInfo
                string name = physicalMonitor.GetDescription() ?? string.Empty;

                // Use FriendlyName from QueryDisplayConfig if available and not generic
                if (!string.IsNullOrEmpty(monitorInfo.FriendlyName) &&
                    !monitorInfo.FriendlyName.Contains("Generic"))
                {
                    name = monitorInfo.FriendlyName;
                }

                // Use the stable DevicePath-based Id derived once by the discovery controller.
                // DiscoverFromHandleAsync already rejects an empty Id before it issues any I2C
                // traffic, so this is a contract check on an internal helper rather than a path
                // discovery can reach — persisting settings under a key that will not survive the
                // next reboot is worth two guards.
                if (string.IsNullOrEmpty(monitorId))
                {
                    Logger.LogWarning(
                        $"DDC: Skipping monitor #{monitorInfo.MonitorNumber} (name='{name}') — DevicePath unavailable, cannot generate stable Id");
                    return null;
                }

                // If still no good name, use default value
                if (string.IsNullOrEmpty(name) || name.Contains("Generic") || name.Contains("PnP"))
                {
                    name = "External Display";
                }

                var monitor = new Monitor
                {
                    Id = monitorId,
                    Name = name.Trim(),
                    CurrentBrightness = 50, // Initial placeholder; overwritten if the VCP read succeeds
                    Handle = physicalMonitor.HPhysicalMonitor,
                    Capabilities = MonitorCapabilities.DdcCi,
                    CommunicationMethod = "DDC/CI",
                    MonitorNumber = monitorInfo.MonitorNumber,
                    GdiDeviceName = monitorInfo.GdiDeviceName ?? string.Empty,
                    Orientation = DmdoDefault, // Orientation will be set separately if needed
                };

                // Note: Feature detection (brightness, contrast, color temp, volume) is now done
                // in MonitorManager after capabilities string is retrieved and parsed.
                // This ensures we rely on capabilities data rather than trial-and-error probing.
                return monitor;
            }
            catch (Exception ex)
            {
                Logger.LogError($"DDC: CreateMonitorFromPhysical exception: {ex.Message}");
                return null;
            }
        }
    }
}
