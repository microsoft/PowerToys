// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public record ThemeDockGeometryDefinition
{
    public const int MaximumSlantAngle = 30;

    public ThemeDockContourPreset Contour { get; init; } = ThemeDockContourPreset.Inherit;

    public ThemeDockSlantPreset Slant { get; init; }

    public int SlantAngle { get; init; } = 16;

    public ThemeDockCornerPreset EdgeCorners { get; init; } = ThemeDockCornerPreset.Square;

    public ThemeDockCornerPreset OpenCorners { get; init; } = ThemeDockCornerPreset.Rounded;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomPath { get; init; }

    internal bool IsInherited => Contour == ThemeDockContourPreset.Inherit && string.IsNullOrWhiteSpace(CustomPath);
}
