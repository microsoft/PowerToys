// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.CmdPal.UI.ViewModels.Settings;

namespace Microsoft.CmdPal.UI.ViewModels;

public sealed partial class ThemeInsetsViewModel : ObservableObject
{
    private readonly Action<ThemeEdgeDefinition?> _update;
    private ThemeEdgeDefinition _defaults = new();
    private ThemeEdgeDefinition _value = new();
    private bool _added;

    internal ThemeInsetsViewModel(ThemePaletteRegion region, string property, int maximum, Action<ThemeEdgeDefinition?> update)
    {
        Region = region;
        Property = property;
        Maximum = maximum;
        _update = update;
    }

    public ThemePaletteRegion Region { get; }

    public string Property { get; }

    public int Maximum { get; }

    public bool IsVisible => _added || _value != _defaults;

    public int Left
    {
        get => _value.Left;
        set => Set(_value with { Left = Math.Clamp(value, 0, Maximum) });
    }

    public int Top
    {
        get => _value.Top;
        set => Set(_value with { Top = Math.Clamp(value, 0, Maximum) });
    }

    public int Right
    {
        get => _value.Right;
        set => Set(_value with { Right = Math.Clamp(value, 0, Maximum) });
    }

    public int Bottom
    {
        get => _value.Bottom;
        set => Set(_value with { Bottom = Math.Clamp(value, 0, Maximum) });
    }

    internal void Refresh(ThemeEdgeDefinition? value, ThemeEdgeDefinition defaults, bool resetAdded)
    {
        var wasVisible = IsVisible;
        var previous = _value;
        _defaults = defaults;
        _value = value ?? defaults;
        if (resetAdded)
        {
            _added = false;
        }

        if (previous != _value)
        {
            OnPropertyChanged(nameof(Left));
            OnPropertyChanged(nameof(Top));
            OnPropertyChanged(nameof(Right));
            OnPropertyChanged(nameof(Bottom));
        }

        if (wasVisible != IsVisible)
        {
            OnPropertyChanged(nameof(IsVisible));
        }
    }

    [RelayCommand]
    private void Show()
    {
        _added = true;
        OnPropertyChanged(nameof(IsVisible));
    }

    [RelayCommand]
    private void Reset()
    {
        _added = false;
        _update(null);
        OnPropertyChanged(nameof(IsVisible));
    }

    private void Set(ThemeEdgeDefinition value)
    {
        if (value != _value)
        {
            _update(value == _defaults ? null : value);
        }
    }
}
