// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using ManagedCommon;
using PowerDisplay.Models;
using static PowerDisplay.Common.Drivers.PInvoke;

namespace PowerDisplay.Common.Drivers.DDC
{
    /// <summary>
    /// Manages physical monitor handles - reuse, cleanup, and validation
    /// </summary>
    public partial class PhysicalMonitorHandleManager : IDisposable
    {
        // Mapping: monitorId -> physical handle (thread-safe)
        private readonly ConcurrentDictionary<string, IntPtr> _monitorIdToHandleMap = new(MonitorIdComparer.Instance);
        private readonly object _handleLock = new();
        private bool _disposed;

        /// <summary>
        /// Update the handle mapping with new handles.
        /// </summary>
        /// <param name="newHandleMap">The newly discovered monitor-to-handle map.</param>
        /// <param name="beforeDestroyHandles">
        /// Optional callback invoked with handles that are about to be destroyed, allowing the
        /// caller to tombstone, cancel, and drain any in-flight operations before
        /// <c>DestroyPhysicalMonitor</c> invalidates them.
        /// </param>
        /// <param name="afterDestroyHandles">
        /// Optional callback invoked after <c>DestroyPhysicalMonitor</c> has finished for the
        /// removed handles, allowing the caller to clean up tombstones.
        /// </param>
        public void UpdateHandleMap(
            Dictionary<string, IntPtr> newHandleMap,
            Action<IReadOnlyList<IntPtr>>? beforeDestroyHandles = null,
            Action<IReadOnlyList<IntPtr>>? afterDestroyHandles = null)
        {
            List<IntPtr> handlesToDestroy;

            // Lock to ensure atomic map replacement; release before draining/destroying so
            // handle-drain callbacks cannot deadlock on _handleLock.
            lock (_handleLock)
            {
                handlesToDestroy = CollectUnusedHandles(newHandleMap);

                // Update the device key map
                _monitorIdToHandleMap.Clear();
                foreach (var kvp in newHandleMap)
                {
                    _monitorIdToHandleMap[kvp.Key] = kvp.Value;
                }
            }

            if (handlesToDestroy.Count > 0)
            {
                beforeDestroyHandles?.Invoke(handlesToDestroy);
                try
                {
                    DestroyHandles(handlesToDestroy);
                }
                finally
                {
                    afterDestroyHandles?.Invoke(handlesToDestroy);
                }
            }
        }

        /// <summary>
        /// Collect handles that are no longer in use.
        /// Called within lock context. Optimized to O(n) using HashSet lookup.
        /// </summary>
        private List<IntPtr> CollectUnusedHandles(Dictionary<string, IntPtr> newHandles)
        {
            if (_monitorIdToHandleMap.IsEmpty)
            {
                return new List<IntPtr>();
            }

            // Build HashSet of handles that will be reused (O(m))
            var reusedHandles = new HashSet<IntPtr>(newHandles.Values);

            // Find handles to destroy: in old map but not reused (O(n) with O(1) lookup)
            return _monitorIdToHandleMap.Values
                .Where(h => h != IntPtr.Zero && !reusedHandles.Contains(h))
                .ToList();
        }

        private static void DestroyHandles(List<IntPtr> handlesToDestroy)
        {
            foreach (var handle in handlesToDestroy)
            {
                try
                {
                    DestroyPhysicalMonitor(handle);
                }
                catch (Exception ex)
                {
                    Logger.LogTrace($"Failed to destroy physical monitor handle 0x{handle:X}: {ex.Message}");
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            // Release all physical monitor handles - get snapshot to avoid holding lock during cleanup
            var handles = _monitorIdToHandleMap.Values.ToList();
            foreach (var handle in handles)
            {
                if (handle != IntPtr.Zero)
                {
                    try
                    {
                        DestroyPhysicalMonitor(handle);
                    }
                    catch (Exception ex)
                    {
                        Logger.LogTrace($"Failed to destroy physical monitor handle 0x{handle:X} during dispose: {ex.Message}");
                    }
                }
            }

            _monitorIdToHandleMap.Clear();
            _disposed = true;
            GC.SuppressFinalize(this);
        }
    }
}
