// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using PowerDisplay.Models;

namespace PowerDisplay.Common.Services
{
    /// <summary>
    /// In-place reconciliation of a displayed monitor list against a newly discovered
    /// (or otherwise desired) sequence. Existing items that are still present are
    /// updated and optionally moved; new items are inserted at their desired index;
    /// only items absent from the incoming sequence are removed.
    /// </summary>
    public static class MonitorListReconciler
    {
        /// <summary>
        /// Reconciles <paramref name="existing"/> toward <paramref name="incoming"/>, preserving
        /// identity of items that share an ID so UI bindings are not torn down.
        /// </summary>
        /// <param name="existing">The live list (typically an <see cref="ObservableCollection{T}"/>).</param>
        /// <param name="incoming">Desired items, already in display order.</param>
        /// <param name="getExistingId">Returns the canonical ID of an existing item.</param>
        /// <param name="getIncomingId">Returns the canonical ID of an incoming item.</param>
        /// <param name="create">Creates an existing-list item from an incoming value.</param>
        /// <param name="update">Optional in-place update of a surviving item.</param>
        /// <param name="onRemove">Optional disposal hook invoked before an item is removed.</param>
        /// <param name="comparer">Optional ID comparer; defaults to <see cref="MonitorIdComparer"/>.</param>
        public static void Reconcile<TItem, TIncoming>(
            IList<TItem> existing,
            IReadOnlyList<TIncoming> incoming,
            Func<TItem, string> getExistingId,
            Func<TIncoming, string> getIncomingId,
            Func<TIncoming, TItem> create,
            Action<TItem, TIncoming>? update = null,
            Action<TItem>? onRemove = null,
            IEqualityComparer<string>? comparer = null)
        {
            ArgumentNullException.ThrowIfNull(existing);
            ArgumentNullException.ThrowIfNull(incoming);
            ArgumentNullException.ThrowIfNull(getExistingId);
            ArgumentNullException.ThrowIfNull(getIncomingId);
            ArgumentNullException.ThrowIfNull(create);

            comparer ??= MonitorIdComparer.Instance;

            var incomingIds = new HashSet<string>(comparer);
            foreach (var item in incoming)
            {
                var id = getIncomingId(item);
                if (!string.IsNullOrEmpty(id))
                {
                    incomingIds.Add(id);
                }
            }

            for (var i = existing.Count - 1; i >= 0; i--)
            {
                var id = getExistingId(existing[i]);
                if (string.IsNullOrEmpty(id) || !incomingIds.Contains(id))
                {
                    onRemove?.Invoke(existing[i]);
                    existing.RemoveAt(i);
                }
            }

            var existingById = new Dictionary<string, TItem>(comparer);
            foreach (var item in existing)
            {
                var id = getExistingId(item);
                if (!string.IsNullOrEmpty(id))
                {
                    existingById[id] = item;
                }
            }

            for (var index = 0; index < incoming.Count; index++)
            {
                var next = incoming[index];
                var id = getIncomingId(next);

                if (index < existing.Count && comparer.Equals(getExistingId(existing[index]), id))
                {
                    update?.Invoke(existing[index], next);
                    continue;
                }

                if (!string.IsNullOrEmpty(id) && existingById.TryGetValue(id, out var found))
                {
                    var oldIndex = IndexOfReference(existing, found, id, getExistingId, comparer);
                    if (oldIndex >= 0 && oldIndex != index)
                    {
                        MoveItem(existing, oldIndex, index);
                    }

                    update?.Invoke(existing[index], next);
                    continue;
                }

                var created = create(next);
                existing.Insert(index, created);
                if (!string.IsNullOrEmpty(id))
                {
                    existingById[id] = created;
                }
            }
        }

        private static int IndexOfReference<TItem>(
            IList<TItem> existing,
            TItem found,
            string id,
            Func<TItem, string> getExistingId,
            IEqualityComparer<string> comparer)
        {
            for (var i = 0; i < existing.Count; i++)
            {
                if (ReferenceEquals(existing[i], found) || comparer.Equals(getExistingId(existing[i]), id))
                {
                    return i;
                }
            }

            return -1;
        }

        private static void MoveItem<TItem>(IList<TItem> existing, int oldIndex, int newIndex)
        {
            if (existing is ObservableCollection<TItem> observable)
            {
                observable.Move(oldIndex, newIndex);
                return;
            }

            var item = existing[oldIndex];
            existing.RemoveAt(oldIndex);
            existing.Insert(newIndex, item);
        }
    }
}
