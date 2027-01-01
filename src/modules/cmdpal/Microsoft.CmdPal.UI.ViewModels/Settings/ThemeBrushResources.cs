// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

// Persist the XAML key, never the translated display name or the current color.
public static class ThemeBrushResources
{
    public const string PrimaryLayer = "LayerOnAcrylicPrimaryBackgroundBrush";
    public const string SecondaryLayer = "LayerOnAcrylicSecondaryBackgroundBrush";
    public const string Accent = "AccentFillColorDefaultBrush";
    public const string Raised = "CmdPal.Classic.RaisedBrush";
    public const string Inset = "CmdPal.Classic.InsetBrush";

    public static ImmutableArray<string> Fills { get; } =
    [
        PrimaryLayer,
        SecondaryLayer,
        "LayerFillColorDefaultBrush",
        "CardBackgroundFillColorDefaultBrush",
        "ControlFillColorDefaultBrush",
        "SolidBackgroundFillColorBaseBrush",
        Accent,
    ];

    public static ImmutableArray<string> Foregrounds { get; } =
    [
        "TextFillColorPrimaryBrush",
        "TextFillColorSecondaryBrush",
        "AccentTextFillColorPrimaryBrush",
        "TextOnAccentFillColorPrimaryBrush",
    ];

    public static ImmutableArray<string> Strokes { get; } =
    [
        "DividerStrokeColorDefaultBrush",
        "CardStrokeColorDefaultBrush",
        "ControlStrokeColorDefaultBrush",
        "SurfaceStrokeColorDefaultBrush",
        Accent,
        Raised,
        Inset,
    ];
}
