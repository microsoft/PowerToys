// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Windows.UI;

namespace Microsoft.CmdPal.UI.ViewModels;

public sealed partial class ThemePanelLayoutViewModel : ObservableObject
{
    private static readonly ThemePanelLayoutDefinition Empty = new();
    private static readonly ThemeEdgeDefinition Zero = new();
    private static readonly ThemeEdgeDefinition DetailsMargin = ThemeEdgeDefinition.Uniform(4);
    private static readonly ThemeEdgeDefinition DetailsPadding = ThemeEdgeDefinition.Uniform(16);
    private static readonly ThemeEdgeDefinition SearchPadding = new() { Top = 12, Bottom = 12 };
    private static readonly ThemeEdgeDefinition BarPadding = ThemeEdgeDefinition.Uniform(4);
    private static readonly ThemeEdgeDefinition FloatingPadding = new() { Left = 8, Top = 4, Right = 8, Bottom = 8 };
    private readonly ThemeBuilderViewModel _owner;
    private ThemePanelLayoutDefinition _layout = Empty;

    internal ThemePanelLayoutViewModel(ThemeBuilderViewModel owner, ThemePaletteRegion region)
    {
        _owner = owner;
        Region = region;
        var maximumSpacing = HasSpacing ? ThemePanelLayoutDefinition.MaximumSpacing : 0;
        Margin = new(region, nameof(Margin), maximumSpacing, value => Update(_layout with { Margin = value }));
        Padding = new(region, nameof(Padding), maximumSpacing, value => Update(_layout with { Padding = value }));
        Edges = new(region, nameof(Edges), 4, UpdateEdges);
    }

    public ThemePaletteRegion Region { get; }

    public ThemeInsetsViewModel Margin { get; }

    public ThemeInsetsViewModel Padding { get; }

    public ThemeInsetsViewModel Edges { get; }

    public bool HasBorder => Region != ThemePaletteRegion.Results;

    public bool HasEdges => Region == ThemePaletteRegion.Details;

    public bool HasSpacing => Region is not (ThemePaletteRegion.FilterButton or ThemePaletteRegion.FilterPopup);

    public ObservableCollection<Color> Swatches => _owner.Swatches;

    public int BorderModeIndex
    {
        get => _layout.Border switch
        {
            null => 0,
            { Thickness: 0, Edges: null } => 1,
            _ => 2,
        };
        set
        {
            if (value != BorderModeIndex && HasBorder && value is >= 0 and <= 2)
            {
                UpdateBorder(value switch
                {
                    0 => null,
                    1 => new ThemePanelBorderDefinition { Thickness = 0 },
                    _ => new ThemePanelBorderDefinition
                    {
                        Color = ThemeBuilderViewModel.ValidBorderColor(_owner.PaletteSurface.BorderColor),
                        BorderResource = _owner.PaletteSurface.BorderResource,
                    },
                });
            }
        }
    }

    public bool IsCustomBorder => BorderModeIndex == 2;

    public int BorderResourceIndex
    {
        get => Border.BorderResource is { } key ? ThemeBrushResources.Strokes.IndexOf(key) + 1 : 0;
        set
        {
            if (value != BorderResourceIndex && value >= 0 && value <= ThemeBrushResources.Strokes.Length)
            {
                UpdateCustomBorder(Border with
                {
                    BorderResource = value == 0 ? null : ThemeBrushResources.Strokes[value - 1],
                    Color = ThemeBuilderViewModel.ValidBorderColor(BorderColor),
                });
            }
        }
    }

    public string BorderColor
    {
        get => Border.Color;
        set => UpdateCustomBorder(Border with { Color = value });
    }

    public Color BorderColorValue
    {
        get => ThemeBuilderViewModel.ParseColor(BorderColor);
        set => BorderColor = ThemeBuilderViewModel.FormatColor(value);
    }

    public int BorderThickness
    {
        get => Math.Max(1, Border.Thickness);
        set => UpdateCustomBorder(Border with { Thickness = Math.Clamp(value, 1, 4) });
    }

    public bool UseCustomEdges
    {
        get => Border.Edges is not null;
        set
        {
            if (HasEdges && value != UseCustomEdges)
            {
                UpdateCustomBorder(Border with { Edges = value ? ThemeEdgeDefinition.Uniform(Border.Thickness) : null });
            }
        }
    }

    private ThemePanelBorderDefinition Border => _layout.Border ?? DefaultBorder;

    private static ThemePanelBorderDefinition DefaultBorder { get; } = new();

    internal void Refresh(ThemePanelLayoutDefinition? layout, bool resetAdded, ThemeCommandBarMode commandBarMode = ThemeCommandBarMode.Standard)
    {
        var previous = _layout.Border;
        _layout = layout ?? Empty;
        Margin.Refresh(_layout.Margin, Region == ThemePaletteRegion.Details ? DetailsMargin : Zero, resetAdded);
        var defaultPadding = Region switch
        {
            ThemePaletteRegion.SearchBar => SearchPadding,
            ThemePaletteRegion.CommandBar => commandBarMode == ThemeCommandBarMode.Floating ? FloatingPadding : BarPadding,
            ThemePaletteRegion.Details => DetailsPadding,
            _ => Zero,
        };
        Padding.Refresh(_layout.Padding, defaultPadding, resetAdded);

        if (previous != _layout.Border)
        {
            Edges.Refresh(Border.Edges, ThemeEdgeDefinition.Uniform(Border.Thickness), resetAdded);
            OnPropertyChanged(nameof(BorderModeIndex));
            OnPropertyChanged(nameof(IsCustomBorder));
            OnPropertyChanged(nameof(BorderResourceIndex));
            OnPropertyChanged(nameof(BorderColor));
            OnPropertyChanged(nameof(BorderColorValue));
            OnPropertyChanged(nameof(BorderThickness));
            OnPropertyChanged(nameof(UseCustomEdges));
        }
    }

    private void UpdateEdges(ThemeEdgeDefinition? edges)
    {
        if (UseCustomEdges)
        {
            UpdateCustomBorder(Border with { Edges = edges ?? ThemeEdgeDefinition.Uniform(Border.Thickness) });
        }
    }

    private void UpdateCustomBorder(ThemePanelBorderDefinition border)
    {
        // A two-way NumberBox can write its minimum back as the custom controls collapse.
        if (IsCustomBorder && border != _layout.Border)
        {
            UpdateBorder(border);
        }
    }

    private void UpdateBorder(ThemePanelBorderDefinition? border) => Update(_layout with { Border = border });

    private void Update(ThemePanelLayoutDefinition layout) => _owner.UpdatePanelLayout(Region, layout == Empty ? null : layout);
}
