// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

// A saved mix can have different shared defaults on each surface, even within one color mode.
public sealed record ThemeSurfaceStyle
{
    public ThemeBasePreset BasePreset { get; init; }

    public bool ClassicControls { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSemanticColorsDefinition? SemanticColors { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BuiltIn { get; init; }
}
