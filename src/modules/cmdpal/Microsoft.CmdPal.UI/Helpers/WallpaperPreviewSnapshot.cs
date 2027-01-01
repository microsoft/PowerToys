// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Microsoft.CmdPal.UI.Helpers;

internal readonly record struct WallpaperPreviewSnapshot(ImageSource? ImageSource, Color? BackgroundColor)
{
    public bool IsAvailable => ImageSource is not null || BackgroundColor.HasValue;
}
