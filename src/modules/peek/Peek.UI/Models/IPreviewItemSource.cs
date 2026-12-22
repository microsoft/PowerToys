// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Threading;
using System.Threading.Tasks;

using Peek.Common.Models;

namespace Peek.UI.Models;

public interface IPreviewItemSource
{
    int Count { get; }

    Task<IFileSystemItem?> GetItemAtAsync(int index, CancellationToken cancellationToken);

    bool MatchesShellItemAt(int index, IShellItem other);
}
