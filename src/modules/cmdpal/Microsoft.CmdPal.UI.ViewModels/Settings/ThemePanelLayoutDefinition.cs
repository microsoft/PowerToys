// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemePanelLayoutDefinition
{
    public const int MaximumSpacing = 32;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemePanelBorderDefinition? Border { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeEdgeDefinition? Margin { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeEdgeDefinition? Padding { get; init; }
}
