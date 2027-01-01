// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemeSurfaceDefinition : ThemeBackgroundDefinition
{
    public string BorderColor { get; init; } = "#FF3A3A3A";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BorderResource { get; init; }

    public int BorderThickness { get; init; } = 1;

    public ThemeEdgeDefinition? Edges { get; init; }

    public ThemeShapePreset Shape { get; init; } = ThemeShapePreset.Standard;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeDockGeometryDefinition? IslandGeometry { get; init; }
}
