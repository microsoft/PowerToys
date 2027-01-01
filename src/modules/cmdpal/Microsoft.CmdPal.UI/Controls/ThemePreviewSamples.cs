// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.UI.Controls;

internal static class ThemePreviewSamples
{
    public static ThemeSemanticRole? Status(ThemePreviewScenario scenario, ThemeSemanticRole? editingRole = null) => scenario switch
    {
        ThemePreviewScenario.Results => editingRole,
        ThemePreviewScenario.Info => ThemeSemanticRole.Info,
        ThemePreviewScenario.Success => ThemeSemanticRole.Success,
        ThemePreviewScenario.Warning => ThemeSemanticRole.Warning,
        ThemePreviewScenario.Error => ThemeSemanticRole.Error,
        _ => null,
    };

    public static string LabelKey(ThemePreviewScenario scenario) => Status(scenario) is { } role
        ? $"Settings_ThemeBuilder_Semantic{role}"
        : $"Settings_ThemeBuilder_Scenario{scenario}";

    public static ThemeBuilderPalettePreviewItem[] SemanticIcons(Func<string, string> resource)
    {
        // Use the same icon protocols as extensions so the preview follows the draft's overrides.
        return
        [
            Symbol(ThemeSemanticRole.Info, "\uE946", "M12 2a10 10 0 1 0 0 20a10 10 0 0 0 0-20M11 6h2v2h-2zM11 10h2v8h-2z"),
            Symbol(ThemeSemanticRole.Warning, "\uE7BA", "M12 2L1 21h22zM11 9h2v6h-2zM11 17h2v2h-2z"),
            Symbol(ThemeSemanticRole.Error, "\uEA39", "M12 2a10 10 0 1 0 0 20a10 10 0 0 0 0-20M8 6.6L12 10.6 16 6.6 17.4 8 13.4 12 17.4 16 16 17.4 12 13.4 8 17.4 6.6 16 10.6 12 6.6 8z"),
            Symbol(ThemeSemanticRole.Success, "\uE73E", "M12 2a10 10 0 1 0 0 20a10 10 0 0 0 0-20M6 12l1.5-1.5L11 14l5.5-6 1.5 1.5-7 7.5z"),
            Symbol(ThemeSemanticRole.Neutral, "\uE769", "M12 2a10 10 0 1 0 0 20a10 10 0 0 0 0-20M8 8h3v8H8zM13 8h3v8h-3z"),
            new(resource("Settings_ThemeBuilder_SampleInitials"), resource("Settings_ThemeBuilder_SampleBackground"), "\uE77B", icon: Icon("|Initials|AB|info|circle|")),
            new(resource("Settings_ThemeBuilder_SampleSwatch"), resource("Settings_ThemeBuilder_SampleForeground"), "\uE790", icon: Icon("|Swatch|success|square|")),
        ];

        ThemeBuilderPalettePreviewItem Symbol(ThemeSemanticRole role, string glyph, string path)
        {
            var key = $$$"""|ThemedSvg|{{{role}}}|<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24"><path fill="{{AccentColor}}" fill-rule="evenodd" d="{{{path}}}"/></svg>""";
            return new(resource($"Settings_ThemeBuilder_Sample{role}"), resource($"Settings_ThemeBuilder_Semantic{role}"), glyph, icon: Icon(key));
        }

        static IconInfoViewModel Icon(string key)
        {
            var icon = new IconInfoViewModel(new IconInfo(key));
            icon.InitializeProperties();
            return icon;
        }
    }

    public static ThemeBuilderPalettePreviewItem[] LongText(Func<string, string> resource) =>
    [
        new(resource("Settings_ThemeBuilder_LongDocument"), resource("Settings_ThemeBuilder_LongDocumentPath"), "\uE8A5", "Ctrl+O"),
        new(resource("Settings_ThemeBuilder_LongFolder"), resource("Settings_ThemeBuilder_LongFolderPath"), "\uE8B7"),
        new(resource("Settings_ThemeBuilder_LongMeeting"), resource("Settings_ThemeBuilder_LongMeetingDetails"), "\uE787"),
        new(resource("Settings_ThemeBuilder_LongBookmark"), resource("Settings_ThemeBuilder_LongBookmarkUrl"), "\uE718", "Ctrl+B"),
        new(resource("Settings_ThemeBuilder_LongCommand"), resource("Settings_ThemeBuilder_LongCommandDetails"), "\uE756"),
    ];
}
