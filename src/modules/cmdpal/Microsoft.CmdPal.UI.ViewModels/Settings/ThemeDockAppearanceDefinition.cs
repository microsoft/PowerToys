// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemeDockAppearanceDefinition : ThemeDockGeometryDefinition
{
    public const int MaximumEdgeStripThickness = 6;

    public bool Enabled { get; init; }

    public bool AnimateChanges { get; init; } = true;

    public ThemeDockLayoutPreset Layout { get; init; } = ThemeDockLayoutPreset.Islands;

    public int EdgeStripThickness { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ShowDisplayEdgeBorder { get; init; }

    public ThemeDockDensityPreset Density { get; init; } = ThemeDockDensityPreset.Standard;

    public int IslandSpacing { get; init; } = 8;

    public ThemeSurfaceDefinition StartIsland { get; init; } = new();

    public ThemeSurfaceDefinition CenterIsland { get; init; } = new();

    public ThemeSurfaceDefinition EndIsland { get; init; } = new();

    public ThemeDockItemDefinition Items { get; init; } = new();

    public ThemeDockGeometryDefinition GetIslandGeometry(ThemeSurfaceDefinition island)
    {
        if (island.IslandGeometry is { IsInherited: false } geometry)
        {
            return geometry;
        }

        return new ThemeDockGeometryDefinition
        {
            Contour = Layout == ThemeDockLayoutPreset.Pills ? ThemeDockContourPreset.Capsule : Contour,
            Slant = Slant,
            SlantAngle = SlantAngle,
            EdgeCorners = EdgeCorners,
            OpenCorners = OpenCorners,
            CustomPath = CustomPath,
        };
    }
}
