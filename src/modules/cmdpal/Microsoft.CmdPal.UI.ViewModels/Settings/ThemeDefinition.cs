// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemeDefinition
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeMetadata? Metadata { get; init; }

    public ThemeBasePreset BasePreset { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ClassicControls { get; init; }

    // Editing intent survives matching values. Both variants remain complete for rendering.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableHashSet<string>? UnlinkedProperties { get; init; }

    public ThemeVariantDefinition Light { get; init; } = new();

    public ThemeVariantDefinition Dark { get; init; } = new();

    public ThemeVariantDefinition Variant(bool dark) => dark ? Dark : Light;

    public ThemeSurfaceStyle GetStyle(bool dark, ThemeTarget target)
    {
        var variant = Variant(dark);
        return variant.GetStyle(target) ?? new ThemeSurfaceStyle
        {
            BasePreset = BasePreset,
            ClassicControls = ClassicControls,
            SemanticColors = variant.SemanticColors,
        };
    }
}
