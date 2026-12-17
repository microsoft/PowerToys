// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace WordCount.Core
{
    public interface ISelectionPlatform
    {
        uint ClipboardVersion { get; }

        bool ClipboardBelongsToSelection { get; }

        Task PrepareCopyAsync(CancellationToken cancellationToken);

        IDisposable CaptureClipboard();

        string? ReadText();

        void CopySelection();

        void RestoreClipboard(IDisposable snapshot);

        Task DelayAsync(CancellationToken cancellationToken);
    }
}
