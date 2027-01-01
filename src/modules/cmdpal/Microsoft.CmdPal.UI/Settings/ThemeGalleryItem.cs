// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.CmdPal.UI.Settings;

internal sealed class ThemeGalleryItem(ThemeDefinition theme, bool dark, ThemeTarget target)
{
    public string? Id => string.IsNullOrEmpty(theme.Id) ? null : theme.Id;

    public string Title => string.IsNullOrWhiteSpace(theme.Metadata?.Author) ? theme.Name : $"{theme.Name} · {theme.Metadata.Author}";

    public string? Label => Id is null ? theme.Name : null;

    // The virtualizing GridView requests artwork only when it realizes a tile.
    public ImageSource? Preview => Id is null ? null : ThemeThumbnail.Render(theme, dark, target);

    public override string ToString() => Title;
}
