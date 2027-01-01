// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;

namespace Microsoft.CmdPal.UI.ViewModels;

public sealed partial class SavedThemePickerViewModel : ObservableObject, IDisposable
{
    private readonly ISettingsService _settingsService;
    private readonly IThemeCatalogService _catalogService;
    private readonly IThemeService _themeService;
    private ThemeCatalog _catalog;
    private bool _refreshing;
    private bool? _previewDark;
    private ThemeTarget _target;
    private (ThemeSelection Light, ThemeSelection Dark, bool Separate)? _undo;
    private (ThemeSelection Light, ThemeSelection Dark, bool Separate) _lastSelection;

    public string BuiltInName { get; }

    public string[] Names { get; private set; }

    private bool IsDark => _settingsService.Settings.Theme switch
    {
        UserTheme.Dark => true,
        UserTheme.Light => false,
        _ => _themeService.Current?.Theme == ElementTheme.Dark,
    };

    private bool IsDockDark => _settingsService.Settings.DockSettings.Theme switch
    {
        UserTheme.Dark => true,
        UserTheme.Light => false,
        _ => _themeService.CurrentDockTheme?.Theme == ElementTheme.Dark,
    };

    public string? ActiveThemeId => _settingsService.Settings.GetCustomThemeId(IsDark);

    public ThemeCatalog Catalog => _catalog;

    public bool CanSelect => _catalog.Themes.Count > 0 ||
        _settingsService.Settings.GetThemeSelection(false).HasCustomTheme ||
        _settingsService.Settings.GetThemeSelection(true).HasCustomTheme;

    public bool PreviewDark
    {
        get => _previewDark ?? (Target is ThemeTarget.Dock or ThemeTarget.Flyout ? IsDockDark : IsDark);
        set
        {
            // Only separate assignments can target a mode other than the one in use.
            if (UseSeparateThemes && _previewDark != value)
            {
                _previewDark = value;
                RefreshSelection();
            }
        }
    }

    public ThemeTarget Target
    {
        get => _target;
        set
        {
            if (SetProperty(ref _target, value))
            {
                OnPropertyChanged(nameof(PreviewDark));
                OnPropertyChanged(nameof(CanSaveMix));
                OnPropertyChanged(nameof(Selection));
            }
        }
    }

    // Shared themes follow the surface's color preference. Separate assignments edit a specific variant.
    public bool? BuilderDark => UseSeparateThemes ? PreviewDark :
        (Target is ThemeTarget.Dock or ThemeTarget.Flyout ? _settingsService.Settings.DockSettings.Theme : _settingsService.Settings.Theme) switch
        {
            UserTheme.Light => false,
            UserTheme.Dark => true,
            _ => null,
        };

    public ThemeSelection Selection => GetSelection(PreviewDark);

    public ThemeSelection GetSelection(bool dark) => _settingsService.Settings.GetThemeSelection(dark);

    public bool CanUndo => _undo.HasValue;

    public bool CanSaveMix => _catalogService.LoadError is null && _catalog.Themes.Count < ThemeDefinitionValidator.MaximumThemes && Selection.IsMixed;

    // Keep the sources of the current mix visible even in a long library.
    // The gallery holds this ordering steady while the user tries other tiles.
    public IEnumerable<ThemeDefinition> GetGalleryThemes()
    {
        var selection = Selection;
        var sources = new HashSet<string?>(StringComparer.OrdinalIgnoreCase) { selection.Palette, selection.Dock, selection.Flyout };
        return _catalog.Themes.Reverse().OrderByDescending(theme => sources.Contains(theme.Id));
    }

    public bool HasPinnedMode => _settingsService.Settings.Theme != UserTheme.Default || _settingsService.Settings.DockSettings.Theme != UserTheme.Default;

    public bool UseSeparateThemes
    {
        get => _settingsService.Settings.UseSeparateThemes;
        set
        {
            if (!_refreshing && value != UseSeparateThemes)
            {
                var dark = PreviewDark;
                Change(settings => settings.WithSeparateThemes(value, dark));
            }
        }
    }

    public string? Warning => _themeService.ThemeWarning ?? _catalogService.LoadError;

    public bool HasWarning => !string.IsNullOrWhiteSpace(Warning);

    public int SelectedIndex
    {
        get => GetIndex(ActiveThemeId);
        set
        {
            if (!UseSeparateThemes)
            {
                SelectTheme(value, dark: false);
            }
        }
    }

    public int LightSelectedIndex
    {
        get => GetIndex(_settingsService.Settings.GetCustomThemeId(dark: false));
        set
        {
            if (UseSeparateThemes)
            {
                SelectTheme(value, dark: false);
            }
        }
    }

    public int DarkSelectedIndex
    {
        get => GetIndex(_settingsService.Settings.GetCustomThemeId(dark: true));
        set
        {
            if (UseSeparateThemes)
            {
                SelectTheme(value, dark: true);
            }
        }
    }

    public SavedThemePickerViewModel(
        ISettingsService settingsService,
        IThemeCatalogService catalogService,
        IThemeService themeService,
        string builtInName)
    {
        _settingsService = settingsService;
        _catalogService = catalogService;
        _themeService = themeService;
        BuiltInName = builtInName;
        _catalog = catalogService.Catalog;
        Names = GetNames();
        _lastSelection = ReadSelection();
        _themeService.ThemeChanged += ThemeService_ThemeChanged;
    }

    public void Dispose() => _themeService.ThemeChanged -= ThemeService_ThemeChanged;

    public bool IsSelected(string? id) =>
        (Target != ThemeTarget.All || !Selection.IsMixed) &&
        string.Equals(Selection.Get(Target), id, StringComparison.OrdinalIgnoreCase);

    public void Apply(string? id)
    {
        if (IsSelected(id) || (id is not null && !_catalogService.TryGetTheme(id, out _)))
        {
            return;
        }

        var target = Target;
        var dark = PreviewDark;
        Change(settings => settings.WithThemeSelection(dark, settings.GetThemeSelection(dark).With(target, id)));
    }

    public void Undo()
    {
        if (_undo is { } before && _lastSelection == ReadSelection())
        {
            _settingsService.UpdateSettings(settings => settings
                .WithSeparateThemes(before.Separate, false)
                .WithThemeSelection(false, before.Light)
                .WithThemeSelection(true, before.Dark));
        }

        _undo = null;
        RefreshSelection();
    }

    public bool TrySaveMix(string name, out string? error)
    {
        error = null;
        if (!CanSaveMix || string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl))
        {
            return false;
        }

        var settings = _settingsService.Settings;
        var catalog = _catalogService.Catalog;
        var missing = false;
        ThemeDefinition? Find(string id)
        {
            var theme = catalog.Themes.Find(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
            missing |= theme is null;
            return theme;
        }

        var light = ThemeComposition.Resolve(settings.GetThemeSelection(false), Find);
        var dark = ThemeComposition.Resolve(settings.GetThemeSelection(true), Find);
        if (missing)
        {
            error = Warning;
            return false;
        }

        var copy = ThemeComposition.CreateCopy(name, light, dark);
        if (!_catalogService.TrySave(catalog with { Themes = catalog.Themes.Add(copy) }, out error))
        {
            return false;
        }

        RefreshSelection();
        return true;
    }

    private (ThemeSelection Light, ThemeSelection Dark, bool Separate) ReadSelection()
    {
        var settings = _settingsService.Settings;
        return (settings.GetThemeSelection(false), settings.GetThemeSelection(true), settings.UseSeparateThemes);
    }

    private void Change(Func<SettingsModel, SettingsModel> update)
    {
        var before = ReadSelection();
        _settingsService.UpdateSettings(update);
        _lastSelection = ReadSelection();
        _undo = before;
        RefreshSelection();
    }

    [RelayCommand]
    private void FollowWindows()
    {
        _settingsService.UpdateSettings(settings => settings with
        {
            Theme = UserTheme.Default,
            DockSettings = settings.DockSettings with { Theme = UserTheme.Default },
        });
        OnPropertyChanged(nameof(HasPinnedMode));
    }

    private int GetIndex(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return 0;
        }

        var index = _catalog.Themes.FindIndex(theme => string.Equals(theme.Id, id, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? -1 : index + 1;
    }

    private void SelectTheme(int index, bool dark)
    {
        if (_refreshing || index < 0 || index > _catalog.Themes.Count || index == GetIndex(_settingsService.Settings.GetCustomThemeId(dark)))
        {
            return;
        }

        var id = index == 0 ? null : _catalog.Themes[index - 1].Id;
        if (id is null || _catalogService.TryGetTheme(id, out _))
        {
            _settingsService.UpdateSettings(settings => settings.WithCustomTheme(dark, id));
        }
    }

    private string[] GetNames() => [BuiltInName, .. _catalog.Themes.Select(theme => theme.Name)];

    private void ThemeService_ThemeChanged(object? sender, ThemeChangedEventArgs e)
    {
        // The theme service coalesces catalog edits and settings changes onto the UI thread.
        RefreshSelection();
        OnPropertyChanged(nameof(HasPinnedMode));
        OnPropertyChanged(nameof(Warning));
        OnPropertyChanged(nameof(HasWarning));
    }

    private void RefreshSelection()
    {
        // Changing ItemsSource resets selection. Avoid writing transient values back to either mode.
        _refreshing = true;
        try
        {
            var catalog = _catalogService.Catalog;
            if (!ReferenceEquals(_catalog, catalog))
            {
                _catalog = catalog;
                Names = GetNames();
                OnPropertyChanged(nameof(Names));
                OnPropertyChanged(nameof(Catalog));
                _undo = null;
            }

            var current = ReadSelection();
            if (!current.Separate)
            {
                _previewDark = null;
            }

            if (_lastSelection != current)
            {
                _undo = null;
                _lastSelection = current;
            }

            OnPropertyChanged(nameof(UseSeparateThemes));
            OnPropertyChanged(nameof(SelectedIndex));
            OnPropertyChanged(nameof(LightSelectedIndex));
            OnPropertyChanged(nameof(DarkSelectedIndex));
            OnPropertyChanged(nameof(ActiveThemeId));
            OnPropertyChanged(nameof(PreviewDark));
            OnPropertyChanged(nameof(CanSelect));
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanSaveMix));
            OnPropertyChanged(nameof(Selection));
        }
        finally
        {
            _refreshing = false;
        }
    }
}
