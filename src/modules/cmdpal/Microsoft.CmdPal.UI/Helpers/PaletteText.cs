// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Microsoft.CmdPal.UI.Helpers;

// Keep WinUI control resources inside the panel. The editor and other windows
// share the application dictionaries with the palette.
internal sealed class PaletteText(Color color, bool useDefaultTags)
{
    private static readonly Lazy<DependencyProperty> _scopeProperty = new(() =>
        DependencyProperty.RegisterAttached("PaletteTextScope", typeof(object), typeof(PaletteText), new PropertyMetadata(null)));

    private readonly Color _color = color;
    private readonly bool _useDefaultTags = useDefaultTags;
    private readonly ResourceDictionary _brushes = new();

    // Install all brushes before RequestedTheme causes WinUI to walk the tree.
    internal static void Apply(
        ThemePaletteTextColors colors,
        ThemeSemanticColorsDefinition? semanticColors,
        FrameworkElement topBar,
        FrameworkElement content,
        FrameworkElement commandBar,
        FrameworkElement details)
    {
        ApplyPanel(topBar, colors.TopBar, ThemePaletteRegion.SearchBar);
        ApplyPanel(content, colors.Content, ThemePaletteRegion.Results, semanticColors?.Neutral is null);
        ApplyPanel(commandBar, colors.CommandBar, ThemePaletteRegion.CommandBar);
        ApplyPanel(details, colors.Details, ThemePaletteRegion.Details, semanticColors?.Neutral is null);
    }

    internal static bool ApplyPanel(FrameworkElement scope, Color color, ThemePaletteRegion region, bool useDefaultTags = false)
    {
        var property = _scopeProperty.Value;
        var previous = scope.GetValue(property) as PaletteText;
        if (previous is not null)
        {
            if (previous._color == color && previous._useDefaultTags == useDefaultTags)
            {
                return false;
            }

            scope.Resources.MergedDictionaries.Remove(previous._brushes);
            scope.ClearValue(property);
        }

        if (color.A == 0)
        {
            return previous is not null;
        }

        var current = new PaletteText(color, useDefaultTags);
        current.AddBrushes(region);
        scope.Resources.MergedDictionaries.Add(current._brushes);
        scope.SetValue(property, current);
        return true;
    }

    private void AddBrushes(ThemePaletteRegion region)
    {
        var color = _color;
        var primary = new SolidColorBrush(color);
        var secondary = new SolidColorBrush(WithOpacity(color, 224));
        _brushes["TextFillColorPrimaryBrush"] = primary;
        _brushes["TextFillColorSecondaryBrush"] = secondary;
        _brushes["TextFillColorTertiaryBrush"] = new SolidColorBrush(WithOpacity(color, 184));
        _brushes["DefaultTextForegroundThemeBrush"] = primary;
        _brushes["SubtleButtonForeground"] = primary;
        _brushes["SubtleButtonForegroundPointerOver"] = primary;
        _brushes["SubtleButtonForegroundPressed"] = secondary;
        var darkText = !ColorContrast.PreferBlack(color.R, color.G, color.B);
        if (region == ThemePaletteRegion.FilterButton || (darkText && region is ThemePaletteRegion.SearchBar or ThemePaletteRegion.CommandBar))
        {
            // Native dark-mode button fills are translucent on a pale panel.
            _brushes["ButtonForeground"] = primary;
            _brushes["ButtonForegroundPointerOver"] = primary;
            _brushes["ButtonForegroundPressed"] = secondary;
            _brushes["DropDownButtonForegroundSecondary"] = secondary;
            _brushes["DropDownButtonForegroundSecondaryPointerOver"] = region == ThemePaletteRegion.FilterButton ? primary : secondary;
            _brushes["DropDownButtonForegroundSecondaryPressed"] = secondary;
            if (region == ThemePaletteRegion.FilterButton)
            {
                _brushes["ButtonBorderBrushPointerOver"] = new SolidColorBrush(Color.FromArgb(136, color.R, color.G, color.B));
                _brushes["ButtonBorderBrushPressed"] = secondary;
                return;
            }
        }

        if (region is ThemePaletteRegion.SearchBar or ThemePaletteRegion.FilterPopup or ThemePaletteRegion.WholePalette)
        {
            _brushes["TextControlForeground"] = primary;
            _brushes["TextControlForegroundPointerOver"] = primary;
            _brushes["TextControlForegroundFocused"] = primary;
            _brushes["TextControlPlaceholderForeground"] = secondary;
            _brushes["TextControlPlaceholderForegroundPointerOver"] = secondary;
            _brushes["TextControlPlaceholderForegroundFocused"] = secondary;
            if (region == ThemePaletteRegion.SearchBar)
            {
                return;
            }
        }

        if (region == ThemePaletteRegion.FilterPopup)
        {
            // An explicit popup fill also replaces the separate Classic search field.
            _brushes["CmdPal.MainShell.FilterSearchBrush"] = new SolidColorBrush();
            _brushes["TextControlButtonForeground"] = primary;
            _brushes["TextControlButtonForegroundPointerOver"] = primary;
            _brushes["TextControlButtonForegroundPressed"] = secondary;
            _brushes["MenuFlyoutSeparatorBackground"] = new SolidColorBrush(Color.FromArgb(48, color.R, color.G, color.B));
            var hover = new SolidColorBrush(Color.FromArgb(24, color.R, color.G, color.B));
            var selected = new SolidColorBrush(Color.FromArgb(40, color.R, color.G, color.B));
            _brushes["ListViewItemBackgroundPointerOver"] = hover;
            _brushes["ListViewItemBackgroundPressed"] = selected;
            _brushes["ListViewItemBackgroundSelected"] = hover;
            _brushes["ListViewItemBackgroundSelectedPointerOver"] = selected;
            _brushes["ListViewItemBackgroundSelectedPressed"] = selected;
        }

        var shade = darkText ? byte.MaxValue : (byte)0;
        if (region == ThemePaletteRegion.CommandBar)
        {
            // Shortcut labels use the panel foreground on a small, translucent keycap.
            _brushes["ControlFillColorSecondaryBrush"] = new SolidColorBrush(Color.FromArgb(84, shade, shade, shade));
            return;
        }

        if (_useDefaultTags)
        {
            _brushes["TagForeground"] = secondary;
            _brushes["TagBackground"] = new SolidColorBrush(Color.FromArgb(64, shade, shade, shade));
        }

        _brushes["ListViewItemForeground"] = primary;
        _brushes["ListViewItemForegroundPointerOver"] = primary;
        _brushes["ListViewItemForegroundSelected"] = primary;
        _brushes["GridViewItemForeground"] = primary;
        _brushes["GridViewItemForegroundPointerOver"] = primary;
        _brushes["GridViewItemForegroundSelected"] = primary;
    }

    private static Color WithOpacity(Color color, byte opacity) =>
        Color.FromArgb((byte)(((color.A * opacity) + 127) / 255), color.R, color.G, color.B);
}
