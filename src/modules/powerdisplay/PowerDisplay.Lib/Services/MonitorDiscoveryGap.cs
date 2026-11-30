// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using PowerDisplay.Common.Drivers;
using PowerDisplay.Common.Models;
using PowerDisplay.Models;
using Monitor = PowerDisplay.Common.Models.Monitor;

namespace PowerDisplay.Common.Services
{
    /// <summary>
    /// Identifies active QueryDisplayConfig displays that discovery failed to materialize
    /// (typically because DDC/CI capabilities were not yet available).
    /// </summary>
    public static class MonitorDiscoveryGap
    {
        /// <summary>
        /// Returns canonical monitor IDs present in <paramref name="inventory"/> but missing from
        /// <paramref name="discovered"/>. Blacklisted displays are omitted from the result.
        /// </summary>
        /// <param name="inventory">Active displays from QueryDisplayConfig / DisplayConfigInventory.</param>
        /// <param name="discovered">Monitors returned by the latest discovery pass.</param>
        /// <param name="isBlocked">Optional predicate that is true for blacklisted monitor IDs or device paths.</param>
        /// <returns>Unresolved IDs, in inventory order, without duplicates.</returns>
        public static IReadOnlyList<string> FindUnresolvedIds(
            IEnumerable<MonitorDisplayInfo> inventory,
            IEnumerable<Monitor> discovered,
            Func<string, bool>? isBlocked = null)
        {
            ArgumentNullException.ThrowIfNull(inventory);
            ArgumentNullException.ThrowIfNull(discovered);

            var discoveredIds = new HashSet<string>(MonitorIdComparer.Instance);
            foreach (var monitor in discovered)
            {
                if (!string.IsNullOrEmpty(monitor.Id))
                {
                    discoveredIds.Add(monitor.Id);
                }
            }

            var unresolved = new List<string>();
            var seen = new HashSet<string>(MonitorIdComparer.Instance);
            foreach (var display in inventory)
            {
                var id = MonitorIdentity.FromDevicePath(display.DevicePath);
                if (string.IsNullOrEmpty(id) || !seen.Add(id))
                {
                    continue;
                }

                if (isBlocked is not null && (isBlocked(id) || isBlocked(display.DevicePath)))
                {
                    continue;
                }

                if (!discoveredIds.Contains(id))
                {
                    unresolved.Add(id);
                }
            }

            return unresolved;
        }
    }
}
