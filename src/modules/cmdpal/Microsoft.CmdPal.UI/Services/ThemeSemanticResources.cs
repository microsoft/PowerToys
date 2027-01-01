// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.CmdPal.UI.Services;

// Scope overrides to a rendered surface. An unsaved preview can share the same
// color mode with the live palette and the surrounding settings window.
internal sealed class ThemeSemanticResources
{
    // Keep the scope on the XAML element itself. Its managed wrapper can be
    // recreated while a hidden window and its native resource dictionary survive.
    private static readonly Lazy<DependencyProperty> _scopeProperty = new(() =>
        DependencyProperty.RegisterAttached("SemanticScope", typeof(object), typeof(ThemeSemanticResources), new PropertyMetadata(null)));

    private readonly ThemeSemanticColorsDefinition _colors;
    private readonly ResourceDictionary _brushes = new();

    private ThemeSemanticResources(ThemeSemanticColorsDefinition colors)
    {
        _colors = colors;
        foreach (var role in Enum.GetValues<ThemeSemanticRole>())
        {
            if (colors.Get(role) is not { } pair)
            {
                continue;
            }

            var fill = FillName(role);
            var severity = role == ThemeSemanticRole.Info ? "Informational" : role.ToString();
            if (pair.Foreground is { } foreground)
            {
                var brush = new SolidColorBrush(ThemeMaterialResolver.ParseColor(foreground));
                _brushes[$"{fill}Brush"] = brush;
                _brushes[role == ThemeSemanticRole.Neutral ? "TagForeground" : $"InfoBar{severity}SeverityIconBackground"] = brush;
            }

            if (pair.Background is { } background)
            {
                var brush = new SolidColorBrush(ThemeMaterialResolver.ParseColor(background));
                _brushes[$"{fill}BackgroundBrush"] = brush;
                _brushes[role == ThemeSemanticRole.Neutral ? "TagBackground" : $"InfoBar{severity}SeverityBackgroundBrush"] = brush;
            }
        }
    }

    internal static string FillName(ThemeSemanticRole role) => role switch
    {
        ThemeSemanticRole.Info => "SystemFillColorAttention",
        ThemeSemanticRole.Warning => "SystemFillColorCaution",
        ThemeSemanticRole.Error => "SystemFillColorCritical",
        ThemeSemanticRole.Success => "SystemFillColorSuccess",
        ThemeSemanticRole.Neutral => "SystemFillColorNeutral",
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };

    internal static bool Apply(FrameworkElement scope, ThemeSemanticColorsDefinition? colors, bool refresh = false)
    {
        var previous = scope.GetValue(_scopeProperty.Value) as ThemeSemanticResources;
        if (previous?._colors == colors && (!refresh || colors is null))
        {
            return false;
        }

        var dictionaries = scope.Resources.MergedDictionaries;
        if (previous is not null)
        {
            dictionaries.Remove(previous._brushes);
            scope.ClearValue(_scopeProperty.Value);
        }

        if (colors is not null)
        {
            var current = new ThemeSemanticResources(colors);
            dictionaries.Add(current._brushes);
            scope.SetValue(_scopeProperty.Value, current);
        }

        return true;
    }

    // Only consumers that cannot use ThemeResource directly need to look up a scope.
    internal static ThemeSemanticColorsDefinition? Find(FrameworkElement element)
    {
        var property = _scopeProperty.Value;
        for (DependencyObject? node = element; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node.GetValue(property) is ThemeSemanticResources scope)
            {
                return scope._colors;
            }
        }

        // Popup content is not a visual descendant of its placement target.
        return (element.XamlRoot?.Content?.GetValue(property) as ThemeSemanticResources)?._colors;
    }
}
