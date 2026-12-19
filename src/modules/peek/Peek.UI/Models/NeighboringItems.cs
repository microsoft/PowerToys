// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using ManagedCommon;
using Peek.Common.Helpers;
using Peek.Common.Models;
using Peek.UI.Extensions;

namespace Peek.UI.Models
{
    public partial class NeighboringItems : IPreviewItemSource
    {
        private const int MaxCachedTempItems = 3;

        public int Count { get; }

        private IFileSystemItem?[] ItemCache { get; }

        private List<int> RecentTempItemIndexes { get; } = [];

        private IShellItemArray ShellItemArray { get; }

        public NeighboringItems(IShellItemArray shellItemArray)
        {
            ShellItemArray = shellItemArray;
            Count = ShellItemArray.GetCount();
            ItemCache = new IFileSystemItem?[Count];
        }

        public async Task<IFileSystemItem?> GetItemAtAsync(int index, CancellationToken cancellationToken)
        {
            if (index < 0 || index >= Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            IFileSystemItem? cached = ItemCache[index];
            if (cached != null && (!cached.IsTemporary || File.Exists(cached.Path)))
            {
                if (cached.IsTemporary)
                {
                    TouchTempItemIndex(index);
                }

                return cached;
            }

            IShellItem? shellItem = ShellItemArray.GetItemAt(index);
            if (shellItem == null)
            {
                Logger.LogError($"ShellItemArray.GetItemAt({index}) returned null.");
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();

            IFileSystemItem? resolvedItem = await shellItem.ToIFileSystemItemAsync(cancellationToken);
            if (resolvedItem != null)
            {
                if (ItemCache[index] is { IsTemporary: true } previous &&
                    !string.Equals(previous.Path, resolvedItem.Path, StringComparison.OrdinalIgnoreCase))
                {
                    ShellItemStreamHelper.TryDeleteTempItemDirectory(previous.Path);
                }

                ItemCache[index] = resolvedItem;
                if (resolvedItem.IsTemporary)
                {
                    TouchTempItemIndex(index);
                    EvictOldTempItems();
                }
            }

            return resolvedItem;
        }

        private void TouchTempItemIndex(int index)
        {
            RecentTempItemIndexes.Remove(index);
            RecentTempItemIndexes.Add(index);
        }

        private void EvictOldTempItems()
        {
            while (RecentTempItemIndexes.Count > MaxCachedTempItems)
            {
                int oldestIndex = RecentTempItemIndexes[0];
                RecentTempItemIndexes.RemoveAt(0);

                if (ItemCache[oldestIndex] is { IsTemporary: true } evicted)
                {
                    ItemCache[oldestIndex] = null;
                    ShellItemStreamHelper.TryDeleteTempItemDirectory(evicted.Path);
                }
            }
        }

        public bool MatchesShellItemAt(int index, IShellItem other)
        {
            if (index < 0 || index >= Count)
            {
                return false;
            }

            return ShellItemArray.GetItemAt(index).IsSameShellItem(other);
        }
    }
}
