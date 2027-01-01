// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemeDockItemDefinition
{
    public bool Enabled { get; init; }

    public string BackgroundColor { get; init; } = "#00000000";

    public string PointerOverColor { get; init; } = "#10FFFFFF";

    public string PressedColor { get; init; } = "#20FFFFFF";

    public string BorderColor { get; init; } = "#00FFFFFF";

    public int BorderThickness { get; init; }

    public ThemeShapePreset Shape { get; init; } = ThemeShapePreset.Standard;

    public int HorizontalPadding { get; init; } = 4;

    public int IconLabelSpacing { get; init; } = 8;
}
