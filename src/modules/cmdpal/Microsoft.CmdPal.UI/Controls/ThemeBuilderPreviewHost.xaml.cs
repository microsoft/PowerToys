// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Text;
using Microsoft.CmdPal.Common;
using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Controls;

public sealed partial class ThemeBuilderPreviewHost : UserControl, IDisposable
{
    private const int WallpaperPreviewDecodePixelWidth = 1024;
    private const double MainPalettePreviewWidth = 800;
    private const double MainPalettePreviewHeight = 520;
    private const double CompactPalettePreviewHeight = 220;
    private const double HorizontalDockOverviewHeight = 180;
    private const double VerticalDockOverviewHeight = 420;

    private static readonly ThemePreviewScenario[] _scenarios = Enum.GetValues<ThemePreviewScenario>();

    private static readonly CompositeFormat _mainLayoutFormat =
        CompositeFormat.Parse(RS_.GetString("Settings_ThemeBuilder_PreviewPaletteStateFormat"));

    private static readonly CompositeFormat _dockLayoutFormat =
        CompositeFormat.Parse(RS_.GetString("Settings_ThemeBuilder_PreviewDockStateFormat"));

    private static readonly CompositeFormat _dockSourceFormat =
        CompositeFormat.Parse(RS_.GetString("Settings_ThemeBuilder_PreviewDockSourceFormat"));

    private static readonly CompositeFormat _dockMultipleRuntimeFormat =
        CompositeFormat.Parse(RS_.GetString("Settings_ThemeBuilder_PreviewDockMultipleRuntimeFormat"));

    private readonly GlobalLogPageContext _previewContext = new();
    private readonly ThemeResourceCompiler _compiler;
    private readonly UISettings _uiSettings = new();
    private readonly IThemeProvider _normalProvider;
    private readonly IThemeProvider _colorfulProvider;
    private readonly ISettingsService _settingsService;
    private readonly DockWindowManager _dockWindowManager;
    private readonly TopLevelCommandManager _topLevelCommandManager;
    private readonly WallpaperPreviewCache _wallpaperCache;
    private readonly ThemeFonts _paletteFonts = new();
    private readonly ThemeFonts _dockFonts = new(dock: true);
    private readonly ThemeFonts _flyoutFonts = new();
    private ThemeDefinition? _theme;
    private DockPreviewSnapshot? _dockPreviewSnapshot;
    private int _surfaceIndex;
    private ThemePaletteRegion _paletteRegion;
    private ThemeFontElement? _editingFont;
    private ThemePreviewScenario _scenario;
    private ThemeSemanticRole? _editingRole;
    private int _commandIndex;
    private int _variantIndex;
    private double _availableHeight = double.PositiveInfinity;
    private bool _disposed;

    public ObservableCollection<ThemeBuilderPalettePreviewItem> PalettePreviewItems { get; } = [];

    public ObservableCollection<ThemeBuilderPalettePreviewItem> QuickAccessPreviewItems { get; } = [];

    public ThemeBuilderPreviewHost()
    {
        _compiler = App.Current.Services.GetRequiredService<ThemeResourceCompiler>();
        _normalProvider = new NormalThemeProvider(_uiSettings);
        _colorfulProvider = new ColorfulThemeProvider(_uiSettings);
        _settingsService = App.Current.Services.GetRequiredService<ISettingsService>();
        _dockWindowManager = App.Current.Services.GetRequiredService<DockWindowManager>();
        _topLevelCommandManager = App.Current.Services.GetRequiredService<TopLevelCommandManager>();
        var wallpaperHelper = new WallpaperHelper();
        _wallpaperCache = new(() => wallpaperHelper.GetPreviewSnapshot(WallpaperPreviewDecodePixelWidth));
        UpdatePalettePreviewItems();
        InitializeComponent();

        // A local filter model exercises the live search and selection behavior without a command page.
        var filters = new FiltersViewModel(new(new PreviewFilters()), new(_previewContext));
        filters.InitializeProperties();
        MainFilterPreview.ViewModel = filters;
        ScenarioPicker.ItemsSource = _scenarios.Select(scenario => RS_.GetString(ThemePreviewSamples.LabelKey(scenario))).ToArray();
        ScenarioPicker.SelectedIndex = 0;
        _settingsService.SettingsChanged += SettingsService_SettingsChanged;
        _topLevelCommandManager.TopLevelCommands.CollectionChanged += TopLevelCommands_CollectionChanged;
        ApplyWallpaper(_wallpaperCache.Get());
    }

    private sealed partial class PreviewFilters : Filters
    {
        public override IFilterItem[] GetFilters() =>
        [
            new Filter { Id = "all", Name = RS_.GetString("Settings_ThemeBuilder_PreviewFilter/Text"), Icon = new IconInfo("\uE71C") },
            new Filter { Id = "extensions", Name = RS_.GetString("Settings_PageTitles_ExtensionsPage"), Icon = new IconInfo("\uEA86") },
            new Filter { Id = "settings", Name = RS_.GetString("SettingsWindow_SearchCategorySettings"), Icon = new IconInfo("\uE713") },
        ];
    }

    public string? CompilationError { get; private set; }

    public void RefreshWallpaper()
    {
        if (_disposed)
        {
            return;
        }

        ApplyWallpaper(_wallpaperCache.Refresh());
    }

    public bool SetTheme(ThemeDefinition theme, int variantIndex, bool refreshResources = false)
    {
        variantIndex = Math.Clamp(variantIndex, 0, 1);
        var themeChanged = refreshResources || _theme != theme;
        if (!themeChanged && _variantIndex == variantIndex)
        {
            CompilationError = null;
            return true;
        }

        var dark = variantIndex == 1;
        var palette = theme.GetStyle(dark, ThemeTarget.Palette);
        var dock = theme.GetStyle(dark, ThemeTarget.Dock);
        var flyout = theme.GetStyle(dark, ThemeTarget.Flyout);
        var baseChanged = _theme?.GetStyle(_variantIndex == 1, ThemeTarget.Palette).BasePreset != palette.BasePreset;
        if (themeChanged || baseChanged)
        {
            if (!_compiler.TryCompilePreview(theme, out var resources, out var errorMessage))
            {
                CompilationError = errorMessage;
                return false;
            }

            var dictionaries = PreviewSamples.Resources.MergedDictionaries;
            if (baseChanged)
            {
                dictionaries.Clear();
                dictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri(palette.BasePreset == ThemeBasePreset.Colorful
                        ? "ms-appx:///Styles/Theme.Colorful.xaml"
                        : "ms-appx:///Styles/Theme.Normal.xaml"),
                });
                dictionaries.Add(resources!);
            }
            else
            {
                dictionaries[1] = resources!;
            }
        }

        var variant = variantIndex == 0 ? theme.Light : theme.Dark;
        ClassicControlResources.SetEnabled(MainPalettePreview, palette.ClassicControls);
        ClassicControlResources.SetEnabled(DockSurfacePreview, dock.ClassicControls);
        ClassicControlResources.SetEnabled(FlyoutSurfacePreview, flyout.ClassicControls);
        _paletteFonts.Apply(MainPalettePreview, variant.PaletteFont, palette.ClassicControls);
        _dockFonts.Apply(DockSurfacePreview, variant.DockFont, dock.ClassicControls);
        _flyoutFonts.Apply(FlyoutSurfacePreview, variant.FlyoutFont, flyout.ClassicControls);
        ThemeSemanticResources.Apply(MainPalettePreview, palette.SemanticColors);
        var brushes = new ThemeBrushResolver(palette.BasePreset, dark, isEmbeddedPreview: true);
        var filters = palette.BuiltIn ? default : ThemeMaterialResolver.ResolveFilters(variant, dark, brushes);
        MainFilterPreview.ApplyTheme(filters.Button, filters.Popup);
        PaletteText.Apply(
            ThemeMaterialResolver.GetPaletteTextColors(variant, palette, dark, brushes),
            palette.SemanticColors,
            MainTopBarPreview,
            MainResultsPreview,
            MainCommandBarPreview,
            MainDetailsPreview);
        ThemeSemanticResources.Apply(DockSurfacePreview, dock.SemanticColors);
        ThemeSemanticResources.Apply(FlyoutSurfacePreview, flyout.SemanticColors);
        DockContentPreview.ApplyForeground(
            dock.BuiltIn ? null : variant.Dock,
            variant.DockAppearance,
            new ThemeBrushResolver(dock.BasePreset, dark, isEmbeddedPreview: true));
        var flyoutForeground = flyout.BuiltIn
            ? default
            : ThemeMaterialResolver.ResolveForeground(variant.DockFlyout, new ThemeBrushResolver(flyout.BasePreset, dark, isEmbeddedPreview: true));
        PaletteText.ApplyPanel(FlyoutSurfacePreview, flyoutForeground, ThemePaletteRegion.WholePalette, flyout.SemanticColors?.Neutral is null);

        var requestedTheme = variantIndex == 0 ? ElementTheme.Light : ElementTheme.Dark;
        if (PreviewSamples.RequestedTheme == requestedTheme)
        {
            // Refresh theme references after replacing the draft dictionary for the same variant.
            PreviewSamples.RequestedTheme = requestedTheme == ElementTheme.Light ? ElementTheme.Dark : ElementTheme.Light;
        }

        PreviewSamples.RequestedTheme = requestedTheme;

        _theme = theme;
        _variantIndex = variantIndex;
        CompilationError = null;
        UpdatePreviewState();
        return true;
    }

    internal void ShowStatusPreview(ThemeSemanticRole? role)
    {
        _editingRole = role;
        UpdateStatusPreview();
    }

    private void UpdateStatusPreview()
    {
        var role = ThemePreviewSamples.Status(_scenario, _editingRole);
        if (role is null or ThemeSemanticRole.Neutral)
        {
            StatusPreviewBacking.Visibility = Visibility.Collapsed;
            return;
        }

        SemanticStatusPreview.Severity = role switch
        {
            ThemeSemanticRole.Warning => Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning,
            ThemeSemanticRole.Error => Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error,
            ThemeSemanticRole.Success => Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success,
            _ => Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational,
        };
        SemanticStatusPreview.Message = RS_.GetString($"Settings_ThemeBuilder_StatusSample{role}");
        StatusPreviewBacking.Visibility = Visibility.Visible;
    }

    public void ShowSurface(int index, ThemePaletteRegion paletteRegion, ThemeFontElement? editingFont = null)
    {
        index = Math.Clamp(index, 0, 2);
        if (_surfaceIndex == index && _paletteRegion == paletteRegion && _editingFont == editingFont)
        {
            return;
        }

        _editingFont = editingFont;
        _surfaceIndex = index;
        _paletteRegion = paletteRegion;
        UpdateSampleSubtitle();
        if (index == 0 && paletteRegion == ThemePaletteRegion.Details)
        {
            ShowDetailsPreview.IsChecked = true;
        }

        PaletteSection.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        DockSection.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        FlyoutSection.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        FlyoutDetailsPreview.Visibility = index == 2 && editingFont == ThemeFontElement.Details ? Visibility.Visible : Visibility.Collapsed;
        UpdatePreviewState();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _settingsService.SettingsChanged -= SettingsService_SettingsChanged;
        _topLevelCommandManager.TopLevelCommands.CollectionChanged -= TopLevelCommands_CollectionChanged;
        MainFilterPreview.ViewModel?.SafeCleanup();
        MainFilterPreview.ViewModel = null;
        MainPalettePreview.ClearBackdrop();
    }

    private void SettingsService_SettingsChanged(ISettingsService sender, SettingsModel args)
    {
        if (_disposed)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(UpdatePreviewState);
    }

    private void TopLevelCommands_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(UpdatePalettePreviewItems);
    }

    private static object? SelectedPreviewItem(Visibility gridVisibility, object? gridItem, object? listItem) =>
        gridVisibility == Visibility.Visible ? gridItem : listItem;

    private void ScenarioPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = ScenarioPicker.SelectedIndex;
        if (index < 0 || _disposed || _scenario == _scenarios[index])
        {
            return;
        }

        _scenario = _scenarios[index];
        var grid = _scenario == ThemePreviewScenario.Grid;
        var empty = _scenario == ThemePreviewScenario.Empty;
        var listVisibility = grid || empty ? Visibility.Collapsed : Visibility.Visible;
        PreviewCommandsHeader.Visibility = listVisibility;
        PalettePreviewResults.Visibility = listVisibility;
        PalettePreviewGrid.Visibility = grid ? Visibility.Visible : Visibility.Collapsed;
        PalettePreviewEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        PreviewCommandActions.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;

        // Keep the command collection live for the grid, compact shelf and dock flyout.
        // Only the list needs a temporary source for sample rows.
        object items = _scenario switch
        {
            ThemePreviewScenario.SemanticIcons => ThemePreviewSamples.SemanticIcons(RS_.GetString),
            ThemePreviewScenario.LongText => ThemePreviewSamples.LongText(RS_.GetString),
            _ => PalettePreviewItems,
        };
        if (PalettePreviewResults.ItemsSource != items)
        {
            if (PalettePreviewResults.ItemsSource == PalettePreviewItems)
            {
                _commandIndex = Math.Max(0, PalettePreviewResults.SelectedIndex);
            }

            PalettePreviewResults.ItemsSource = items;
            PalettePreviewResults.SelectedIndex = items == PalettePreviewItems ? _commandIndex : 0;
        }

        UpdateStatusPreview();
        UpdatePreviewState();
    }

    private void UpdatePalettePreviewItems()
    {
        if (_disposed)
        {
            return;
        }

        TopLevelViewModel[] commands;
        lock (_topLevelCommandManager.TopLevelCommands)
        {
            commands = [.. _topLevelCommandManager.TopLevelCommands];
        }

        (string Title, string Glyph, string Shortcut, string CommandId, string ProviderId)[] specs =
        [
            ("Search apps", "\uE721", string.Empty, string.Empty, "AllApps"),
            ("Run commands", "\uE756", ">", BuiltInCommandIds.Run, string.Empty),
            ("Calculator", "\uE8EF", "=", BuiltInCommandIds.Calculator, string.Empty),
            ("Search files", "\uE8B7", "file", BuiltInCommandIds.FileSearch, string.Empty),
            ("Add bookmark", "\uE718", "+", string.Empty, "Bookmarks"),
            ("Switch between open windows", "\uE7C4", "Win+Tab", BuiltInCommandIds.WindowWalker, string.Empty),
            ("Search the Web", "\uE774", "??", BuiltInCommandIds.WebSearch, string.Empty),
        ];

        var selectedIndex = PalettePreviewResults?.SelectedIndex ?? 0;
        var gridIndex = PalettePreviewGrid?.SelectedIndex ?? 0;
        PalettePreviewItems.Clear();
        foreach (var spec in specs)
        {
            var command = string.IsNullOrEmpty(spec.CommandId)
                ? null
                : commands.FirstOrDefault(candidate =>
                    string.Equals(candidate.Id, spec.CommandId, StringComparison.Ordinal));
            command ??= commands.FirstOrDefault(candidate =>
                string.Equals(candidate.Title, spec.Title, StringComparison.Ordinal));
            command ??= string.IsNullOrEmpty(spec.ProviderId)
                ? null
                : commands.FirstOrDefault(candidate =>
                    string.Equals(candidate.CommandProviderId, spec.ProviderId, StringComparison.Ordinal));

            PalettePreviewItems.Add(new(
                command?.Title ?? spec.Title,
                command?.Subtitle ?? string.Empty,
                spec.Glyph,
                command is null ? spec.Shortcut : command.Tags.FirstOrDefault()?.Text ?? string.Empty,
                command?.IconViewModel));
        }

        if (PalettePreviewResults?.ItemsSource == PalettePreviewItems)
        {
            PalettePreviewResults.SelectedIndex = Math.Clamp(selectedIndex, 0, PalettePreviewItems.Count - 1);
        }

        if (PalettePreviewGrid is not null)
        {
            PalettePreviewGrid.SelectedIndex = Math.Clamp(gridIndex, 0, PalettePreviewItems.Count - 1);
        }

        var flyoutIndex = FlyoutPreviewResults?.SelectedIndex ?? 0;
        QuickAccessPreviewItems.Clear();
        foreach (var item in PalettePreviewItems.Take(4))
        {
            QuickAccessPreviewItems.Add(item);
        }

        if (FlyoutPreviewResults is not null)
        {
            FlyoutPreviewResults.SelectedIndex = Math.Clamp(flyoutIndex, 0, QuickAccessPreviewItems.Count - 1);
        }

        UpdateSampleSubtitle();
    }

    private void UpdateSampleSubtitle()
    {
        // The palette and flyout share this row. Keep both selections intact while editing its typography.
        var showSample = _surfaceIndex != 1 && _editingFont is (ThemeFontElement.ItemSubtitle or ThemeFontElement.Details);
        PalettePreviewItems.FirstOrDefault()?.SetSampleSubtitle(showSample ? RS_.GetString("Settings_ThemeBuilder_SampleSubtitle") : null);
    }

    private void ApplyWallpaper(WallpaperPreviewSnapshot snapshot)
    {
        PreviewWallpaperImage.Source = snapshot.ImageSource;
        DockPreviewWallpaperImage.Source = snapshot.ImageSource;
        FlyoutPreviewWallpaperImage.Source = snapshot.ImageSource;
        PreviewWallpaperColorLayer.Background = snapshot.BackgroundColor is { } color
            ? new SolidColorBrush(color)
            : null;
        DockPreviewWallpaperColorLayer.Background = PreviewWallpaperColorLayer.Background;
        FlyoutPreviewWallpaperColorLayer.Background = PreviewWallpaperColorLayer.Background;
        WallpaperUnavailableInfoBar.IsOpen = !snapshot.IsAvailable;
    }

    private void UpdatePreviewState()
    {
        if (_disposed || _theme is null)
        {
            return;
        }

        var variant = _variantIndex == 0 ? _theme.Light : _theme.Dark;
        if (_surfaceIndex == 0)
        {
            FloatingCommandsTrigger.IsActive = variant.CommandBarMode == ThemeCommandBarMode.Floating;
            var style = _theme.GetStyle(_variantIndex == 1, ThemeTarget.Palette);
            UpdatePalettePreview(variant.MainShell, style, _settingsService.Settings);
        }
        else if (_surfaceIndex == 1)
        {
            UpdateDockPreview(variant, _theme.GetStyle(_variantIndex == 1, ThemeTarget.Dock));
        }
    }

    // Resolve inheritance before the active theme's overrides, using the draft's own color mode.
    private BackdropParameters GetBaseBackdrop(ThemeContext context) =>
        (context.UseColorful ? _colorfulProvider : _normalProvider).GetBackdropParameters(context);

    private void UpdatePalettePreview(ThemeSurfaceDefinition surface, ThemeSurfaceStyle style, SettingsModel settings)
    {
        var context = ThemeContext.ForPalette(settings, PreviewSamples.RequestedTheme, style, _uiSettings.GetColorValue(UIColorType.Accent));
        var material = ThemeMaterialResolver.Resolve(surface, GetBaseBackdrop(context));
        MainPalettePreview.ApplyPreviewBackdrop(material.Backdrop);
        MainPalettePreview.CardBorderThickness = ThemeResourceCompiler.GetBorderThickness(surface);
        MainPalettePreview.CardCornerRadius = ThemeResourceCompiler.GetCornerRadius(surface.Shape);

        // Explicit scenarios and panel editors need the results area even in compact mode.
        var compact = settings.CompactMode && _paletteRegion == ThemePaletteRegion.WholePalette && _scenario == ThemePreviewScenario.Results;
        if (compact)
        {
            MainTopBarPreview.BorderThickness = new Thickness(0);
        }
        else
        {
            MainTopBarPreview.ClearValue(Grid.BorderThicknessProperty);
        }

        MainResultsPreview.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        MainCommandBarPreview.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ShowDetailsPreview.Visibility = compact || _scenario == ThemePreviewScenario.Empty ? Visibility.Collapsed : Visibility.Visible;
        UpdateDetailsPreview();
        MainQuickAccessPreview.Visibility =
            compact && settings.ShowQuickAccessShelf
                ? Visibility.Visible
                : Visibility.Collapsed;
        MainPalettePreview.Height = compact ? double.NaN : 480;
        DesktopPreviewCanvas.Width = MainPalettePreviewWidth;
        DesktopPreviewCanvas.Height = compact
            ? CompactPalettePreviewHeight
            : MainPalettePreviewHeight;
        UpdatePaletteScale();
        MainPalettePreview.SetCardLayout(
            stretch: !compact,
            maxHeightDip: double.PositiveInfinity,
            allowAnimations: false);

        var layout = RS_.GetString(compact
            ? "Settings_ThemeBuilder_PreviewPaletteCompact"
            : "Settings_ThemeBuilder_PreviewPaletteStandard");
        var shelf = RS_.GetString(settings.ShowQuickAccessShelf
            ? "Settings_ThemeBuilder_PreviewShelfOn"
            : "Settings_ThemeBuilder_PreviewShelfOff");
        var layoutHint = string.Format(CultureInfo.CurrentCulture, _mainLayoutFormat, layout, shelf);
        ToolTipService.SetToolTip(ScenarioPicker, layoutHint);
        AutomationProperties.SetHelpText(ScenarioPicker, layoutHint);
    }

    internal void SetAvailableHeight(double height)
    {
        _availableHeight = height;
        UpdatePaletteScale();
    }

    private void PaletteTools_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var contentWidth = e.NewSize.Width - PaletteTools.Padding.Left - PaletteTools.Padding.Right;
        ScenarioLabel.Visibility = contentWidth < 480 ? Visibility.Collapsed : Visibility.Visible;
        UpdatePaletteScale();
    }

    private void DesktopPreviewViewport_SizeChanged(object sender, SizeChangedEventArgs e) => UpdatePaletteScale();

    private void ActualSize_Click(object sender, RoutedEventArgs e) => UpdatePaletteScale();

    private void UpdatePaletteScale()
    {
        if (DesktopPreviewViewport.ActualWidth <= 0 || _surfaceIndex != 0)
        {
            return;
        }

        // Measure the real palette at its native width. Only scale its viewport, keeping the controls below it usable.
        var height = DesktopPreviewCanvas.Height;
        var available = Math.Max(180, _availableHeight - PaletteTools.ActualHeight);
        var fit = Math.Min(1, Math.Min(DesktopPreviewViewport.ActualWidth / MainPalettePreviewWidth, available / height));
        var scale = ActualSizeButton.IsChecked == true ? 1f : (float)fit;
        ActualSizeButton.Visibility = fit < 1 ? Visibility.Visible : Visibility.Collapsed;
        DesktopPreviewWorkspace.Height = Math.Ceiling(Math.Min(available, height * scale));
        if (DesktopPreviewViewport.ZoomFactor != scale)
        {
            DesktopPreviewViewport.ChangeView(0, 0, scale, disableAnimation: true);
        }
    }

    private void ShowDetailsPreview_Click(object sender, RoutedEventArgs e) => UpdateDetailsPreview();

    private void UpdateDetailsPreview() =>
        MainDetailsPreview.Visibility = ShowDetailsPreview.IsChecked == true && ShowDetailsPreview.Visibility == Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void UpdateDockPreview(ThemeVariantDefinition variant, ThemeSurfaceStyle style)
    {
        var snapshot = _dockWindowManager.GetPreviewSnapshot();
        var side = snapshot.Side;
        var size = snapshot.EffectiveSize;
        var horizontal = DockGeometry.IsHorizontal(side);
        var crossAxis = DockGeometry.GetCrossAxisSize(size, side);
        var layout = DockPreviewLayout.FromSnapshot(snapshot);
        _dockPreviewSnapshot = snapshot;

        DockContentPreview.DockSide = side;
        DockContentPreview.DockSize = size;
        DockContentPreview.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        var flush = size == DockSize.Compact || ThemeResourceCompiler.IsEdgeAttached(variant.DockAppearance);
        DockContentPreview.Margin = flush
            ? new Thickness(0)
            : GetThemeThickness(side switch
            {
                DockSide.Top => "CmdPal.Dock.ContentMarginTop",
                DockSide.Bottom => "CmdPal.Dock.ContentMarginBottom",
                DockSide.Left => "CmdPal.Dock.ContentMarginLeft",
                _ => "CmdPal.Dock.ContentMarginRight",
            });
        DockContentPreview.Padding = flush || horizontal
            ? new Thickness(0)
            : GetThemeThickness(side == DockSide.Left
                ? "CmdPal.Dock.ContentPaddingLeft"
                : "CmdPal.Dock.ContentPaddingRight");

        DockPreviewOverviewCanvas.Height = horizontal
            ? HorizontalDockOverviewHeight
            : VerticalDockOverviewHeight;

        StartPreviewRepeater.ItemsSource = snapshot.StartBands;
        CenterPreviewRepeater.ItemsSource = snapshot.CenterBands;
        EndPreviewRepeater.ItemsSource = snapshot.EndBands;
        DockContentPreview.IsCenterVisible = snapshot.CenterBands.Count > 0;
        DockContentPreview.SetOuterBandsVisible(snapshot.StartBands.Count > 0, snapshot.EndBands.Count > 0);
        SetItemPanelOrientation(horizontal);

        var context = ThemeContext.ForDock(_settingsService.Settings.DockSettings, PreviewSamples.RequestedTheme, style, _uiSettings.GetColorValue(UIColorType.Accent));
        var material = ThemeMaterialResolver.ResolveDock(variant.Dock, variant.DockAppearance, GetBaseBackdrop(context));
        var isTransparentCanvas = material.Material == ThemeMaterialPreset.Transparent ||
            (material.Material == ThemeMaterialPreset.Inherit &&
                _settingsService.Settings.DockSettings.Backdrop == DockBackdrop.Transparent);
        if (isTransparentCanvas)
        {
            DockSurfacePreview.Background = new SolidColorBrush(Colors.Transparent);
            DockSurfacePreview.BorderBrush = new SolidColorBrush(Colors.Transparent);
            DockSurfacePreview.BorderThickness = new Thickness(0);
        }
        else
        {
            if (material.Material is ThemeMaterialPreset.Resource or ThemeMaterialPreset.LinearGradient)
            {
                DockSurfacePreview.ClearValue(Control.BackgroundProperty);
            }
            else
            {
                DockSurfacePreview.Background = ThemeMaterialResolver.CreateSurfaceBrush(material.Backdrop, isEmbeddedPreview: true);
            }

            DockSurfacePreview.ClearValue(Control.BorderBrushProperty);
            DockSurfacePreview.BorderThickness = size == DockSize.Compact
                ? new Thickness(0)
                : ThemeResourceCompiler.GetDockBorderThickness(variant.Dock, side);
        }

        var sizeLabel = RS_.GetString(size == DockSize.Compact
            ? "Settings_ThemeBuilder_PreviewDockCompact"
            : "Settings_ThemeBuilder_PreviewDockStandard");
        var sideLabel = RS_.GetString($"Settings_ThemeBuilder_PreviewDockSide{side}");
        DockLayoutCaption.Text = string.Format(
            CultureInfo.CurrentCulture,
            _dockLayoutFormat,
            sizeLabel,
            sideLabel,
            crossAxis,
            snapshot.IslandCount,
            snapshot.StartBandCount,
            snapshot.CenterBandCount,
            snapshot.EndBandCount,
            snapshot.ItemCount);
        DockSnapshotCaption.Text = string.Format(
            CultureInfo.CurrentCulture,
            _dockSourceFormat,
            GetFidelityLabel(snapshot.Fidelity),
            snapshot.MonitorName,
            snapshot.MonitorWidthDip,
            snapshot.MonitorHeightDip,
            layout.Width,
            layout.Height,
            layout.Left,
            layout.Top);
        UpdateDockOverviewLayout(
            DockPreviewOverviewCanvas.ActualWidth,
            DockPreviewOverviewCanvas.ActualHeight);

        var hint = GetFidelityMessage(snapshot);
        ToolTipService.SetToolTip(DockPreviewDetails, string.IsNullOrEmpty(hint) ? null : hint);
        AutomationProperties.SetHelpText(DockPreviewDetails, hint);
    }

    private void DockPreviewOverviewCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateDockOverviewLayout(e.NewSize.Width, e.NewSize.Height);
    }

    private void UpdateDockOverviewLayout(double availableWidth, double availableHeight)
    {
        if (_disposed || _surfaceIndex != 1 || _dockPreviewSnapshot is not { } snapshot)
        {
            return;
        }

        var overview = DockPreviewOverviewLayout.FromSnapshot(
            snapshot,
            availableWidth,
            availableHeight);

        // Edge contours need the same outer anchors as the live dock, even if the
        // preview cannot fit the monitor's entire long axis.
        var variant = _variantIndex == 0 ? _theme?.Light : _theme?.Dark;
        DockContentPreview.IsLongAxisCompressed = overview.IsLongAxisCompressed &&
            (variant is null || !ThemeResourceCompiler.IsEdgeAttached(variant.DockAppearance));
        DockPreviewFrame.Margin = new Thickness(overview.Left, overview.Top, 0, 0);
        DockPreviewFrame.Width = overview.Width;
        DockPreviewFrame.Height = overview.Height;
    }

    private static string GetFidelityLabel(DockPreviewFidelity fidelity)
    {
        return fidelity == DockPreviewFidelity.Runtime
            ? RS_.GetString("Settings_ThemeBuilder_PreviewDockSourceRuntime")
            : RS_.GetString("Settings_ThemeBuilder_PreviewDockSourceApproximation");
    }

    private static string GetFidelityMessage(DockPreviewSnapshot snapshot)
    {
        if (snapshot.Fidelity != DockPreviewFidelity.Runtime)
        {
            return RS_.GetString(snapshot.Fidelity switch
            {
                DockPreviewFidelity.RuntimeAutoHidden => "Settings_ThemeBuilder_PreviewDockAutoHidden",
                DockPreviewFidelity.NoMonitor => "Settings_ThemeBuilder_PreviewDockNoMonitor",
                _ => "Settings_ThemeBuilder_PreviewDockNoRuntime",
            });
        }

        return snapshot.RuntimeWindowCount > 1
            ? string.Format(
                CultureInfo.CurrentCulture,
                _dockMultipleRuntimeFormat,
                snapshot.RuntimeWindowCount)
            : string.Empty;
    }

    private void SetItemPanelOrientation(bool horizontal)
    {
        var orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        StartPreviewLayout.Orientation = orientation;
        CenterPreviewLayout.Orientation = orientation;
        EndPreviewLayout.Orientation = orientation;
    }

    private static Thickness GetThemeThickness(string key)
    {
        return Application.Current.Resources[key] is Thickness thickness
            ? thickness
            : throw new InvalidOperationException($"Theme resource '{key}' must be a Thickness.");
    }
}
