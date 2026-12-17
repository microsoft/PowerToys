// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace WordCount.Core
{
    public sealed class SelectionCounter
    {
        private readonly ISelectionPlatform platform;

        public SelectionCounter(ISelectionPlatform platform)
        {
            ArgumentNullException.ThrowIfNull(platform);
            this.platform = platform;
        }

        public async Task<int> CountAsync(CancellationToken cancellationToken)
        {
            await platform.PrepareCopyAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var originalVersion = platform.ClipboardVersion;
            using var snapshot = platform.CaptureClipboard();
            if (platform.ClipboardVersion != originalVersion)
            {
                throw new SelectionException(SelectionFailure.ClipboardChanged);
            }

            uint? copiedVersion = null;
            int count;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                platform.CopySelection();
                count = await ReadSelectionAsync();
            }
            catch
            {
                RestoreClipboard();
                throw;
            }

            RestoreClipboard();
            return count;

            async Task<int> ReadSelectionAsync()
            {
                for (var attempt = 0; attempt < 80; attempt++)
                {
                    var version = platform.ClipboardVersion;
                    if (version != originalVersion)
                    {
                        if (!platform.ClipboardBelongsToSelection)
                        {
                            throw new SelectionException(SelectionFailure.ClipboardChanged);
                        }

                        copiedVersion = version;
                        var text = platform.ReadText();
                        if (platform.ClipboardVersion != version)
                        {
                            throw new SelectionException(SelectionFailure.ClipboardChanged);
                        }

                        if (string.IsNullOrWhiteSpace(text))
                        {
                            throw new SelectionException(SelectionFailure.NoText);
                        }

                        return WordCounter.Count(text);
                    }

                    // Finish the clipboard transaction even when the module is shutting down.
                    await platform.DelayAsync(CancellationToken.None);
                }

                throw new SelectionException(SelectionFailure.CopyTimedOut);
            }

            void RestoreClipboard()
            {
                // Never overwrite a newer copy made by the user or another application.
                if (copiedVersion is uint version && platform.ClipboardVersion == version)
                {
                    try
                    {
                        platform.RestoreClipboard(snapshot);
                    }
                    catch (Exception exception)
                    {
                        throw new SelectionException(SelectionFailure.RestoreFailed, exception);
                    }
                }
            }
        }
    }
}
