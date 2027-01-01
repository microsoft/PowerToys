// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

// The selection is a set of references. A null reference explicitly uses the built-in appearance.
public sealed record ThemeSelection(string? Palette, string? Dock, string? Flyout)
{
    [JsonIgnore]
    public bool IsMixed => !Same(Palette, Dock) || !Same(Palette, Flyout);

    [JsonIgnore]
    public bool HasCustomTheme => Palette is not null || Dock is not null || Flyout is not null;

    public static ThemeSelection All(string? id) => new(id, id, id);

    public string? Get(ThemeTarget target) => target switch
    {
        ThemeTarget.Palette => Palette,
        ThemeTarget.Dock => Dock,
        ThemeTarget.Flyout => Flyout,
        ThemeTarget.All when !IsMixed => Palette,
        _ => null,
    };

    public ThemeSelection With(ThemeTarget target, string? id) => target switch
    {
        ThemeTarget.All => All(id),
        ThemeTarget.Palette => this with { Palette = id },
        ThemeTarget.Dock => this with { Dock = id },
        ThemeTarget.Flyout => this with { Flyout = id },
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };

    public ThemeSelection Without(string id) => new(
        Same(Palette, id) ? null : Palette,
        Same(Dock, id) ? null : Dock,
        Same(Flyout, id) ? null : Flyout);

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
