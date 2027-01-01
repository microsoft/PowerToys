// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Settings;

public sealed partial class ThemeBuilderPage
{
    private static readonly string _useDefaultFont = RS_.GetString("Settings_ThemeBuilder_UseDefaultFont");
    private static readonly string _inheritFont = RS_.GetString("Settings_ThemeBuilder_InheritFont");
    private static readonly (int Weight, string Label)[] _fontWeights =
    [
        (300, RS_.GetString("Settings_ThemeBuilder_FontLight")),
        (400, RS_.GetString("Settings_ThemeBuilder_FontRegular")),
        (500, RS_.GetString("Settings_ThemeBuilder_FontMedium")),
        (600, RS_.GetString("Settings_ThemeBuilder_FontSemibold")),
        (700, RS_.GetString("Settings_ThemeBuilder_FontBold")),
    ];

    private static readonly (ThemeFontElement Element, string Label)[] _fontElements =
    [
        (ThemeFontElement.SearchBox, RS_.GetString("Settings_ThemeBuilder_FontSearchBox")),
        (ThemeFontElement.ItemTitle, RS_.GetString("Settings_ThemeBuilder_FontItemTitle")),
        (ThemeFontElement.ItemSubtitle, RS_.GetString("Settings_ThemeBuilder_FontItemSubtitle")),
        (ThemeFontElement.Details, RS_.GetString("Settings_ThemeBuilder_DetailsPane")),
        (ThemeFontElement.CommandBar, RS_.GetString("Settings_ThemeBuilder_CommandBar")),
    ];

    private (string Id, int Variant, int Surface)? _fontContext;
    private ThemeFontDefinition? _shownFont;
    private ThemeFontElement? _editingFont;
    private string[]? _fontFamilies;
    private bool _refreshingTypography;

    private void TypographyGroup_Expanding(Expander sender, ExpanderExpandingEventArgs args)
    {
        RefreshTypography(expanding: true);
        Group_Expanding(sender, args);
    }

    private void RefreshTypography(bool expanding = false)
    {
        var context = (ViewModel.Draft.Id, ViewModel.VariantIndex, ViewModel.SurfaceIndex);
        var font = ViewModel.CurrentFont;
        if (_fontContext != context)
        {
            _fontContext = context;
            _editingFont = null;
        }
        else if (!expanding && _shownFont == font)
        {
            return;
        }

        _shownFont = font;
        var count = _fontElements.Count(item => ViewModel.GetElementFont(item.Element) is not null);
        var summary = FontSummary(font?.Family ?? RS_.GetString("Settings_ThemeBuilder_DefaultFont"), font?.Size, font?.Weight);
        TypographySummary.Text = count == 0 ? summary : $"{summary} (+{count})";
        if (!expanding && !TypographyGroup.IsExpanded)
        {
            return;
        }

        // An element override inherits as a unit. The three surface defaults can be linked individually.
        var editing = _editingFont is not null;
        FontFamilyRow.LinkKey = editing ? $"Font.{_editingFont}" : "Font.Family";
        FontSizeRow.LinkKey = editing ? string.Empty : "Font.Size";
        FontWeightRow.LinkKey = editing ? string.Empty : "Font.Weight";
        EditingFontElement.Visibility = ElementFontActions.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        SurfaceFontActions.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        if (_editingFont is { } element)
        {
            var value = ViewModel.GetElementFont(element);
            EditingFontElement.Text = _fontElements.First(item => item.Element == element).Label;
            RemoveFontOverride.IsEnabled = value is not null;
            SetFontPickers(value?.Family, value?.Size, value?.Weight, _inheritFont);
        }
        else
        {
            SetFontPickers(font?.Family, font?.Size, font?.Weight, _useDefaultFont);
            RefreshFontOverrides();
        }
    }

    private static string FontSummary(string? family, int? size, int? weight)
    {
        var parts = new List<string>(3);
        if (!string.IsNullOrEmpty(family))
        {
            parts.Add(family);
        }

        if (size is int value)
        {
            parts.Add(value.ToString(CultureInfo.CurrentCulture));
        }

        var index = Array.FindIndex(_fontWeights, item => item.Weight == weight);
        if (index >= 0)
        {
            parts.Add(_fontWeights[index].Label);
        }

        return string.Join(" · ", parts);
    }

    private void RefreshFontOverrides()
    {
        var rows = new List<ThemeFontOverrideRow>();
        FontElementMenu.Items.Clear();
        foreach (var (element, label) in _fontElements)
        {
            if (ViewModel.IsDockSurface && element is not (ThemeFontElement.ItemTitle or ThemeFontElement.ItemSubtitle))
            {
                continue;
            }

            if (ViewModel.GetElementFont(element) is { } value)
            {
                rows.Add(new(element, label, FontSummary(value.Family, value.Size, value.Weight)));
                continue;
            }

            var item = new MenuFlyoutItem { Text = label, Tag = new ThemeFontOverrideRow(element, label, string.Empty) };
            AutomationProperties.SetAutomationId(item, $"CmdPal_ThemeBuilder_AddFont_{element}");
            item.Click += EditFontOverride_Click;
            FontElementMenu.Items.Add(item);
        }

        FontOverrides.ItemsSource = rows;
        MoreFontProperties.Visibility = FontElementMenu.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetFontPickers(string? family, int? size, int? weight, string firstOption)
    {
        // Changing the size range or selection raises SelectionChanged while switching surfaces.
        _refreshingTypography = true;
        try
        {
            var changedScope = _fontFamilies?[0] != firstOption;
            if (_fontFamilies is null || changedScope)
            {
                _fontFamilies = [firstOption, .. ThemeFonts.Families];
                FontFamilyPicker.ItemsSource = _fontFamilies;
                FontWeightPicker.ItemsSource = _fontWeights.Select(item => item.Label).Prepend(firstOption).ToArray();
            }

            var maximum = ViewModel.IsDockSurface ? ThemeFontDefinition.MaximumDockSize : ThemeFontDefinition.MaximumSize;
            var count = maximum - ThemeFontDefinition.MinimumSize + 1;
            if (changedScope || FontSizePicker.Items.Count != count + 1)
            {
                FontSizePicker.ItemsSource = Enumerable.Range(ThemeFontDefinition.MinimumSize, count)
                    .Select(value => value.ToString(CultureInfo.CurrentCulture)).Prepend(firstOption).ToArray();
            }

            var familyIndex = family is null ? 0 : Array.FindIndex(_fontFamilies, 1, name =>
                string.Equals(name, family, StringComparison.OrdinalIgnoreCase));
            FontFamilyPicker.PlaceholderText = familyIndex < 0 ? family : string.Empty;
            ToolTipService.SetToolTip(FontFamilyPicker, family);
            FontFamilyPicker.SelectedIndex = familyIndex;
            MissingFontHint.Visibility = familyIndex < 0 ? Visibility.Visible : Visibility.Collapsed;
            FontSizePicker.SelectedIndex = (size - ThemeFontDefinition.MinimumSize + 1) ?? 0;
            FontWeightPicker.SelectedIndex = Array.FindIndex(_fontWeights, item => item.Weight == weight) + 1;
        }
        finally
        {
            _refreshingTypography = false;
        }
    }

    private void FontPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingTypography || sender is not ComboBox { SelectedIndex: >= 0 } picker)
        {
            return;
        }

        var index = picker.SelectedIndex;
        if (_editingFont is { } element)
        {
            var font = ViewModel.GetElementFont(element) ?? new ThemeElementFontDefinition();
            var updated = picker == FontFamilyPicker
                ? font with { Family = index == 0 ? null : (string)picker.SelectedItem }
                : picker == FontSizePicker
                    ? font with { Size = index == 0 ? null : ThemeFontDefinition.MinimumSize + index - 1 }
                    : font with { Weight = index == 0 ? null : _fontWeights[index - 1].Weight };
            ViewModel.SetElementFont(element, updated);
        }
        else if (picker == FontFamilyPicker)
        {
            ViewModel.FontFamilyName = index == 0 ? null : (string)picker.SelectedItem;
        }
        else if (picker == FontSizePicker)
        {
            ViewModel.FontSize = index == 0 ? null : ThemeFontDefinition.MinimumSize + index - 1;
        }
        else if (picker == FontWeightPicker)
        {
            ViewModel.FontWeight = index == 0 ? null : _fontWeights[index - 1].Weight;
        }
    }

    private void EditFontOverride_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ThemeFontOverrideRow row })
        {
            _editingFont = row.Element;
            RefreshTypography(expanding: true);
            UpdatePreviewSurface();
            DispatcherQueue.TryEnqueue(() => FontFamilyPicker.Focus(FocusState.Programmatic));
        }
    }

    private void TypographyGroup_Collapsed(Expander sender, ExpanderCollapsedEventArgs args)
    {
        _editingFont = null;
        UpdatePreviewSurface();
    }

    private void RemoveFontOverride_Click(object sender, RoutedEventArgs e)
    {
        if (_editingFont is { } element)
        {
            ViewModel.SetElementFont(element, null);
            FontDone_Click(sender, e);
        }
    }

    private void FontDone_Click(object sender, RoutedEventArgs e)
    {
        _editingFont = null;
        RefreshTypography(expanding: true);
        UpdatePreviewSurface();
        FontFamilyPicker.Focus(FocusState.Programmatic);
    }

    private void ResetFont_Click(object sender, RoutedEventArgs e) => ViewModel.ResetFont();
}
