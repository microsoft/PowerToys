// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Windows.UI;

namespace Microsoft.CmdPal.UI.ViewModels;

public sealed partial class ThemeBuilderViewModel : ObservableObject
{
    private readonly IThemeCatalogService _catalogService;
    private readonly ISettingsService _settingsService;
    private readonly ThemeDefinitionValidator _validator;
    private readonly ThemePackageService _packages;
    private ThemeBackgroundDefinition _inheritedBackground = new();
    private string? _layoutThemeId;
    private int _layoutVariantIndex;
    private (int Surface, int Region) _backgroundTarget;
    private ThemeDefinition _draft;
    private ThemeDefinition? _savedSelection;
    private string _themeFilter = string.Empty;
    private bool _hasDraftChanges;
    private string _lastNotifiedDockCustomPath = string.Empty;

    public ThemeBuilderViewModel(
        IThemeCatalogService catalogService,
        ISettingsService settingsService,
        ThemeDefinitionValidator validator,
        IThemeService? themeService = null)
    {
        _catalogService = catalogService;
        _settingsService = settingsService;
        _validator = validator;
        _packages = new ThemePackageService(validator);
        IsSystemDark = themeService?.IsSystemDark == true;
        PreviewModeIndex = (int)settingsService.Settings.Theme;
        Themes = new ObservableCollection<ThemeDefinition>(catalogService.Catalog.Themes);
        VisibleThemes = Themes;
        _savedSelection = ActiveTheme ?? Themes.FirstOrDefault();
        _draft = _savedSelection ?? CreateTheme("My Command Palette theme");
        SurfaceBackground = new(this, ThemePaletteRegion.WholePalette);
        SearchBarBackground = new(this, ThemePaletteRegion.SearchBar);
        FilterButtonBackground = new(this, ThemePaletteRegion.FilterButton);
        FilterPopupBackground = new(this, ThemePaletteRegion.FilterPopup);
        ResultsBackground = new(this, ThemePaletteRegion.Results);
        CommandBarBackground = new(this, ThemePaletteRegion.CommandBar);
        DetailsBackground = new(this, ThemePaletteRegion.Details);
        RefreshBackgrounds();
        SelectedThemeIndex = _savedSelection is null ? -1 : Themes.IndexOf(_savedSelection);
        RefreshValidation();
    }

    public ObservableCollection<ThemeDefinition> Themes { get; }

    public string ThemeFilter
    {
        get => _themeFilter;
        set
        {
            if (SetProperty(ref _themeFilter, value))
            {
                RefreshVisibleThemes();
            }
        }
    }

    public IReadOnlyList<ThemeDefinition> VisibleThemes { get; private set; }

    public bool NoMatchingThemes => HasSavedThemes && VisibleThemes.Count == 0;

    public ThemeDefinition? SelectedSavedTheme => SelectedThemeIndex >= 0 && _savedSelection is not null &&
        (ReferenceEquals(VisibleThemes, Themes) || VisibleThemes.Contains(_savedSelection)) ? _savedSelection : null;

    public ThemeDefinition Draft => _draft;

    public bool IsDirty => _savedSelection is null ? _hasDraftChanges : _draft != _savedSelection;

    public bool CanSave => IsDirty && IsDraftValid;

    public bool CanApply => CanModifySavedSelection && IsDraftValid && !IsActive;

    public bool CanEditSelection => !IsDirty;

    public bool CanModifySavedSelection => !IsDirty && _savedSelection is not null;

    public bool IsCatalogFull => Themes.Count >= ThemeDefinitionValidator.MaximumThemes;

    public bool CanAddTheme => CanEditSelection && !IsCatalogFull;

    public bool CanDuplicateTheme => CanAddTheme && _savedSelection is not null;

    public bool HasSavedThemes => Themes.Count > 0;

    public bool IsCatalogEmpty => !HasSavedThemes;

    public bool IsDraftValid => string.IsNullOrEmpty(ValidationMessage);

    public bool HasValidationMessage => !string.IsNullOrEmpty(ValidationMessage);

    public string ValidationMessage { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    public partial string StatusMessage { get; private set; } = string.Empty;

    public bool HasStatusMessage => !string.IsNullOrEmpty(StatusMessage);

    [ObservableProperty]
    public partial bool IsStatusError { get; private set; }

    public bool ApplyAfterSave { get; set; } = true;

    public bool UseSeparateThemes => _settingsService.Settings.UseSeparateThemes;

    public bool ShowApplyAfterSave => !UseSeparateThemes && !IsMixed && !IsActive;

    public ThemeSelection LightSelection => _settingsService.Settings.GetThemeSelection(false);

    public ThemeSelection DarkSelection => _settingsService.Settings.GetThemeSelection(true);

    public bool HasActiveCustomTheme => ActiveSelection.HasCustomTheme;

    public bool IsMixed => ActiveSelection.IsMixed;

    public string? ActiveThemeName => ActiveTheme?.Name;

    public string? LightThemeName => AssignedTheme(false)?.Name;

    public string? DarkThemeName => AssignedTheme(true)?.Name;

    public bool IsActive => !IsMixed && string.Equals(
        ActiveThemeId,
        _draft.Id,
        StringComparison.OrdinalIgnoreCase);

    public string CatalogError => _catalogService.LoadError ?? string.Empty;

    public bool HasCatalogError => !string.IsNullOrEmpty(CatalogError);

    public int SelectedThemeIndex { get; private set; }

    public string ThemeName
    {
        get => _draft.Name;
        set => UpdateDraft(_draft with { Name = value });
    }

    public int BasePresetIndex
    {
        get => (int)CurrentStyle.BasePreset;
        set
        {
            var preset = (ThemeBasePreset)Math.Clamp(value, 0, 1);
            if (CurrentStyle.BasePreset != preset)
            {
                UpdateDraft(HasSurfaceStyle ? WithStyle(CurrentStyle with { BasePreset = preset }) : _draft with { BasePreset = preset });
            }
        }
    }

    public bool ClassicControls
    {
        get => CurrentStyle.ClassicControls;
        set
        {
            if (CurrentStyle.ClassicControls != value)
            {
                UpdateDraft(HasSurfaceStyle ? WithStyle(CurrentStyle with { ClassicControls = value }) : _draft with { ClassicControls = value });
            }
        }
    }

    public bool IsSystemDark { get; private set; }

    public int PreviewModeIndex { get; private set; }

    public int VariantIndex => (UserTheme)PreviewModeIndex switch
    {
        UserTheme.Light => 0,
        UserTheme.Dark => 1,
        _ => IsSystemDark ? 1 : 0,
    };

    public int SurfaceIndex { get; set; }

    public int DockRegionIndex { get; set; }

    public ThemeBackgroundViewModel SurfaceBackground { get; }

    public ThemeBackgroundViewModel SearchBarBackground { get; }

    public ThemeBackgroundViewModel FilterButtonBackground { get; }

    public ThemeBackgroundViewModel FilterPopupBackground { get; }

    public ThemeBackgroundViewModel ResultsBackground { get; }

    public ThemeBackgroundViewModel CommandBarBackground { get; }

    public ThemeBackgroundViewModel DetailsBackground { get; }

    public ObservableCollection<Color> Swatches => AppearanceSettingsViewModel.WindowsColorSwatches;

    private ThemeTarget CurrentTarget => SurfaceIndex switch
    {
        1 => ThemeTarget.Dock,
        2 => ThemeTarget.Flyout,
        _ => ThemeTarget.Palette,
    };

    private ThemeSurfaceStyle CurrentStyle => _draft.GetStyle(VariantIndex == 1, CurrentTarget);

    public bool HasSurfaceStyle => _draft.Variant(VariantIndex == 1).GetStyle(CurrentTarget) is not null;

    public ThemeSemanticColorsDefinition? SemanticColors => CurrentStyle.SemanticColors;

    public string? FontFamilyName
    {
        get => CurrentFont?.Family;
        set => UpdateFont((CurrentFont ?? new ThemeFontDefinition()) with { Family = string.IsNullOrEmpty(value) ? null : value });
    }

    public int? FontSize
    {
        get => CurrentFont?.Size;
        set => UpdateFont((CurrentFont ?? new ThemeFontDefinition()) with { Size = value });
    }

    public int? FontWeight
    {
        get => CurrentFont?.Weight;
        set => UpdateFont((CurrentFont ?? new ThemeFontDefinition()) with { Weight = value });
    }

    public bool HasCustomFont => CurrentFont is { IsEmpty: false };

    public int CommandBarModeIndex
    {
        get => (int)_draft.Variant(VariantIndex == 1).CommandBarMode;
        set
        {
            var mode = (ThemeCommandBarMode)value;
            if (value != CommandBarModeIndex && Enum.IsDefined(mode))
            {
                var variant = _draft.Variant(VariantIndex == 1) with { CommandBarMode = mode };
                UpdateDraft(VariantIndex == 0 ? _draft with { Light = variant } : _draft with { Dark = variant });
            }
        }
    }

    internal ThemeSurfaceDefinition PaletteSurface => (VariantIndex == 0 ? _draft.Light : _draft.Dark).MainShell;

    public int BorderResourceIndex
    {
        get => CurrentSurface.BorderResource is { } key ? ThemeBrushResources.Strokes.IndexOf(key) + 1 : 0;
        set
        {
            if (value != BorderResourceIndex && value >= 0 && value <= ThemeBrushResources.Strokes.Length)
            {
                UpdateSurface(CurrentSurface with
                {
                    BorderResource = value == 0 ? null : ThemeBrushResources.Strokes[value - 1],
                    BorderColor = ValidBorderColor(BorderColor),
                });
            }
        }
    }

    public string BorderColor
    {
        get => CurrentSurface.BorderColor;
        set => UpdateSurface(CurrentSurface with { BorderColor = value });
    }

    public Color BorderColorValue
    {
        get => ParseColor(BorderColor);
        set => BorderColor = FormatColor(value);
    }

    public int BorderThicknessIndex
    {
        get => CurrentSurface.BorderThickness;
        set => UpdateSurface(CurrentSurface with { BorderThickness = Math.Clamp(value, 0, 4) });
    }

    public int ShapeIndex
    {
        get => (int)CurrentSurface.Shape;
        set => UpdateSurface(CurrentSurface with { Shape = (ThemeShapePreset)Math.Clamp(value, 0, 3) });
    }

    public bool UseCustomEdges
    {
        get => CurrentSurface.Edges is not null;
        set
        {
            if (value != UseCustomEdges)
            {
                UpdateSurface(CurrentSurface with { Edges = value ? CurrentEdges : null });
            }
        }
    }

    public bool UseUniformBorder => !UseCustomEdges;

    public int BorderLeftThickness
    {
        get => CurrentSurface.Edges?.Left ?? CurrentSurface.BorderThickness;
        set => UpdateEdge(CurrentEdges with { Left = Math.Clamp(value, 0, 4) });
    }

    public int BorderTopThickness
    {
        get => CurrentSurface.Edges?.Top ?? CurrentSurface.BorderThickness;
        set => UpdateEdge(CurrentEdges with { Top = Math.Clamp(value, 0, 4) });
    }

    public int BorderRightThickness
    {
        get => CurrentSurface.Edges?.Right ?? CurrentSurface.BorderThickness;
        set => UpdateEdge(CurrentEdges with { Right = Math.Clamp(value, 0, 4) });
    }

    public int BorderBottomThickness
    {
        get => CurrentSurface.Edges?.Bottom ?? CurrentSurface.BorderThickness;
        set => UpdateEdge(CurrentEdges with { Bottom = Math.Clamp(value, 0, 4) });
    }

    public bool UseDockLayout
    {
        get => CurrentDockAppearance.Enabled;
        set => UpdateDockAppearance(CurrentDockAppearance with { Enabled = value });
    }

    public bool AnimateDockChanges
    {
        get => CurrentDockAppearance.AnimateChanges;
        set => UpdateDockAppearance(CurrentDockAppearance with { AnimateChanges = value });
    }

    public int DockLayoutIndex
    {
        get => (int)CurrentDockAppearance.Layout;
        set => UpdateDockAppearance(CurrentDockAppearance with { Layout = (ThemeDockLayoutPreset)Math.Clamp(value, 0, 2) });
    }

    public int DockContourIndex
    {
        get
        {
            if (IsDockRegionSurface)
            {
                return (int)(CurrentSurface.IslandGeometry?.Contour ?? ThemeDockContourPreset.Inherit);
            }

            return (int)(CurrentDockAppearance.Layout == ThemeDockLayoutPreset.Pills
                ? ThemeDockContourPreset.Capsule
                : CurrentDockAppearance.Contour);
        }

        set
        {
            if (HasDockCustomPath)
            {
                return;
            }

            var contour = (ThemeDockContourPreset)Math.Clamp(value, 0, (int)ThemeDockContourPreset.Ticket);
            if (IsDockRegionSurface)
            {
                var geometry = contour == ThemeDockContourPreset.Inherit
                    ? null
                    : CurrentDockAppearance.GetIslandGeometry(CurrentSurface) with { Contour = contour, CustomPath = null };
                UpdateSurface(CurrentSurface with { IslandGeometry = geometry });
            }
            else if (CurrentDockAppearance.Layout != ThemeDockLayoutPreset.Pills)
            {
                UpdateDockAppearance(CurrentDockAppearance with { Contour = contour });
            }
        }
    }

    public string DockCustomPath
    {
        get => IsDockRegionSurface
            ? CurrentSurface.IslandGeometry?.CustomPath ?? string.Empty
            : IsDockCanvasSurface ? CurrentDockAppearance.CustomPath ?? string.Empty : string.Empty;
        set
        {
            var path = string.IsNullOrWhiteSpace(value) ? null : value;
            if (string.Equals(DockCustomPath, path ?? string.Empty, StringComparison.Ordinal))
            {
                return;
            }

            if (IsDockRegionSurface)
            {
                var geometry = (CurrentSurface.IslandGeometry ?? new ThemeDockGeometryDefinition()) with { CustomPath = path };
                UpdateSurface(CurrentSurface with { IslandGeometry = geometry.IsInherited ? null : geometry });
            }
            else if (IsDockCanvasSurface)
            {
                UpdateDockAppearance(CurrentDockAppearance with { CustomPath = path });
            }
        }
    }

    public int DockSlantIndex
    {
        get => (int)CurrentDockGeometry.Slant;
        set => UpdateDockGeometry(CurrentDockGeometry with { Slant = (ThemeDockSlantPreset)Math.Clamp(value, 0, (int)ThemeDockSlantPreset.Parallelogram) });
    }

    public int DockSlantAngle
    {
        get => CurrentDockGeometry.SlantAngle;
        set => UpdateDockGeometry(CurrentDockGeometry with { SlantAngle = Math.Clamp(value, 0, ThemeDockGeometryDefinition.MaximumSlantAngle) });
    }

    public int DockEdgeCornersIndex
    {
        get => (int)CurrentDockGeometry.EdgeCorners;
        set => UpdateDockGeometry(CurrentDockGeometry with { EdgeCorners = (ThemeDockCornerPreset)Math.Clamp(value, 0, (int)ThemeDockCornerPreset.Rounded) });
    }

    public int DockOpenCornersIndex
    {
        get => (int)CurrentDockGeometry.OpenCorners;
        set => UpdateDockGeometry(CurrentDockGeometry with { OpenCorners = (ThemeDockCornerPreset)Math.Clamp(value, 0, (int)ThemeDockCornerPreset.Rounded) });
    }

    public int DockEdgeStripThickness
    {
        get => CurrentDockAppearance.EdgeStripThickness;
        set => UpdateDockAppearance(CurrentDockAppearance with { EdgeStripThickness = Math.Clamp(value, 0, ThemeDockAppearanceDefinition.MaximumEdgeStripThickness) });
    }

    public int DockDisplayEdgeBorderIndex
    {
        get => CurrentDockAppearance.ShowDisplayEdgeBorder switch
        {
            true => 1,
            false => 2,
            null => 0,
        };
        set
        {
            if (value is < 0 or > 2 || value == DockDisplayEdgeBorderIndex)
            {
                return;
            }

            UpdateDockAppearance(CurrentDockAppearance with { ShowDisplayEdgeBorder = value == 0 ? null : value == 1 });
        }
    }

    public int DockDensityIndex
    {
        get => (int)CurrentDockAppearance.Density;
        set => UpdateDockAppearance(CurrentDockAppearance with { Density = (ThemeDockDensityPreset)Math.Clamp(value, 0, 2) });
    }

    public int DockIslandSpacing
    {
        get => CurrentDockAppearance.IslandSpacing;
        set => UpdateDockAppearance(CurrentDockAppearance with { IslandSpacing = Math.Clamp(value, 0, 16) });
    }

    public bool IsDockItemRegion => IsDockSurface && DockRegionIndex == 4;

    public bool IsDockRegionSurface => IsDockSurface && DockRegionIndex is > 0 and < 4;

    public bool IsDockCanvasSurface => IsDockSurface && DockRegionIndex == 0;

    public bool IsDockSurface => SurfaceIndex == 1;

    public bool ShowDockGeometry => (IsDockCanvasSurface || IsDockRegionSurface) &&
        UseDockLayout && CurrentDockAppearance.Layout != ThemeDockLayoutPreset.FullWidth;

    public bool ShowDockIslandDefaults => IsDockCanvasSurface && ShowDockGeometry;

    public bool ShowDockRegionHint => IsDockRegionSurface && !ShowDockGeometry;

    public bool HasDockCustomPath => !string.IsNullOrWhiteSpace(DockCustomPath);

    public bool IsDockGeometryInherited => IsDockRegionSurface && CurrentSurface.IslandGeometry is not { IsInherited: false };

    public bool CanEditDockContour => ShowDockGeometry && !HasDockCustomPath &&
        !(IsDockCanvasSurface && CurrentDockAppearance.Layout == ThemeDockLayoutPreset.Pills);

    public bool CanEditDockGeometry => ShowDockGeometry && !IsDockGeometryInherited && !HasDockCustomPath;

    public bool CanEditDockSlantAngle => CanEditDockGeometry && CurrentDockGeometry.Slant != ThemeDockSlantPreset.None;

    public bool ShowDockCornerSettings => CanEditDockGeometry && DockContourIndex == (int)ThemeDockContourPreset.ScreenEdge;

    public bool ShowSurfaceShape => IsDockRegionSurface
        ? ShowDockGeometry && IsDockGeometryInherited && CurrentDockAppearance.Layout == ThemeDockLayoutPreset.Islands && CurrentDockAppearance.IsInherited
        : IsSurfaceInspectorVisible && !ShowDockIslandDefaults;

    public bool IsSurfaceInspectorVisible => !IsDockItemRegion && !ShowDockRegionHint;

    public bool CustomizeDockItems
    {
        get => CurrentDockItems.Enabled;
        set => UpdateDockItems(CurrentDockItems with { Enabled = value });
    }

    public string DockItemBackground
    {
        get => CurrentDockItems.BackgroundColor;
        set => UpdateDockItems(CurrentDockItems with { BackgroundColor = value });
    }

    public Color DockItemBackgroundValue
    {
        get => ParseColor(DockItemBackground);
        set => DockItemBackground = FormatColor(value);
    }

    public string DockItemPointerOver
    {
        get => CurrentDockItems.PointerOverColor;
        set => UpdateDockItems(CurrentDockItems with { PointerOverColor = value });
    }

    public Color DockItemPointerOverValue
    {
        get => ParseColor(DockItemPointerOver);
        set => DockItemPointerOver = FormatColor(value);
    }

    public string DockItemPressed
    {
        get => CurrentDockItems.PressedColor;
        set => UpdateDockItems(CurrentDockItems with { PressedColor = value });
    }

    public Color DockItemPressedValue
    {
        get => ParseColor(DockItemPressed);
        set => DockItemPressed = FormatColor(value);
    }

    public string DockItemBorder
    {
        get => CurrentDockItems.BorderColor;
        set => UpdateDockItems(CurrentDockItems with { BorderColor = value });
    }

    public Color DockItemBorderValue
    {
        get => ParseColor(DockItemBorder);
        set => DockItemBorder = FormatColor(value);
    }

    public int DockItemBorderThickness
    {
        get => CurrentDockItems.BorderThickness;
        set => UpdateDockItems(CurrentDockItems with { BorderThickness = Math.Clamp(value, 0, 4) });
    }

    public int DockItemShapeIndex
    {
        get => (int)CurrentDockItems.Shape;
        set => UpdateDockItems(CurrentDockItems with { Shape = (ThemeShapePreset)Math.Clamp(value, 0, 3) });
    }

    public int DockItemHorizontalPadding
    {
        get => CurrentDockItems.HorizontalPadding;
        set => UpdateDockItems(CurrentDockItems with { HorizontalPadding = Math.Clamp(value, 0, 16) });
    }

    public int DockItemIconLabelSpacing
    {
        get => CurrentDockItems.IconLabelSpacing;
        set => UpdateDockItems(CurrentDockItems with { IconLabelSpacing = Math.Clamp(value, 0, 16) });
    }

    public string SurfaceTitle => SurfaceIndex switch
    {
        1 => DockRegionIndex switch
        {
            1 => "Start island",
            2 => "Center island",
            3 => "End island",
            4 => "Dock items",
            _ => "Dock canvas",
        },
        2 => "Dock flyout",
        _ => "Main palette",
    };

    public event EventHandler? DraftChanged;

    private void RefreshVisibleThemes()
    {
        VisibleThemes = ThemeSearch.Filter(Themes, ThemeFilter);
        OnPropertyChanged(nameof(VisibleThemes));
        OnPropertyChanged(nameof(NoMatchingThemes));
        OnPropertyChanged(nameof(SelectedSavedTheme));
    }

    public void SelectTheme(int index)
    {
        if (IsDirty || index == SelectedThemeIndex || index < 0 || index >= Themes.Count)
        {
            return;
        }

        LoadTheme(Themes[index]);
    }

    public void CreateTheme()
    {
        if (!CanAddTheme)
        {
            return;
        }

        var suffix = Themes.Count + 1;
        var name = $"Custom theme {suffix}";
        while (Themes.Any(theme => string.Equals(theme.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            name = $"Custom theme {++suffix}";
        }

        SelectedThemeIndex = -1;
        UpdateDraft(CreateTheme(name));
    }

    public void DuplicateTheme()
    {
        if (!CanAddTheme || _savedSelection is null)
        {
            return;
        }

        var name = UniqueName(_savedSelection.Name.Trim(), duplicate: true);
        SelectedThemeIndex = -1;
        UpdateDraft(_savedSelection with
        {
            Id = Guid.NewGuid().ToString("D"),
            Name = name,
        });
    }

    public Task<ThemeDefinition> ReadPackageAsync(string path) => _packages.ReadAsync(path);

    public Task ExportPackageAsync(string path, ThemeMetadata metadata) =>
        _packages.WriteAsync(path, _draft with { Metadata = metadata });

    public bool TryCreateWindows98Theme()
    {
        if (!CanAddTheme)
        {
            return false;
        }

        try
        {
            return TryImportTheme(_packages.ReadWindows98Theme());
        }
        catch (InvalidDataException ex)
        {
            SetStatus(ex.Message);
            return false;
        }
    }

    public bool TryImportTheme(ThemeDefinition theme)
    {
        if (!CanAddTheme || !_validator.ValidateTheme(theme).IsValid)
        {
            return false;
        }

        var name = UniqueName(theme.Name.Trim(), duplicate: false);

        // A package can come from another catalog or back from a previous export of this theme.
        SelectedThemeIndex = -1;
        UpdateDraft(theme with { Id = Guid.NewGuid().ToString("D"), Name = name });
        return true;
    }

    private string UniqueName(string baseName, bool duplicate)
    {
        for (var index = 1; ; index++)
        {
            var suffix = duplicate
                ? (index == 1 ? " copy" : $" copy {index}")
                : (index == 1 ? string.Empty : $" ({index})");
            var length = Math.Min(baseName.Length, ThemeDefinitionValidator.MaximumNameLength - suffix.Length);
            if (length > 0 && char.IsHighSurrogate(baseName[length - 1]))
            {
                length--;
            }

            var name = baseName[..length].TrimEnd() + suffix;
            if (!Themes.Any(theme => string.Equals(theme.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            {
                return name;
            }
        }
    }

    public bool TrySave()
    {
        if (!CanSave)
        {
            return false;
        }

        var themes = _catalogService.Catalog.Themes.ToList();
        var existing = themes.FindIndex(theme => string.Equals(theme.Id, _draft.Id, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            themes[existing] = _draft;
        }
        else
        {
            themes.Add(_draft);
        }

        var catalog = new ThemeCatalog
        {
            Themes = ImmutableList.CreateRange(themes),
        };

        if (!_catalogService.TrySave(catalog, out var errorMessage))
        {
            SetStatus(errorMessage ?? "The theme could not be saved.", isError: true);
            return false;
        }

        _savedSelection = _draft;
        _hasDraftChanges = false;
        ThemeFilter = string.Empty;
        Themes.Clear();
        foreach (var theme in catalog.Themes)
        {
            Themes.Add(theme);
        }

        SelectedThemeIndex = catalog.Themes.IndexOf(_draft);

        // Saving a source must never replace a mixed assignment on the other surfaces.
        if (ApplyAfterSave && !UseSeparateThemes && !IsMixed)
        {
            _settingsService.UpdateSettings(settings => settings.WithCustomTheme(VariantIndex == 1, _draft.Id));
        }

        SetStatus("Theme saved.");
        NotifyDraftChanged();
        NotifyActiveThemeChanged();
        return true;
    }

    public bool TryDeleteSelected()
    {
        if (_savedSelection is null || IsDirty)
        {
            return false;
        }

        var remaining = _catalogService.Catalog.Themes
            .Where(theme => !string.Equals(theme.Id, _savedSelection.Id, StringComparison.OrdinalIgnoreCase))
            .ToImmutableList();
        var catalog = new ThemeCatalog { Themes = remaining };
        if (!_catalogService.TrySave(catalog, out var errorMessage))
        {
            SetStatus(errorMessage ?? "The theme could not be deleted.", isError: true);
            return false;
        }

        var id = _savedSelection.Id;
        var settings = _settingsService.Settings;
        var light = settings.GetThemeSelection(false);
        var dark = settings.GetThemeSelection(true);
        if (light.Without(id) != light || dark.Without(id) != dark)
        {
            _settingsService.UpdateSettings(current => current
                .WithThemeSelection(false, current.GetThemeSelection(false).Without(id))
                .WithThemeSelection(true, current.GetThemeSelection(true).Without(id)));
        }

        ThemeFilter = string.Empty;
        Themes.Clear();
        foreach (var theme in remaining)
        {
            Themes.Add(theme);
        }

        LoadTheme(ActiveTheme ?? Themes.FirstOrDefault(), "Theme deleted.");
        NotifyActiveThemeChanged();
        return true;
    }

    public void CancelChanges()
    {
        LoadTheme(_savedSelection, "Draft discarded.");
    }

    public void ApplySelectedTheme()
    {
        if (!CanApply)
        {
            return;
        }

        _settingsService.UpdateSettings(settings => settings.WithCustomTheme(VariantIndex == 1, _draft.Id));
        SetStatus(string.Empty);
        RefreshActiveTheme();
    }

    public void UseBuiltInAppearance()
    {
        _settingsService.UpdateSettings(settings => settings.WithCustomTheme(VariantIndex == 1, null));
        SetStatus(string.Empty);
        RefreshActiveTheme();
    }

    public void RefreshActiveTheme()
    {
        // Appearance can append a saved mix while an unsaved draft is open.
        var catalog = _catalogService.Catalog.Themes;
        var previousCount = Themes.Count;
        for (var i = previousCount; i < catalog.Count; i++)
        {
            Themes.Add(catalog[i]);
        }

        if (previousCount != Themes.Count && ThemeFilter.Length > 0)
        {
            RefreshVisibleThemes();
        }

        NotifyCatalogChanged();
        NotifyActiveThemeChanged();
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(ShowApplyAfterSave));
        OnPropertyChanged(nameof(CanApply));
    }

    public void SetVariant(int index) => SetPreviewMode(Math.Clamp(index, 0, 1) + 1);

    public void SetPreviewMode(int index)
    {
        if (index is < 0 or > 2 || index == PreviewModeIndex)
        {
            return;
        }

        PreviewModeIndex = index;
        OnPropertyChanged(nameof(PreviewModeIndex));
        RefreshVariant();
    }

    public void UpdateSystemMode(bool dark)
    {
        if (IsSystemDark == dark)
        {
            return;
        }

        // Never move the editor to another set of properties underneath an unsaved edit.
        if (PreviewModeIndex == (int)UserTheme.Default && IsDirty)
        {
            PreviewModeIndex = VariantIndex + 1;
            OnPropertyChanged(nameof(PreviewModeIndex));
        }

        IsSystemDark = dark;
        OnPropertyChanged(nameof(IsSystemDark));
        if (PreviewModeIndex == (int)UserTheme.Default)
        {
            RefreshVariant();
        }
    }

    private void RefreshVariant()
    {
        OnPropertyChanged(nameof(VariantIndex));
        RefreshActiveTheme();
        NotifyCurrentSurfaceChanged();
    }

    public void SetSurface(int index)
    {
        SurfaceIndex = Math.Clamp(index, 0, 2);
        OnPropertyChanged(nameof(SurfaceIndex));
        OnPropertyChanged(nameof(SurfaceTitle));
        NotifyCurrentSurfaceChanged();
    }

    public void SetSemanticColor(ThemeSemanticRole role, ThemeSemanticColorDefinition? color)
    {
        if (color is { IsEmpty: true })
        {
            color = null;
        }

        var variant = VariantIndex == 0 ? _draft.Light : _draft.Dark;
        if (SemanticColors?.Get(role) == color)
        {
            return;
        }

        var colors = (SemanticColors ?? new ThemeSemanticColorsDefinition()).With(role, color);
        if (HasSurfaceStyle)
        {
            UpdateDraft(WithStyle(CurrentStyle with { SemanticColors = colors.IsEmpty ? null : colors }));
            return;
        }

        variant = variant with { SemanticColors = colors.IsEmpty ? null : colors };
        UpdateDraft(VariantIndex == 0 ? _draft with { Light = variant } : _draft with { Dark = variant });
    }

    public ThemeElementFontDefinition? GetElementFont(ThemeFontElement element) => CurrentFont?.GetElementFont(element);

    public void SetElementFont(ThemeFontElement element, ThemeElementFontDefinition? font)
    {
        if (SurfaceIndex == 1 && element is not (ThemeFontElement.ItemTitle or ThemeFontElement.ItemSubtitle))
        {
            return;
        }

        if (font is { IsEmpty: true })
        {
            font = null;
        }

        if (font != GetElementFont(element))
        {
            UpdateFont((CurrentFont ?? new ThemeFontDefinition()).WithElementFont(element, font));
        }
    }

    public void ResetFont() => UpdateFont(null);

    public void SetDockRegion(int index)
    {
        DockRegionIndex = Math.Clamp(index, 0, 4);
        OnPropertyChanged(nameof(DockRegionIndex));
        OnPropertyChanged(nameof(SurfaceTitle));
        NotifyCurrentSurfaceChanged();
    }

    private ThemeSelection ActiveSelection => VariantIndex == 1 ? DarkSelection : LightSelection;

    private string? ActiveThemeId => ActiveSelection.Palette;

    private ThemeDefinition? ActiveTheme => AssignedTheme(VariantIndex == 1);

    private ThemeDefinition? AssignedTheme(bool dark) =>
        _settingsService.Settings.GetCustomThemeId(dark) is { } id && _catalogService.TryGetTheme(id, out var theme) ? theme : null;

    private void RefreshBackgrounds()
    {
        var variant = VariantIndex == 0 ? _draft.Light : _draft.Dark;
        if (_inheritedBackground.BackgroundColor != variant.MainShell.BackgroundColor)
        {
            _inheritedBackground = new ThemeBackgroundDefinition { BackgroundColor = variant.MainShell.BackgroundColor };
        }

        var resetAdded = _layoutThemeId != _draft.Id || _layoutVariantIndex != VariantIndex;
        _layoutThemeId = _draft.Id;
        _layoutVariantIndex = VariantIndex;
        var target = (SurfaceIndex, DockRegionIndex);
        SurfaceBackground.Refresh(CurrentSurface, resetAdded || target != _backgroundTarget);
        _backgroundTarget = target;
        SearchBarBackground.Refresh(variant.SearchBarBackground ?? _inheritedBackground, resetAdded);
        FilterButtonBackground.Refresh(variant.FilterButtonBackground ?? _inheritedBackground, resetAdded);
        FilterPopupBackground.Refresh(variant.FilterPopupBackground ?? _inheritedBackground, resetAdded);
        ResultsBackground.Refresh(variant.ResultsBackground ?? _inheritedBackground, resetAdded);
        CommandBarBackground.Refresh(variant.CommandBarBackground ?? _inheritedBackground, resetAdded);
        DetailsBackground.Refresh(variant.DetailsBackground ?? _inheritedBackground, resetAdded);
        SearchBarBackground.Layout!.Refresh(variant.SearchBarLayout, resetAdded);
        FilterButtonBackground.Layout!.Refresh(variant.FilterButtonLayout, resetAdded);
        FilterPopupBackground.Layout!.Refresh(variant.FilterPopupLayout, resetAdded);
        ResultsBackground.Layout!.Refresh(variant.ResultsLayout, resetAdded);
        CommandBarBackground.Layout!.Refresh(variant.CommandBarLayout, resetAdded, variant.CommandBarMode);
        DetailsBackground.Layout!.Refresh(variant.DetailsLayout, resetAdded);
    }

    public ThemeFontDefinition? CurrentFont
    {
        get
        {
            var variant = VariantIndex == 0 ? _draft.Light : _draft.Dark;
            return SurfaceIndex switch
            {
                1 => variant.DockFont,
                2 => variant.FlyoutFont,
                _ => variant.PaletteFont,
            };
        }
    }

    private ThemeSurfaceDefinition CurrentSurface
    {
        get
        {
            var variant = VariantIndex == 0 ? _draft.Light : _draft.Dark;
            return SurfaceIndex switch
            {
                1 => DockRegionIndex switch
                {
                    1 => variant.DockAppearance.StartIsland,
                    2 => variant.DockAppearance.CenterIsland,
                    3 => variant.DockAppearance.EndIsland,
                    _ => variant.Dock,
                },
                2 => variant.DockFlyout,
                _ => variant.MainShell,
            };
        }
    }

    private ThemeDockAppearanceDefinition CurrentDockAppearance =>
        (VariantIndex == 0 ? _draft.Light : _draft.Dark).DockAppearance;

    private ThemeDockGeometryDefinition CurrentDockGeometry =>
        IsDockRegionSurface && !IsDockGeometryInherited ? CurrentSurface.IslandGeometry! : CurrentDockAppearance;

    private ThemeDockItemDefinition CurrentDockItems => CurrentDockAppearance.Items;

    private ThemeEdgeDefinition CurrentEdges
    {
        get
        {
            var border = CurrentSurface.BorderThickness;
            return CurrentSurface.Edges ?? new ThemeEdgeDefinition
            {
                Left = border,
                Top = border,
                Right = border,
                Bottom = border,
            };
        }
    }

    internal void UpdateBackground(ThemePaletteRegion region, ThemeBackgroundDefinition background)
    {
        if (region == ThemePaletteRegion.WholePalette && background is ThemeSurfaceDefinition surface)
        {
            UpdateSurface(surface);
            return;
        }

        var variant = VariantIndex == 0 ? _draft.Light : _draft.Dark;
        var panel = background is { Material: ThemeMaterialPreset.Inherit, ForegroundColor: null, ForegroundResource: null } ? null : background;
        variant = region switch
        {
            ThemePaletteRegion.SearchBar => variant with { SearchBarBackground = panel },
            ThemePaletteRegion.FilterButton => variant with { FilterButtonBackground = panel },
            ThemePaletteRegion.FilterPopup => variant with { FilterPopupBackground = panel },
            ThemePaletteRegion.Results => variant with { ResultsBackground = panel },
            ThemePaletteRegion.CommandBar => variant with { CommandBarBackground = panel },
            ThemePaletteRegion.Details => variant with { DetailsBackground = panel },
            _ => throw new InvalidOperationException(),
        };

        UpdateDraft(VariantIndex == 0 ? _draft with { Light = variant } : _draft with { Dark = variant });
    }

    internal void UpdatePanelLayout(ThemePaletteRegion region, ThemePanelLayoutDefinition? layout)
    {
        var variant = VariantIndex == 0 ? _draft.Light : _draft.Dark;
        variant = region switch
        {
            ThemePaletteRegion.SearchBar => variant with { SearchBarLayout = layout },
            ThemePaletteRegion.FilterButton => variant with { FilterButtonLayout = layout },
            ThemePaletteRegion.FilterPopup => variant with { FilterPopupLayout = layout },
            ThemePaletteRegion.Results => variant with { ResultsLayout = layout },
            ThemePaletteRegion.CommandBar => variant with { CommandBarLayout = layout },
            ThemePaletteRegion.Details => variant with { DetailsLayout = layout },
            _ => throw new InvalidOperationException(),
        };
        UpdateDraft(VariantIndex == 0 ? _draft with { Light = variant } : _draft with { Dark = variant });
    }

    private void UpdateFont(ThemeFontDefinition? font)
    {
        if (font is { IsEmpty: true })
        {
            font = null;
        }

        var variant = VariantIndex == 0 ? _draft.Light : _draft.Dark;
        variant = SurfaceIndex switch
        {
            1 => variant with { DockFont = font },
            2 => variant with { FlyoutFont = font },
            _ => variant with { PaletteFont = font },
        };
        UpdateDraft(VariantIndex == 0 ? _draft with { Light = variant } : _draft with { Dark = variant });
    }

    private void UpdateSurface(ThemeSurfaceDefinition surface)
    {
        var variant = VariantIndex == 0 ? _draft.Light : _draft.Dark;
        variant = SurfaceIndex switch
        {
            1 => DockRegionIndex switch
            {
                1 => variant with { DockAppearance = variant.DockAppearance with { StartIsland = surface } },
                2 => variant with { DockAppearance = variant.DockAppearance with { CenterIsland = surface } },
                3 => variant with { DockAppearance = variant.DockAppearance with { EndIsland = surface } },
                _ => variant with { Dock = surface },
            },
            2 => variant with { DockFlyout = surface },
            _ => variant with { MainShell = surface },
        };

        UpdateDraft(VariantIndex == 0 ? _draft with { Light = variant } : _draft with { Dark = variant });
    }

    private void UpdateEdge(ThemeEdgeDefinition edges)
    {
        // Hidden NumberBoxes can write back the uniform width when the selection changes.
        // Only the explicit switch should opt a surface into independent edges.
        if (UseCustomEdges)
        {
            UpdateSurface(CurrentSurface with { Edges = edges });
        }
    }

    private void UpdateDockAppearance(ThemeDockAppearanceDefinition appearance)
    {
        var variant = VariantIndex == 0 ? _draft.Light : _draft.Dark;
        variant = variant with { DockAppearance = appearance };
        UpdateDraft(VariantIndex == 0 ? _draft with { Light = variant } : _draft with { Dark = variant });
    }

    private void UpdateDockGeometry(ThemeDockGeometryDefinition geometry)
    {
        if (HasDockCustomPath)
        {
            return;
        }

        if (IsDockRegionSurface)
        {
            if (!IsDockGeometryInherited)
            {
                UpdateSurface(CurrentSurface with { IslandGeometry = geometry });
            }
        }
        else if (geometry is ThemeDockAppearanceDefinition appearance)
        {
            UpdateDockAppearance(appearance);
        }
    }

    private void UpdateDockItems(ThemeDockItemDefinition items)
    {
        UpdateDockAppearance(CurrentDockAppearance with { Items = items });
    }

    private ThemeDefinition WithStyle(ThemeSurfaceStyle style)
    {
        var variant = _draft.Variant(VariantIndex == 1).WithStyle(CurrentTarget, style);
        return VariantIndex == 0 ? _draft with { Light = variant } : _draft with { Dark = variant };
    }

    private void UpdateDraft(ThemeDefinition draft, bool synchronize = true)
    {
        if (_draft == draft)
        {
            return;
        }

        // An inherited built-in surface becomes editable on the first customization.
        var variant = draft.Variant(VariantIndex == 1);
        if (_draft.Id == draft.Id && variant != _draft.Variant(VariantIndex == 1) && variant.GetStyle(CurrentTarget) is { BuiltIn: true } style)
        {
            variant = variant.WithStyle(CurrentTarget, style with { BuiltIn = false });
            draft = VariantIndex == 0 ? draft with { Light = variant } : draft with { Dark = variant };
        }

        _draft = synchronize && _draft.Id == draft.Id ? SynchronizeVariants(draft) : draft;
        _hasDraftChanges = true;
        SetStatus(string.Empty);
        RefreshValidation();
        NotifyDraftChanged();
    }

    private void LoadTheme(ThemeDefinition? theme, string statusMessage = "")
    {
        _layoutThemeId = null;
        _draft = theme ?? CreateTheme("My Command Palette theme");
        _savedSelection = theme;
        if (theme is not null && !VisibleThemes.Contains(theme))
        {
            ThemeFilter = string.Empty;
        }

        _hasDraftChanges = false;
        SelectedThemeIndex = theme is null ? -1 : Themes.IndexOf(theme);
        RefreshValidation();
        SetStatus(statusMessage);
        NotifyDraftChanged();
    }

    private void SetStatus(string message, bool isError = false)
    {
        StatusMessage = message;
        IsStatusError = isError;
    }

    private void NotifyActiveThemeChanged()
    {
        OnPropertyChanged(nameof(UseSeparateThemes));
        OnPropertyChanged(nameof(LightSelection));
        OnPropertyChanged(nameof(DarkSelection));
        OnPropertyChanged(nameof(IsMixed));
        OnPropertyChanged(nameof(LightThemeName));
        OnPropertyChanged(nameof(DarkThemeName));
        OnPropertyChanged(nameof(HasActiveCustomTheme));
        OnPropertyChanged(nameof(ActiveThemeName));
    }

    private void RefreshValidation()
    {
        ValidationMessage = _validator.ValidateTheme(_draft).FirstError ?? string.Empty;
    }

    private void NotifyCurrentSurfaceChanged()
    {
        RefreshBackgrounds();
        OnPropertyChanged(nameof(HasSurfaceStyle));
        OnPropertyChanged(nameof(BasePresetIndex));
        OnPropertyChanged(nameof(ClassicControls));
        OnPropertyChanged(nameof(SemanticColors));
        OnPropertyChanged(nameof(CurrentFont));
        OnPropertyChanged(nameof(FontFamilyName));
        OnPropertyChanged(nameof(FontSize));
        OnPropertyChanged(nameof(FontWeight));
        OnPropertyChanged(nameof(HasCustomFont));
        OnPropertyChanged(nameof(CommandBarModeIndex));
        OnPropertyChanged(nameof(BorderResourceIndex));
        OnPropertyChanged(nameof(BorderColor));
        OnPropertyChanged(nameof(BorderThicknessIndex));
        OnPropertyChanged(nameof(ShapeIndex));
        OnPropertyChanged(nameof(UseCustomEdges));
        OnPropertyChanged(nameof(UseUniformBorder));
        OnPropertyChanged(nameof(BorderLeftThickness));
        OnPropertyChanged(nameof(BorderTopThickness));
        OnPropertyChanged(nameof(BorderRightThickness));
        OnPropertyChanged(nameof(BorderBottomThickness));
        OnPropertyChanged(nameof(BorderColorValue));
        OnPropertyChanged(nameof(UseDockLayout));
        OnPropertyChanged(nameof(AnimateDockChanges));
        OnPropertyChanged(nameof(DockLayoutIndex));
        OnPropertyChanged(nameof(DockContourIndex));
        if (!string.Equals(_lastNotifiedDockCustomPath, DockCustomPath, StringComparison.Ordinal))
        {
            _lastNotifiedDockCustomPath = DockCustomPath;
            OnPropertyChanged(nameof(DockCustomPath));
            OnPropertyChanged(nameof(HasDockCustomPath));
        }

        OnPropertyChanged(nameof(DockSlantIndex));
        OnPropertyChanged(nameof(DockSlantAngle));
        OnPropertyChanged(nameof(DockEdgeCornersIndex));
        OnPropertyChanged(nameof(DockOpenCornersIndex));
        OnPropertyChanged(nameof(DockEdgeStripThickness));
        OnPropertyChanged(nameof(DockDisplayEdgeBorderIndex));
        OnPropertyChanged(nameof(ShowDockGeometry));
        OnPropertyChanged(nameof(ShowDockIslandDefaults));
        OnPropertyChanged(nameof(ShowDockRegionHint));
        OnPropertyChanged(nameof(IsDockGeometryInherited));
        OnPropertyChanged(nameof(CanEditDockContour));
        OnPropertyChanged(nameof(CanEditDockGeometry));
        OnPropertyChanged(nameof(CanEditDockSlantAngle));
        OnPropertyChanged(nameof(ShowDockCornerSettings));
        OnPropertyChanged(nameof(ShowSurfaceShape));
        OnPropertyChanged(nameof(DockDensityIndex));
        OnPropertyChanged(nameof(DockIslandSpacing));
        OnPropertyChanged(nameof(IsDockItemRegion));
        OnPropertyChanged(nameof(IsDockRegionSurface));
        OnPropertyChanged(nameof(IsDockCanvasSurface));
        OnPropertyChanged(nameof(IsDockSurface));
        OnPropertyChanged(nameof(IsSurfaceInspectorVisible));
        OnPropertyChanged(nameof(CustomizeDockItems));
        OnPropertyChanged(nameof(DockItemBackground));
        OnPropertyChanged(nameof(DockItemBackgroundValue));
        OnPropertyChanged(nameof(DockItemPointerOver));
        OnPropertyChanged(nameof(DockItemPointerOverValue));
        OnPropertyChanged(nameof(DockItemPressed));
        OnPropertyChanged(nameof(DockItemPressedValue));
        OnPropertyChanged(nameof(DockItemBorder));
        OnPropertyChanged(nameof(DockItemBorderValue));
        OnPropertyChanged(nameof(DockItemBorderThickness));
        OnPropertyChanged(nameof(DockItemShapeIndex));
        OnPropertyChanged(nameof(DockItemHorizontalPadding));
        OnPropertyChanged(nameof(DockItemIconLabelSpacing));
        DraftChanged?.Invoke(this, EventArgs.Empty);
    }

    internal static string ValidBorderColor(string color) =>
        ThemeDefinitionValidator.TryParseColor(color) ? color : new ThemeSurfaceDefinition().BorderColor;

    internal static Color ParseColor(string value)
    {
        if (!ThemeDefinitionValidator.TryParseColor(value))
        {
            return Microsoft.UI.Colors.Transparent;
        }

        var argb = int.Parse(value.AsSpan(1), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        return Color.FromArgb(
            (byte)(argb >> 24),
            (byte)(argb >> 16),
            (byte)(argb >> 8),
            (byte)argb);
    }

    internal static string FormatColor(Color value)
    {
        return $"#{value.A:X2}{value.R:X2}{value.G:X2}{value.B:X2}";
    }

    private void NotifyCatalogChanged()
    {
        OnPropertyChanged(nameof(HasSavedThemes));
        OnPropertyChanged(nameof(IsCatalogEmpty));
        OnPropertyChanged(nameof(IsCatalogFull));
        OnPropertyChanged(nameof(CanAddTheme));
        OnPropertyChanged(nameof(CanDuplicateTheme));
    }

    private void NotifyDraftChanged()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Draft)));
        OnPropertyChanged(nameof(ThemeName));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanEditSelection));
        OnPropertyChanged(nameof(CanModifySavedSelection));
        NotifyCatalogChanged();
        OnPropertyChanged(nameof(CatalogError));
        OnPropertyChanged(nameof(HasCatalogError));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(ShowApplyAfterSave));
        OnPropertyChanged(nameof(IsDraftValid));
        OnPropertyChanged(nameof(ValidationMessage));
        OnPropertyChanged(nameof(HasValidationMessage));
        OnPropertyChanged(nameof(SelectedThemeIndex));
        OnPropertyChanged(nameof(SelectedSavedTheme));
        NotifyCurrentSurfaceChanged();
    }

    private static ThemeDefinition CreateTheme(string name)
    {
        return new ThemeDefinition
        {
            Id = Guid.NewGuid().ToString("D"),
            Name = name,
            BasePreset = ThemeBasePreset.Normal,
            Light = new ThemeVariantDefinition
            {
                MainShell = new ThemeSurfaceDefinition
                {
                    Material = ThemeMaterialPreset.Acrylic,
                    BackgroundColor = "#FFF5F5F5",
                    BorderColor = "#40000000",
                    MaterialOpacity = 78,
                },
                Dock = new ThemeSurfaceDefinition
                {
                    Material = ThemeMaterialPreset.Acrylic,
                    BackgroundColor = "#FFEEF3F8",
                    BorderColor = "#40000000",
                    MaterialOpacity = 82,
                },
                DockAppearance = CreateDockAppearance(isDark: false),
                DockFlyout = new ThemeSurfaceDefinition
                {
                    Material = ThemeMaterialPreset.Acrylic,
                    BackgroundColor = "#FFF8F8F8",
                    BorderColor = "#40000000",
                    MaterialOpacity = 88,
                    Shape = ThemeShapePreset.Rounded,
                },
            },
            Dark = new ThemeVariantDefinition
            {
                MainShell = new ThemeSurfaceDefinition
                {
                    Material = ThemeMaterialPreset.Acrylic,
                    BackgroundColor = "#FF202020",
                    BorderColor = "#40FFFFFF",
                    MaterialOpacity = 78,
                },
                Dock = new ThemeSurfaceDefinition
                {
                    Material = ThemeMaterialPreset.Acrylic,
                    BackgroundColor = "#FF20252B",
                    BorderColor = "#40FFFFFF",
                    MaterialOpacity = 82,
                },
                DockAppearance = CreateDockAppearance(isDark: true),
                DockFlyout = new ThemeSurfaceDefinition
                {
                    Material = ThemeMaterialPreset.Acrylic,
                    BackgroundColor = "#FF242424",
                    BorderColor = "#40FFFFFF",
                    MaterialOpacity = 88,
                    Shape = ThemeShapePreset.Rounded,
                },
            },
        };
    }

    private static ThemeDockAppearanceDefinition CreateDockAppearance(bool isDark)
    {
        var background = isDark ? "#E621252A" : "#E6F8FAFC";
        var centerBackground = isDark ? "#F0272C32" : "#F2FFFFFF";
        var border = isDark ? "#40FFFFFF" : "#26000000";
        return new ThemeDockAppearanceDefinition
        {
            Enabled = true,
            Layout = ThemeDockLayoutPreset.Islands,
            Density = ThemeDockDensityPreset.Standard,
            IslandSpacing = 8,
            StartIsland = new ThemeSurfaceDefinition
            {
                Material = ThemeMaterialPreset.Inherit,
                MaterialOpacity = 86,
                BackgroundColor = background,
                BorderColor = border,
                BorderThickness = 1,
                Shape = ThemeShapePreset.Rounded,
            },
            CenterIsland = new ThemeSurfaceDefinition
            {
                Material = ThemeMaterialPreset.Inherit,
                MaterialOpacity = 90,
                BackgroundColor = centerBackground,
                BorderColor = border,
                BorderThickness = 1,
                Shape = ThemeShapePreset.Rounded,
            },
            EndIsland = new ThemeSurfaceDefinition
            {
                Material = ThemeMaterialPreset.Inherit,
                MaterialOpacity = 86,
                BackgroundColor = background,
                BorderColor = border,
                BorderThickness = 1,
                Shape = ThemeShapePreset.Rounded,
            },
            Items = new ThemeDockItemDefinition
            {
                Enabled = true,
                BackgroundColor = "#00000000",
                PointerOverColor = isDark ? "#18FFFFFF" : "#22000000",
                PressedColor = isDark ? "#28FFFFFF" : "#16000000",
                BorderColor = "#00000000",
                BorderThickness = 0,
                Shape = ThemeShapePreset.Rounded,
                HorizontalPadding = 6,
                IconLabelSpacing = 8,
            },
        };
    }
}
