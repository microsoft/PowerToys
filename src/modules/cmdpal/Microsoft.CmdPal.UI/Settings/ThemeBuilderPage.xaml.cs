// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.WinUI.Controls;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Settings;

public sealed partial class ThemeBuilderPage : Page, IDisposable
{
    private static readonly CompositeFormat _linkCountFormat = CompositeFormat.Parse(RS_.GetString("Settings_ThemeBuilder_LinkCount"));

    private readonly IThemeService _themeService;
    private bool _disposed;

    public ThemeBuilderViewModel ViewModel { get; }

    internal bool IsConfirming { get; private set; }

    public ThemeBuilderPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<ThemeBuilderViewModel>();
        _themeService = App.Current.Services.GetRequiredService<IThemeService>();
        InitializeComponent();
        ThemeGroup.IsExpanded = ViewModel.IsCatalogEmpty;

        ViewModel.DraftChanged += ViewModel_DraftChanged;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        _themeService.ThemeChanged += ThemeService_ThemeChanged;
        UpdatePreview();
        UpdateThemeWarning();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ViewModel.DraftChanged -= ViewModel_DraftChanged;
        ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
        _themeService.ThemeChanged -= ThemeService_ThemeChanged;
        PreviewHost.Dispose();
    }

    public void RefreshPreviewWallpaper() => PreviewHost.RefreshWallpaper();

    internal static IReadOnlyList<string> FillBrushNames { get; } = ThemeBrushResources.Fills.Select(BrushName).ToArray();

    internal static IReadOnlyList<string> ForegroundBrushNames { get; } = ThemeBrushResources.Foregrounds.Select(BrushName).ToArray();

    internal static IReadOnlyList<string> BorderBrushNames { get; } = ThemeBrushResources.Strokes
        .Select(BrushName)
        .Prepend(RS_.GetString("Settings_ThemeBuilder_CustomColor"))
        .ToArray();

    private static string BrushName(string key) => RS_.GetString("Settings_ThemeBuilder_Brush_" + key.Replace('.', '_'));

    private void SavedThemePreview_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        ((Image)sender).Source = args.NewValue is ThemeDefinition theme ? ThemeThumbnail.RenderPalette(theme) : null;
    }

    internal static Brush PanelSwatch(ThemeBackgroundDefinition background)
    {
        // A text field can contain a partial hex value while the user is typing.
        if (background.Material == ThemeMaterialPreset.LinearGradient &&
            ThemeDefinitionValidator.TryParseColor(background.BackgroundColor) &&
            background.GradientEndColor is { } end && ThemeDefinitionValidator.TryParseColor(end))
        {
            return ThemeBrushResolver.CreateGradient(background);
        }

        return new SolidColorBrush(ThemeDefinitionValidator.TryParseColor(background.BackgroundColor)
            ? ThemeMaterialResolver.ParseColor(background.BackgroundColor)
            : Microsoft.UI.Colors.Transparent);
    }

    private static Visibility PaletteVisibility(int index) => index == 0 ? Visibility.Visible : Visibility.Collapsed;

    internal static string AppearanceName(int surface) => RS_.GetString(surface == 0
        ? "Settings_ThemeBuilder_WholePalette"
        : "Settings_ThemeBuilder_InspectorAppearance");

    internal static string PanelName(ThemePaletteRegion region) => RS_.GetString(region switch
    {
        ThemePaletteRegion.SearchBar => "Settings_ThemeBuilder_SearchBar",
        ThemePaletteRegion.FilterButton => "Settings_ThemeBuilder_FilterButton",
        ThemePaletteRegion.FilterPopup => "Settings_ThemeBuilder_FilterPopup",
        ThemePaletteRegion.Results => "Settings_ThemeBuilder_Results",
        ThemePaletteRegion.CommandBar => "Settings_ThemeBuilder_CommandBar",
        ThemePaletteRegion.Details => "Settings_ThemeBuilder_DetailsPane",
        _ => "Settings_ThemeBuilder_WholePalette",
    });

    internal static string MaterialName(ThemeBackgroundDefinition background) => RS_.GetString(background.Material switch
    {
        ThemeMaterialPreset.Solid => "Settings_ThemeBuilder_MaterialSolid/Content",
        ThemeMaterialPreset.Acrylic => "Settings_ThemeBuilder_MaterialAcrylic/Content",
        ThemeMaterialPreset.Transparent => "Settings_ThemeBuilder_MaterialTransparent/Content",
        ThemeMaterialPreset.Resource => "Settings_ThemeBuilder_Brush_" + background.BrushResource,
        ThemeMaterialPreset.LinearGradient => "Settings_ThemeBuilder_MaterialGradient/Content",
        _ => "Settings_ThemeBuilder_DefaultMaterial",
    });

    internal static string BackgroundAutomationId(ThemePaletteRegion region, string property) =>
        region == ThemePaletteRegion.WholePalette ? $"CmdPal_ThemeBuilder_{property}" : $"CmdPal_ThemeBuilder_{region}_{property}";

    internal static string LinkHint() => RS_.GetString("Settings_ThemeBuilder_LinkHint");

    internal static string MaskLabel() => RS_.GetString("Settings_ThemeBuilder_DockPath/Header");

    internal static string PanelLinkKey(ThemePaletteRegion region, string property) => $"Palette.{region}.{property}";

    internal static string InsetAutomationId(ThemePaletteRegion region, string property, string side) =>
        BackgroundAutomationId(region, property + side);

    internal static string BorderName(ThemePaletteRegion region) => RS_.GetString(region switch
    {
        ThemePaletteRegion.SearchBar => "Settings_ThemeBuilder_DividerBelow",
        ThemePaletteRegion.CommandBar => "Settings_ThemeBuilder_DividerAbove",
        _ => "Settings_ThemeBuilder_PanelBorder",
    });

    internal static string SpacingName(string property) => RS_.GetString(property == nameof(ThemePanelLayoutViewModel.Margin)
        ? "Settings_ThemeBuilder_AddMargin/Text"
        : "Settings_ThemeBuilder_AddPadding/Text");

    internal static string ResetSpacingName(string property) => RS_.GetString(property == nameof(ThemePanelLayoutViewModel.Margin)
        ? "Settings_ThemeBuilder_ResetMargin"
        : "Settings_ThemeBuilder_ResetPadding");

    internal static Visibility PanelLayoutVisibility(ThemePaletteRegion region) =>
        region == ThemePaletteRegion.WholePalette ? Visibility.Collapsed : Visibility.Visible;

    internal static Visibility ForegroundColorVisibility(int mode) =>
        mode == 1 ? Visibility.Visible : Visibility.Collapsed;

    internal static Visibility ForegroundResourceVisibility(int mode) =>
        mode == 2 ? Visibility.Visible : Visibility.Collapsed;

    internal static Visibility ColorVisibility(int material) =>
        (ThemeMaterialPreset)material is ThemeMaterialPreset.Solid or ThemeMaterialPreset.Acrylic or ThemeMaterialPreset.LinearGradient
            ? Visibility.Visible : Visibility.Collapsed;

    internal static Visibility OpacityVisibility(int material) =>
        (ThemeMaterialPreset)material == ThemeMaterialPreset.Resource ? Visibility.Visible : ColorVisibility(material);

    internal static Visibility ResourceVisibility(int material) =>
        (ThemeMaterialPreset)material == ThemeMaterialPreset.Resource ? Visibility.Visible : Visibility.Collapsed;

    internal static Visibility GradientVisibility(int material) =>
        (ThemeMaterialPreset)material == ThemeMaterialPreset.LinearGradient ? Visibility.Visible : Visibility.Collapsed;

    internal static Visibility BorderColorVisibility(int resourceIndex) =>
        resourceIndex == 0 ? Visibility.Visible : Visibility.Collapsed;

    internal static string BackgroundColorLabel(int material) => RS_.GetString((ThemeMaterialPreset)material == ThemeMaterialPreset.LinearGradient
        ? "Settings_ThemeBuilder_GradientStart"
        : "Settings_ThemeBuilder_BackgroundColor/Header");

    private void ThemeRow_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (args.NewValue is ThemeDefinition theme)
        {
            UpdateThemeUsage(sender, theme);
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(ViewModel.LightSelection) or nameof(ViewModel.DarkSelection)) ||
            ThemeList.ItemsPanelRoot is not { } panel)
        {
            return;
        }

        // Recycled rows pick up their assignments when their data context changes.
        foreach (var child in panel.Children)
        {
            if (child is ListViewItem { Content: ThemeDefinition theme, ContentTemplateRoot: FrameworkElement row })
            {
                UpdateThemeUsage(row, theme);
            }
        }
    }

    private void UpdateThemeUsage(FrameworkElement row, ThemeDefinition theme)
    {
        if (row.FindName("ThemeUsage") is not TextBlock label)
        {
            return;
        }

        var light = AssignedSurfaces(ViewModel.LightSelection, theme.Id);
        var dark = ViewModel.UseSeparateThemes ? AssignedSurfaces(ViewModel.DarkSelection, theme.Id) : light;
        var active = light.Length > 0 || dark.Length > 0;
        var description = theme.Name;
        if (active)
        {
            var inUse = RS_.GetString("Settings_ThemeBuilder_InUse");
            var lightMode = RS_.GetString("Settings_ThemeBuilder_VariantLight/Content");
            var darkMode = RS_.GetString("Settings_ThemeBuilder_VariantDark/Content");
            if (light == dark)
            {
                label.Text = inUse;
                description += Environment.NewLine + light;
            }
            else if (light.Length == 0 || dark.Length == 0)
            {
                var mode = light.Length == 0 ? darkMode : lightMode;
                label.Text = $"{inUse} · {mode}";
                description += Environment.NewLine + $"{mode} · {light}{dark}";
            }
            else
            {
                label.Text = inUse;
                description += $"{Environment.NewLine}{lightMode} · {light}{Environment.NewLine}{darkMode} · {dark}";
            }
        }

        label.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(row, description);
        AutomationProperties.SetName(row, active ? $"{theme.Name}, {label.Text}" : theme.Name);
        AutomationProperties.SetHelpText(row, active ? description : string.Empty);
    }

    private static string AssignedSurfaces(ThemeSelection selection, string id)
    {
        if (!selection.IsMixed)
        {
            return string.Equals(selection.Palette, id, StringComparison.OrdinalIgnoreCase)
                ? RS_.GetString("Settings_ThemeGallery_All/Content")
                : string.Empty;
        }

        var surfaces = new List<string>(3);
        if (string.Equals(selection.Palette, id, StringComparison.OrdinalIgnoreCase))
        {
            surfaces.Add(RS_.GetString("Settings_ThemeGallery_Palette/Content"));
        }

        if (string.Equals(selection.Dock, id, StringComparison.OrdinalIgnoreCase))
        {
            surfaces.Add(RS_.GetString("Settings_ThemeBuilder_SurfaceDock/Content"));
        }

        if (string.Equals(selection.Flyout, id, StringComparison.OrdinalIgnoreCase))
        {
            surfaces.Add(RS_.GetString("Settings_ThemeBuilder_SurfaceFlyout/Content"));
        }

        return string.Join(CultureInfo.CurrentCulture.TextInfo.ListSeparator + " ", surfaces);
    }

    private static string AutoModeLabel(bool dark) =>
        RS_.GetString(dark ? "Settings_ThemeBuilder_AutoDark" : "Settings_ThemeBuilder_AutoLight");

    private static string ThemeTitle(string name) =>
        string.IsNullOrWhiteSpace(name) ? RS_.GetString("Settings_ThemeBuilder_Name/Header") : name;

    private static string ApplyLabel(bool separate, int variant, bool mixed)
    {
        if (mixed)
        {
            return RS_.GetString("Settings_ThemeGallery_ApplyAll");
        }

        return !separate
            ? RS_.GetString("Settings_ThemeBuilder_Apply/Content")
            : RS_.GetString(variant == 1 ? "Settings_ThemeBuilder_ApplyDark" : "Settings_ThemeBuilder_ApplyLight");
    }

    private void Workspace_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Leave room for the native 800 DIP preview alongside the inspector.
        var inline = e.NewSize.Width >= 1500;
        var mode = inline ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
        if (Workspace.DisplayMode != mode)
        {
            Workspace.DisplayMode = mode;
            Workspace.IsPaneOpen = inline;
            ShowThemesButton.Visibility = inline ? Visibility.Collapsed : Visibility.Visible;
            Editor.Margin = inline ? new Thickness(16, 0, 0, 0) : default;
        }
    }

    private void ThemeToolbar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Keep the theme name usable when the preview controls need a second row.
        var wrap = e.NewSize.Width - ThemeToolbar.Padding.Left - ThemeToolbar.Padding.Right < PreviewActions.DesiredSize.Width + 300;
        Grid.SetColumnSpan(ThemeActions, wrap ? 2 : 1);
        Grid.SetRow(PreviewActions, wrap ? 1 : 0);
        Grid.SetColumn(PreviewActions, wrap ? 0 : 1);
        Grid.SetColumnSpan(PreviewActions, wrap ? 2 : 1);
        ThemeToolbar.RowSpacing = wrap ? 8 : 0;
        UpdatePreviewHeight();
    }

    private void Editor_SizeChanged(object sender, SizeChangedEventArgs e) => UpdatePreviewHeight();

    private void UpdatePreviewHeight()
    {
        // The card follows its content, so measure the space available to grow from the editor.
        var border = PreviewCard.BorderThickness;
        PreviewHost.SetAvailableHeight(Editor.ActualHeight - ThemeToolbar.ActualHeight - border.Top - border.Bottom);
    }

    private void ShowThemes_Click(object sender, RoutedEventArgs e) => Workspace.IsPaneOpen = !Workspace.IsPaneOpen;

    private void Workspace_PaneOpened(SplitView sender, object args)
    {
        if (ThemeList.SelectedItem is { } selected)
        {
            ThemeList.ScrollIntoView(selected);
        }
    }

    private void ThemeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeList.SelectedItem is not ThemeDefinition theme)
        {
            return;
        }

        if (theme == ViewModel.SelectedSavedTheme)
        {
            // Restoring a filtered selection can put it far outside the viewport.
            ThemeList.ScrollIntoView(theme);
            return;
        }

        ViewModel.SelectTheme(ViewModel.Themes.IndexOf(theme));
        if (Workspace.DisplayMode == SplitViewDisplayMode.Overlay)
        {
            Workspace.IsPaneOpen = false;
        }
    }

    private void RenameTheme_Click(object sender, RoutedEventArgs e) => FocusThemeName();

    private void NewTheme_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CreateTheme();
        FocusThemeName();
    }

    private void NewWindows98_Click(object sender, RoutedEventArgs e)
    {
        PackageInfoBar.IsOpen = false;
        if (ViewModel.TryCreateWindows98Theme())
        {
            ViewModel.SetSurface(0);
            FocusThemeName();
        }
        else
        {
            ShowPackageMessage("ImportError", InfoBarSeverity.Error);
        }
    }

    private void DuplicateTheme_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.DuplicateTheme();
        FocusThemeName();
    }

    private void FocusThemeName()
    {
        ThemeGroup.IsExpanded = true;
        ThemeGroup.UpdateLayout();
        InspectorScroll.ChangeView(null, 0, null, disableAnimation: true);
        ThemeNameBox.Focus(FocusState.Programmatic);
        ThemeNameBox.SelectAll();
    }

    private async void DeleteTheme_Click(object sender, RoutedEventArgs e)
    {
        if (await ConfirmAsync("Delete"))
        {
            _ = ViewModel.TryDeleteSelected();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.TrySave())
        {
            UpdateThemeWarning();
        }
    }

    private async void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (await ConfirmAsync("Discard"))
        {
            ViewModel.CancelChanges();
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ApplySelectedTheme();
        UpdateThemeWarning();
    }

    private void RefreshWallpaper_Click(object sender, RoutedEventArgs e) => RefreshPreviewWallpaper();

    private void Variant_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is Segmented { SelectedIndex: >= 0 } selector)
        {
            ViewModel.SetPreviewMode(selector.SelectedIndex);
        }
    }

    private void Surface_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is Segmented { SelectedIndex: >= 0 } selector && selector.SelectedIndex != ViewModel.SurfaceIndex)
        {
            ViewModel.SetSurface(selector.SelectedIndex);
            PreviewScroll.ChangeView(null, 0, null, disableAnimation: true);
            InspectorScroll.ChangeView(null, 0, null, disableAnimation: true);
        }
    }

    private void AddProperty_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: FrameworkElement row })
        {
            DispatcherQueue.TryEnqueue(() => row.StartBringIntoView());
        }
    }

    private void Panel_Expanding(Expander sender, ExpanderExpandingEventArgs args)
    {
        UpdatePreviewSurface();
        Group_Expanding(sender, args);
    }

    private void Group_Expanding(Expander sender, ExpanderExpandingEventArgs args)
    {
        if (sender.IsLoaded)
        {
            sender.SizeChanged += RevealGroup;
        }
    }

    private static void RevealGroup(object sender, SizeChangedEventArgs args)
    {
        var group = (Expander)sender;
        group.SizeChanged -= RevealGroup;
        if (group.IsExpanded)
        {
            group.StartBringIntoView();
        }
    }

    private void Panel_Collapsed(Expander sender, ExpanderCollapsedEventArgs args) => UpdatePreviewSurface();

    private void DockRegion_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is Segmented { SelectedIndex: >= 0 } selector && selector.SelectedIndex != ViewModel.DockRegionIndex)
        {
            ViewModel.SetDockRegion(selector.SelectedIndex);
            InspectorScroll.ChangeView(null, 0, null, disableAnimation: true);
        }
    }

    private void ViewModel_DraftChanged(object? sender, EventArgs e) => UpdatePreview();

    private void ThemeService_ThemeChanged(object? sender, ThemeChangedEventArgs e)
    {
        ViewModel.UpdateSystemMode(_themeService.IsSystemDark);
        ViewModel.RefreshActiveTheme();
        UpdateThemeWarning();
        UpdatePreview(refreshResources: true);
    }

    private void UpdatePreviewSurface()
    {
        // Keep the full palette visible while any open group needs it in compact mode.
        var region = _editingFont switch
        {
            ThemeFontElement.Details => ThemePaletteRegion.Details,
            ThemeFontElement.ItemTitle or ThemeFontElement.ItemSubtitle => ThemePaletteRegion.Results,
            ThemeFontElement.CommandBar => ThemePaletteRegion.CommandBar,
            ThemeFontElement.SearchBox => ThemePaletteRegion.SearchBar,
            _ when FilterPopupGroup.IsExpanded => ThemePaletteRegion.FilterPopup,
            _ when DetailsGroup.IsExpanded => ThemePaletteRegion.Details,
            _ when CommandBarGroup.IsExpanded => ThemePaletteRegion.CommandBar,
            _ when ResultsGroup.IsExpanded || SemanticColorsGroup.IsExpanded => ThemePaletteRegion.Results,
            _ when FilterButtonGroup.IsExpanded => ThemePaletteRegion.FilterButton,
            _ when SearchBarGroup.IsExpanded => ThemePaletteRegion.SearchBar,
            _ => ThemePaletteRegion.WholePalette,
        };
        PreviewHost.ShowSurface(ViewModel.SurfaceIndex, region, _editingFont);
    }

    private void UpdatePreview(bool refreshResources = false)
    {
        var count = ViewModel.UnlinkedCount;
        LinkSummary.Text = count == 0 ? string.Empty : string.Format(CultureInfo.CurrentCulture, _linkCountFormat, count);
        LinkSummary.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RefreshTypography();
        RefreshSemanticColors(refreshResources);
        UpdatePreviewSurface();
        var compiled = PreviewHost.SetTheme(ViewModel.Draft, ViewModel.VariantIndex, refreshResources);
        UpdateForegroundWarnings(compiled);
        PreviewErrorInfoBar.IsOpen = !compiled && ViewModel.IsDraftValid;
        PreviewErrorInfoBar.Message = PreviewHost.CompilationError;
    }

    private void UpdateForegroundWarnings(bool compiled)
    {
        var dark = ViewModel.VariantIndex == 1;
        var variant = ViewModel.Draft.Variant(dark);
        var target = ViewModel.SurfaceIndex switch
        {
            1 => ThemeTarget.Dock,
            2 => ThemeTarget.Flyout,
            _ => ThemeTarget.Palette,
        };
        var preset = ViewModel.Draft.GetStyle(dark, target).BasePreset;
        var brushes = new ThemeBrushResolver(preset, dark, isEmbeddedPreview: true);
        Check(ViewModel.SurfaceBackground, ViewModel.IsDockRegionSurface ? variant.Dock : null);
        if (target == ThemeTarget.Palette)
        {
            Check(ViewModel.SearchBarBackground, variant.MainShell);
            Check(ViewModel.ResultsBackground, variant.MainShell);
            Check(ViewModel.CommandBarBackground, variant.MainShell);
            Check(ViewModel.DetailsBackground, variant.ResultsBackground ?? variant.MainShell);
            Check(ViewModel.FilterButtonBackground, variant.SearchBarBackground ?? variant.MainShell);
            Check(ViewModel.FilterPopupBackground, variant.ResultsBackground ?? variant.MainShell);
        }

        void Check(ThemeBackgroundViewModel editor, ThemeBackgroundDefinition? parent) =>
            editor.HasLowContrast = compiled && ThemeMaterialResolver.HasLowContrast(editor.Background, parent, dark, brushes);
    }

    private void UpdateThemeWarning()
    {
        ThemeWarningInfoBar.IsOpen = !string.IsNullOrWhiteSpace(_themeService.ThemeWarning);
        ThemeWarningInfoBar.Message = _themeService.ThemeWarning;
    }

    private async Task<bool> ConfirmAsync(string action)
    {
        if (IsConfirming)
        {
            return false;
        }

        IsConfirming = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = RS_.GetString($"Settings_ThemeBuilder_{action}_Title"),
                Content = string.Format(CultureInfo.CurrentCulture, RS_.GetString($"Settings_ThemeBuilder_{action}_Message"), ViewModel.ThemeName),
                PrimaryButtonText = RS_.GetString($"Settings_ThemeBuilder_{action}_Confirm"),
                CloseButtonText = RS_.GetString("Settings_ThemeBuilder_Close_KeepEditing"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot,
            };

            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        finally
        {
            IsConfirming = false;
        }
    }
}
