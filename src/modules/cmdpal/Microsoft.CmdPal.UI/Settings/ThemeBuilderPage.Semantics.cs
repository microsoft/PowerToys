// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.CmdPal.UI.Settings;

public sealed partial class ThemeBuilderPage
{
    private SemanticColorRow[]? _semanticRows;
    private SemanticSwatch? _editingSwatch;
    private (string Id, int Variant, int Surface, int Preset, ThemeSemanticColorsDefinition? Colors)? _semanticContext;

    private void SemanticColorsGroup_Expanding(Expander sender, ExpanderExpandingEventArgs args)
    {
        if (_semanticRows is null)
        {
            _semanticRows = Enum.GetValues<ThemeSemanticRole>().Select(role => new SemanticColorRow(role)).ToArray();
            SemanticRows.ItemsSource = _semanticRows;
        }

        RefreshSemanticColors();
        PreviewHost.ShowStatusPreview(ThemeSemanticRole.Info);
        Panel_Expanding(sender, args);
    }

    private void SemanticColorsGroup_Collapsed(Expander sender, ExpanderCollapsedEventArgs args)
    {
        PreviewHost.ShowStatusPreview(null);
        UpdatePreviewSurface();
    }

    private void RefreshSemanticColors(bool refreshResources = false)
    {
        var context = (ViewModel.Draft.Id, Variant: ViewModel.VariantIndex, Surface: ViewModel.SurfaceIndex, Preset: ViewModel.BasePresetIndex, Colors: ViewModel.SemanticColors);
        if (_semanticRows is null || (!refreshResources && _semanticContext == context))
        {
            return;
        }

        if (_semanticContext?.Id != context.Id || _semanticContext?.Variant != context.Variant || _semanticContext?.Surface != context.Surface)
        {
            _editingSwatch = null;
            SemanticFlyout.Hide();
        }

        _semanticContext = context;
        var defaults = new ThemeBrushResolver((ThemeBasePreset)context.Preset, context.Variant == 1, isEmbeddedPreview: true);
        var mode = context.Variant == 1 ? ElementTheme.Dark : ElementTheme.Light;
        foreach (var row in _semanticRows)
        {
            var pair = context.Colors?.Get(row.Role);
            row.Foreground.Refresh(pair?.Foreground, defaults, mode);
            row.Background.Refresh(pair?.Background, defaults, mode);
        }
    }

    private void SemanticSwatch_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Content: SemanticSwatch swatch } button)
        {
            _editingSwatch = null;
            SemanticPickerHeading.Text = swatch.Name;
            SemanticPicker.Color = swatch.Brush.Color;
            SemanticReset.IsEnabled = swatch.IsCustom;
            PreviewHost.ShowStatusPreview(swatch.Role);
            _editingSwatch = swatch;
            SemanticFlyout.ShowAt(button);
        }
    }

    private void SemanticPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_editingSwatch is { } swatch && swatch.Brush.Color != args.NewColor)
        {
            var color = args.NewColor;
            SetSemanticChannel(swatch, $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}");
            SemanticReset.IsEnabled = true;
        }
    }

    private void SetSemanticChannel(SemanticSwatch swatch, string? value)
    {
        var pair = ViewModel.SemanticColors?.Get(swatch.Role) ?? new ThemeSemanticColorDefinition();
        ViewModel.SetSemanticColor(swatch.Role, swatch.IsBackground ? pair with { Background = value } : pair with { Foreground = value });
    }

    private void SemanticReset_Click(object sender, RoutedEventArgs args)
    {
        if (_editingSwatch is { } swatch)
        {
            _editingSwatch = null;
            SetSemanticChannel(swatch, null);
        }

        SemanticFlyout.Hide();
    }

    private void SemanticDone_Click(object sender, RoutedEventArgs args) => SemanticFlyout.Hide();

    private void SemanticFlyout_Closed(object? sender, object args) => _editingSwatch = null;
}
