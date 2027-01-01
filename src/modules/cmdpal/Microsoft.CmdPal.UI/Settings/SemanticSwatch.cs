// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Settings;

internal sealed partial class SemanticSwatch(ThemeSemanticRole role, string name, bool background) : ObservableObject
{
    private string _label = string.Empty;
    private ElementTheme _mode;

    public ThemeSemanticRole Role { get; } = role;

    public bool IsBackground { get; } = background;

    public string Id { get; } = $"CmdPal_ThemeBuilder_Semantic{role}{(background ? "Background" : "Foreground")}";

    public string Name { get; } = name + " · " + RS_.GetString(background ? "Settings_ThemeBuilder_SemanticBackground/Text" : "Settings_ThemeBuilder_SemanticForeground/Text");

    public SolidColorBrush Brush { get; } = new();

    public bool IsCustom { get; private set; }

    public ElementTheme Mode
    {
        get => _mode;
        private set => SetProperty(ref _mode, value);
    }

    public string Label
    {
        get => _label;
        private set => SetProperty(ref _label, value);
    }

    public void Refresh(string? value, ThemeBrushResolver defaults, ElementTheme mode)
    {
        Mode = mode;
        IsCustom = value is not null;
        Brush.Color = value is not null && ThemeDefinitionValidator.TryParseColor(value)
            ? ThemeMaterialResolver.ParseColor(value)
            : defaults.SemanticDefault(Role, IsBackground);
        Label = value ?? RS_.GetString("Settings_ThemeBuilder_SemanticDefault");
    }
}
