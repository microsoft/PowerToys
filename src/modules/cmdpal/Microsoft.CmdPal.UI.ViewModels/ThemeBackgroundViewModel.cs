// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Windows.UI;

namespace Microsoft.CmdPal.UI.ViewModels;

public sealed partial class ThemeBackgroundViewModel : ObservableObject
{
    private readonly ThemeBuilderViewModel _owner;
    private ThemeBackgroundDefinition _background = new();
    private bool _foregroundAdded;

    internal ThemeBackgroundViewModel(ThemeBuilderViewModel owner, ThemePaletteRegion region)
    {
        _owner = owner;
        Region = region;
        Layout = region == ThemePaletteRegion.WholePalette ? null : new ThemePanelLayoutViewModel(owner, region);
        if (Layout is { HasSpacing: true })
        {
            Layout.Margin.PropertyChanged += InsetPropertyChanged;
            Layout.Padding.PropertyChanged += InsetPropertyChanged;
        }
    }

    public ThemePaletteRegion Region { get; }

    public ThemePanelLayoutViewModel? Layout { get; }

    public ObservableCollection<Color> Swatches => _owner.Swatches;

    public ThemeBackgroundDefinition Background => _background;

    public bool IsForegroundVisible => _foregroundAdded || ForegroundModeIndex != 0;

    public bool HasMoreProperties => !IsForegroundVisible ||
        (Layout is { HasSpacing: true } && (!Layout.Margin.IsVisible || !Layout.Padding.IsVisible));

    [ObservableProperty]
    public partial bool HasLowContrast { get; set; }

    public int ForegroundModeIndex
    {
        get => _background.ForegroundResource is not null ? 2 : _background.ForegroundColor is not null ? 1 : 0;
        set
        {
            if (value is >= 0 and <= 2 && value != ForegroundModeIndex)
            {
                _owner.UpdateBackground(Region, _background with
                {
                    ForegroundColor = value == 1 ? ForegroundColor : null,
                    ForegroundResource = value == 2 ? ThemeBrushResources.Foregrounds[0] : null,
                });
            }
        }
    }

    public string ForegroundColor
    {
        get => _background.ForegroundColor ?? (_owner.VariantIndex == 0 ? "#FF000000" : "#FFFFFFFF");
        set
        {
            if (_background.ForegroundColor is not null && value != ForegroundColor)
            {
                _owner.UpdateBackground(Region, _background with { ForegroundColor = value });
            }
        }
    }

    public Color ForegroundColorValue
    {
        get => ThemeBuilderViewModel.ParseColor(ForegroundColor);
        set => ForegroundColor = ThemeBuilderViewModel.FormatColor(value);
    }

    public int ForegroundResourceIndex
    {
        get => _background.ForegroundResource is { } key ? ThemeBrushResources.Foregrounds.IndexOf(key) : 0;
        set
        {
            if (_background.ForegroundResource is not null && value >= 0 && value < ThemeBrushResources.Foregrounds.Length && value != ForegroundResourceIndex)
            {
                _owner.UpdateBackground(Region, _background with { ForegroundResource = ThemeBrushResources.Foregrounds[value] });
            }
        }
    }

    public int MaterialIndex
    {
        get => (int)_background.Material;
        set
        {
            var material = (ThemeMaterialPreset)value;
            if (material == _background.Material || !Enum.IsDefined(material))
            {
                return;
            }

            // An unfinished hex entry must not block saving once its editor is hidden.
            var hidesColor = material is ThemeMaterialPreset.Resource or ThemeMaterialPreset.Inherit or ThemeMaterialPreset.Transparent;
            _owner.UpdateBackground(Region, _background with
            {
                Material = material,
                BackgroundColor = hidesColor && !ThemeDefinitionValidator.TryParseColor(BackgroundColor)
                    ? new ThemeBackgroundDefinition().BackgroundColor
                    : BackgroundColor,
                BrushResource = material == ThemeMaterialPreset.Resource ? ThemeBrushResources.PrimaryLayer : null,
                GradientEndColor = material == ThemeMaterialPreset.LinearGradient ? GradientEndColor : null,
                GradientAngle = 0,
            });
        }
    }

    public int BrushResourceIndex
    {
        get => _background.BrushResource is { } key ? ThemeBrushResources.Fills.IndexOf(key) : 0;
        set
        {
            if (_background.Material == ThemeMaterialPreset.Resource && value >= 0 && value < ThemeBrushResources.Fills.Length)
            {
                _owner.UpdateBackground(Region, _background with { BrushResource = ThemeBrushResources.Fills[value] });
            }
        }
    }

    public string GradientEndColor
    {
        get => _background.GradientEndColor ?? (_owner.VariantIndex == 0 ? "#FFC8DFFA" : "#FF284968");
        set
        {
            if (_background.Material == ThemeMaterialPreset.LinearGradient)
            {
                _owner.UpdateBackground(Region, _background with { GradientEndColor = value });
            }
        }
    }

    public Color GradientEndColorValue
    {
        get => ThemeBuilderViewModel.ParseColor(GradientEndColor);
        set => GradientEndColor = ThemeBuilderViewModel.FormatColor(value);
    }

    public int GradientAngle
    {
        get => _background.GradientAngle;
        set
        {
            if (_background.Material == ThemeMaterialPreset.LinearGradient)
            {
                _owner.UpdateBackground(Region, _background with { GradientAngle = Math.Clamp(value, 0, 360) });
            }
        }
    }

    public string BackgroundColor
    {
        get => _background.BackgroundColor;
        set => _owner.UpdateBackground(Region, _background with { BackgroundColor = value });
    }

    public Color BackgroundColorValue
    {
        get => ThemeBuilderViewModel.ParseColor(BackgroundColor);
        set => BackgroundColor = ThemeBuilderViewModel.FormatColor(value);
    }

    public double MaterialOpacity
    {
        get => _background.MaterialOpacity;
        set => _owner.UpdateBackground(Region, _background with { MaterialOpacity = (int)Math.Round(Math.Clamp(value, 0, 100)) });
    }

    private void InsetPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ThemeInsetsViewModel.IsVisible))
        {
            OnPropertyChanged(nameof(HasMoreProperties));
        }
    }

    [RelayCommand]
    private void AddForeground() => SetForegroundAdded(true);

    [RelayCommand]
    private void ResetForeground()
    {
        SetForegroundAdded(false);
        ForegroundModeIndex = 0;
    }

    private void SetForegroundAdded(bool added)
    {
        var wasVisible = IsForegroundVisible;
        _foregroundAdded = added;
        if (wasVisible != IsForegroundVisible)
        {
            OnPropertyChanged(nameof(IsForegroundVisible));
            OnPropertyChanged(nameof(HasMoreProperties));
        }
    }

    internal void Refresh(ThemeBackgroundDefinition background, bool resetAdded)
    {
        if (resetAdded)
        {
            SetForegroundAdded(false);
        }

        if (ReferenceEquals(_background, background))
        {
            return;
        }

        var previous = _background;
        var previousMode = ForegroundModeIndex;
        var wasVisible = IsForegroundVisible;
        _background = background;
        OnPropertyChanged(nameof(Background));
        if (previousMode != ForegroundModeIndex)
        {
            OnPropertyChanged(nameof(ForegroundModeIndex));
        }

        if (previous.ForegroundColor != _background.ForegroundColor)
        {
            OnPropertyChanged(nameof(ForegroundColor));
            OnPropertyChanged(nameof(ForegroundColorValue));
        }

        if (previous.ForegroundResource != _background.ForegroundResource)
        {
            OnPropertyChanged(nameof(ForegroundResourceIndex));
        }

        if (wasVisible != IsForegroundVisible)
        {
            OnPropertyChanged(nameof(IsForegroundVisible));
            OnPropertyChanged(nameof(HasMoreProperties));
        }

        if (previous.Material != _background.Material)
        {
            OnPropertyChanged(nameof(MaterialIndex));
        }

        if (previous.BrushResource != _background.BrushResource)
        {
            OnPropertyChanged(nameof(BrushResourceIndex));
        }

        if (previous.GradientEndColor != _background.GradientEndColor)
        {
            OnPropertyChanged(nameof(GradientEndColor));
            OnPropertyChanged(nameof(GradientEndColorValue));
        }

        if (previous.GradientAngle != _background.GradientAngle)
        {
            OnPropertyChanged(nameof(GradientAngle));
        }

        if (previous.BackgroundColor != _background.BackgroundColor)
        {
            OnPropertyChanged(nameof(BackgroundColor));
            OnPropertyChanged(nameof(BackgroundColorValue));
        }

        if (previous.MaterialOpacity != _background.MaterialOpacity)
        {
            OnPropertyChanged(nameof(MaterialOpacity));
        }
    }
}
