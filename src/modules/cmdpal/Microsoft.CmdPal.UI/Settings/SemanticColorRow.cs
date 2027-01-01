// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Settings;

internal sealed partial class SemanticColorRow
{
    public ThemeSemanticRole Role { get; }

    public string Name { get; }

    public string Glyph => Role switch
    {
        ThemeSemanticRole.Info => "\uE946",
        ThemeSemanticRole.Warning => "\uE7BA",
        ThemeSemanticRole.Error => "\uEA39",
        ThemeSemanticRole.Success => "\uE73E",
        _ => "\uEA3A",
    };

    public SemanticSwatch Foreground { get; }

    public SemanticSwatch Background { get; }

    public SemanticColorRow(ThemeSemanticRole role)
    {
        Role = role;
        Name = RS_.GetString($"Settings_ThemeBuilder_Semantic{role}");
        Foreground = new(role, Name, false);
        Background = new(role, Name, true);
    }
}
