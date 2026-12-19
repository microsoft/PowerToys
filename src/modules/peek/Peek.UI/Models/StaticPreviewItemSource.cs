// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Peek.Common.Models;
using Peek.UI.Extensions;

namespace Peek.UI.Models;

public sealed class StaticPreviewItemSource(IReadOnlyList<IFileSystemItem> items) : IPreviewItemSource
{
    private readonly IReadOnlyList<IFileSystemItem> _items = items;

    public int Count => _items.Count;

    public Task<IFileSystemItem?> GetItemAtAsync(int index, CancellationToken cancellationToken)
    {
        if (index < 0 || index >= _items.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IFileSystemItem?>(_items[index]);
    }

    public bool MatchesShellItemAt(int index, IShellItem other)
    {
        if (index < 0 || index >= _items.Count)
        {
            return false;
        }

        string selectedPath = other.GetPath();
        return !string.IsNullOrEmpty(selectedPath) &&
               string.Equals(_items[index].Path, selectedPath, StringComparison.OrdinalIgnoreCase);
    }
}
