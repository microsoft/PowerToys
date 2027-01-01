// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.Helpers;

internal sealed class WallpaperPreviewCache
{
    private readonly Func<WallpaperPreviewSnapshot> _loader;
    private WallpaperPreviewSnapshot? _snapshot;

    public WallpaperPreviewCache(Func<WallpaperPreviewSnapshot> loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
    }

    public WallpaperPreviewSnapshot Get()
    {
        return _snapshot ??= _loader();
    }

    public WallpaperPreviewSnapshot Refresh()
    {
        var refreshed = _loader();
        if (_snapshot is null || refreshed.IsAvailable)
        {
            _snapshot = refreshed;
        }

        return _snapshot.Value;
    }
}
