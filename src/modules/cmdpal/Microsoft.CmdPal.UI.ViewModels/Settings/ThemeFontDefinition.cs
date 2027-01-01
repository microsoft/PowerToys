// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemeFontDefinition
{
    public const int MaximumFamilyLength = 128;
    public const int MinimumSize = 10;
    public const int MaximumSize = 22;
    public const int MaximumDockSize = 14;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Family { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Size { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Weight { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeElementFontDefinition? SearchBox { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeElementFontDefinition? ItemTitle { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeElementFontDefinition? ItemSubtitle { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeElementFontDefinition? Details { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeElementFontDefinition? CommandBar { get; init; }

    internal bool IsEmpty => Family is null && Size is null && Weight is null &&
        SearchBox?.IsEmpty != false && ItemTitle?.IsEmpty != false && ItemSubtitle?.IsEmpty != false &&
        Details?.IsEmpty != false && CommandBar?.IsEmpty != false;

    public ThemeElementFontDefinition? GetElementFont(ThemeFontElement element) => element switch
    {
        ThemeFontElement.SearchBox => SearchBox,
        ThemeFontElement.ItemTitle => ItemTitle,
        ThemeFontElement.ItemSubtitle => ItemSubtitle,
        ThemeFontElement.Details => Details,
        ThemeFontElement.CommandBar => CommandBar,
        _ => throw new ArgumentOutOfRangeException(nameof(element)),
    };

    internal ThemeFontDefinition WithElementFont(ThemeFontElement element, ThemeElementFontDefinition? font) => element switch
    {
        ThemeFontElement.SearchBox => this with { SearchBox = font },
        ThemeFontElement.ItemTitle => this with { ItemTitle = font },
        ThemeFontElement.ItemSubtitle => this with { ItemSubtitle = font },
        ThemeFontElement.Details => this with { Details = font },
        ThemeFontElement.CommandBar => this with { CommandBar = font },
        _ => throw new ArgumentOutOfRangeException(nameof(element)),
    };
}
