// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Serialization;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemeSemanticColorsDefinition
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSemanticColorDefinition? Info { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSemanticColorDefinition? Warning { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSemanticColorDefinition? Error { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSemanticColorDefinition? Success { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSemanticColorDefinition? Neutral { get; init; }

    internal bool IsEmpty => Info?.IsEmpty != false && Warning?.IsEmpty != false && Error?.IsEmpty != false &&
        Success?.IsEmpty != false && Neutral?.IsEmpty != false;

    public ThemeSemanticColorDefinition? Get(ThemeSemanticRole role) => role switch
    {
        ThemeSemanticRole.Info => Info,
        ThemeSemanticRole.Warning => Warning,
        ThemeSemanticRole.Error => Error,
        ThemeSemanticRole.Success => Success,
        ThemeSemanticRole.Neutral => Neutral,
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };

    internal ThemeSemanticColorsDefinition With(ThemeSemanticRole role, ThemeSemanticColorDefinition? color) => role switch
    {
        ThemeSemanticRole.Info => this with { Info = color },
        ThemeSemanticRole.Warning => this with { Warning = color },
        ThemeSemanticRole.Error => this with { Error = color },
        ThemeSemanticRole.Success => this with { Success = color },
        ThemeSemanticRole.Neutral => this with { Neutral = color },
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };
}
