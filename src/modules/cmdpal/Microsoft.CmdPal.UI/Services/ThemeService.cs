// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.WinUI;
using ManagedCommon;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI.ViewManagement;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;

namespace Microsoft.CmdPal.UI.Services;

/// <summary>
/// ThemeService is a hub that translates user settings and system preferences into concrete
/// theme resources and notifies listeners of changes.
/// </summary>
internal sealed partial class ThemeService : IThemeService, IDisposable
{
    private static readonly TimeSpan ReloadDebounceInterval = TimeSpan.FromMilliseconds(500);

    private readonly UISettings _uiSettings;
    private readonly AccessibilitySettings _accessibilitySettings;
    private readonly ISettingsService _settingsService;
    private readonly IThemeCatalogService _themeCatalogService;
    private readonly ThemeResourceCompiler _themeResourceCompiler;

    private readonly ResourceSwapper _resourceSwapper;
    private readonly NormalThemeProvider _normalThemeProvider;
    private readonly ColorfulThemeProvider _colorfulThemeProvider;

    private DispatcherQueue? _dispatcherQueue;
    private DispatcherQueueTimer? _dispatcherQueueTimer;
    private bool _isInitialized;
    private int _reloadVersion;
    private volatile bool _disposed;
    private InternalThemeState _currentState;
    private DockThemeSnapshot _currentDockState;

    public event EventHandler<ThemeChangedEventArgs>? ThemeChanged;

    public event Func<DockThemeSnapshot, Task>? DockThemeChanging;

    public ThemeSnapshot Current => Volatile.Read(ref _currentState).Snapshot;

    public DockThemeSnapshot CurrentDockTheme => Volatile.Read(ref _currentDockState);

    public string? ThemeWarning { get; private set; }

    public bool IsSystemDark { get; private set; }

    /// <summary>
    /// Initializes the theme service. Must be called after the application window is activated and on UI thread.
    /// </summary>
    public void Initialize()
    {
        if (_isInitialized || _disposed)
        {
            return;
        }

        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        if (_dispatcherQueue is null)
        {
            throw new InvalidOperationException("Failed to get DispatcherQueue for the current thread. Ensure Initialize is called on the UI thread after window activation.");
        }

        _dispatcherQueueTimer = _dispatcherQueue.CreateTimer();

        _resourceSwapper.Initialize();
        _isInitialized = true;
        Reload();
    }

    private async void Reload()
    {
        if (!_isInitialized || _disposed)
        {
            return;
        }

        // Use the same Windows mode and settings snapshot for every surface in this refresh.
        var settings = _settingsService.Settings;
        var dockSettings = settings.DockSettings;
        IsSystemDark = _uiSettings.GetColorValue(UIColorType.Background).CalculateBrightness() < 0.5;
        var effectiveTheme = ThemeResourceCompiler.ResolveMode(settings.Theme, IsSystemDark);
        var dockEffectiveTheme = ThemeResourceCompiler.ResolveMode(dockSettings.Theme, IsSystemDark);
        var (light, dark, preparedResources) = PrepareThemes(settings);
        var preparedTheme = effectiveTheme == ElementTheme.Dark ? dark : light;
        var dockTheme = dockEffectiveTheme == ElementTheme.Dark ? dark : light;
        var paletteStyle = preparedTheme?.GetStyle(effectiveTheme == ElementTheme.Dark, ThemeTarget.Palette);
        var dockStyle = dockTheme?.GetStyle(dockEffectiveTheme == ElementTheme.Dark, ThemeTarget.Dock);
        var flyoutStyle = dockTheme?.GetStyle(dockEffectiveTheme == ElementTheme.Dark, ThemeTarget.Flyout);

        var accent = _uiSettings.GetColorValue(UIColorType.Accent);
        var imageSource = settings.ColorizationMode == ColorizationMode.Image
            ? LoadImageSafe(settings.BackgroundImagePath)
            : null;
        var context = ThemeContext.ForPalette(settings, effectiveTheme, paletteStyle, accent, imageSource);
        var provider = GetProvider(context);
        var tint = context.Tint;
        var effectiveColorIntensity = context.ColorIntensity.GetValueOrDefault();
        var backdrop = provider.GetBackdropParameters(context);
        var customVariant = preparedTheme is null
            ? null
            : effectiveTheme == ElementTheme.Dark ? preparedTheme.Dark : preparedTheme.Light;
        var materialResolution = customVariant is null
            ? new ThemeMaterialResolution(ThemeMaterialPreset.Inherit, backdrop, false)
            : ThemeMaterialResolver.Resolve(customVariant.MainShell, backdrop);
        if (materialResolution.IsExplicit)
        {
            backdrop = materialResolution.Backdrop;
            tint = backdrop.TintColor;
            imageSource = null;
        }

        var blur = settings.BackgroundImageBlurAmount;
        var brightness = settings.BackgroundImageBrightness;

        // Create public snapshot (no provider!)
        var hasColorization = effectiveColorIntensity > 0
            && settings.ColorizationMode is ColorizationMode.CustomColor or ColorizationMode.WindowsAccentColor or ColorizationMode.Image;

        var isDark = effectiveTheme == ElementTheme.Dark;
        var brushes = paletteStyle is null ? null : new ThemeBrushResolver(paletteStyle.BasePreset, isDark, isEmbeddedPreview: false);
        var filters = customVariant is null || brushes is null || paletteStyle is not { BuiltIn: false }
            ? default
            : ThemeMaterialResolver.ResolveFilters(customVariant, isDark, brushes);
        var snapshot = new ThemeSnapshot
        {
            FilterButton = filters.Button,
            FilterPopup = filters.Popup,
            ClassicControls = paletteStyle?.ClassicControls == true,
            SemanticColors = paletteStyle?.SemanticColors,
            PaletteFont = customVariant?.PaletteFont,
            PaletteTextColors = customVariant is null || paletteStyle is null || brushes is null
                ? default
                : ThemeMaterialResolver.GetPaletteTextColors(customVariant, paletteStyle, isDark, brushes),
            Material = materialResolution.Material,
            Tint = tint,
            TintIntensity = effectiveColorIntensity / 100f,
            Theme = effectiveTheme,
            BackgroundImageSource = imageSource,
            BackgroundImageStretch = context.BackgroundImageStretch,
            BackgroundImageOpacity = context.BackgroundImageOpacity,
            BackdropParameters = backdrop,
            BackdropOpacity = materialResolution.IsExplicit ? backdrop.EffectiveOpacity : context.BackdropOpacity,
            BlurAmount = blur,
            BackgroundBrightness = brightness / 100f,
            HasColorization = materialResolution.IsExplicit || hasColorization,
        };

        // Bundle with provider for internal use
        var newState = new InternalThemeState
        {
            Snapshot = snapshot,
            Provider = provider,
        };

        // Compute DockThemeSnapshot from DockSettings
        var isMicaDock = dockSettings.Backdrop is DockBackdrop.Mica or DockBackdrop.MicaAlt;
        var dockImageSource = !isMicaDock && dockSettings.ColorizationMode == ColorizationMode.Image
            ? LoadImageSafe(dockSettings.BackgroundImagePath)
            : null;
        var dockContext = ThemeContext.ForDock(dockSettings, dockEffectiveTheme, dockStyle, accent, dockImageSource);
        var dockProvider = GetProvider(dockContext);
        var dockTint = dockContext.Tint;
        var dockBackdrop = dockProvider.GetBackdropParameters(dockContext);
        var dockCustomVariant = dockTheme is null
            ? null
            : dockEffectiveTheme == ElementTheme.Dark ? dockTheme.Dark : dockTheme.Light;
        var dockMaterialResolution = dockCustomVariant is null
            ? new ThemeMaterialResolution(ThemeMaterialPreset.Inherit, dockBackdrop, false)
            : ThemeMaterialResolver.ResolveDock(
                dockCustomVariant.Dock,
                dockCustomVariant.DockAppearance,
                dockBackdrop);
        if (dockMaterialResolution.IsExplicit)
        {
            dockBackdrop = dockMaterialResolution.Backdrop;
            dockTint = dockBackdrop.TintColor;
            dockImageSource = null;
        }

        var dockBlur = dockSettings.BackgroundImageBlurAmount;
        var dockBrightness = dockSettings.BackgroundImageBrightness;

        var dockSnapshot = new DockThemeSnapshot
        {
            BasePreset = dockStyle?.BasePreset,
            Surface = dockCustomVariant?.Dock,
            Appearance = dockCustomVariant?.DockAppearance,
            BackgroundImagePath = dockImageSource is null ? null : dockSettings.BackgroundImagePath,
            ClassicControls = dockStyle?.ClassicControls == true,
            SemanticColors = dockStyle?.SemanticColors,
            FlyoutClassicControls = flyoutStyle?.ClassicControls == true,
            FlyoutSemanticColors = flyoutStyle?.SemanticColors,
            FlyoutForeground = flyoutStyle is { BuiltIn: false }
                ? ThemeMaterialResolver.ResolveForeground(
                    dockCustomVariant?.DockFlyout,
                    new ThemeBrushResolver(flyoutStyle.BasePreset, dockEffectiveTheme == ElementTheme.Dark, isEmbeddedPreview: false))
                : default,
            DockFont = dockCustomVariant?.DockFont,
            FlyoutFont = dockCustomVariant?.FlyoutFont,
            Material = dockMaterialResolution.Material,
            UseFlyoutSystemBackdrop = ThemeMaterialResolver.ShouldUseFlyoutSystemBackdrop(dockCustomVariant?.DockFlyout.Material ?? ThemeMaterialPreset.Inherit),
            Tint = dockTint,
            TintIntensity = dockContext.ColorIntensity.GetValueOrDefault() / 100f,
            Theme = dockEffectiveTheme,
            Backdrop = dockSettings.Backdrop,
            BackgroundImageSource = dockImageSource,
            BackgroundImageStretch = dockContext.BackgroundImageStretch,
            BackgroundImageOpacity = dockContext.BackgroundImageOpacity,
            BackdropParameters = dockBackdrop,
            BlurAmount = dockBlur,
            BackgroundBrightness = dockBrightness / 100f,
        };

        // RenderTargetBitmap completes on a later frame. Keep the old dictionaries
        // and both snapshots current until every visible monitor has captured it.
        var version = ++_reloadVersion;
        if (DockThemeChanging is { } changing && !CurrentDockTheme.HasSameAppearance(dockSnapshot))
        {
            await Task.WhenAll(changing.GetInvocationList().Cast<Func<DockThemeSnapshot, Task>>().Select(capture => capture(dockSnapshot)));
            if (_disposed || version != _reloadVersion)
            {
                return;
            }
        }

        Interlocked.Exchange(ref _currentState, newState);
        Interlocked.Exchange(ref _currentDockState, dockSnapshot);

        if (preparedResources is not null && dockEffectiveTheme != effectiveTheme && dockProvider != provider)
        {
            // The palette supplies the application base. Give the opposite dock mode its
            // own defaults beneath the explicit overrides without changing other windows.
            var mode = dockEffectiveTheme == ElementTheme.Dark ? "Dark" : "Light";
            if (!preparedResources.ThemeDictionaries.TryGetValue(mode, out var overrides))
            {
                overrides = new ResourceDictionary();
                preparedResources.ThemeDictionaries.Add(mode, overrides);
            }

            // Merge a fresh root. WinUI forbids sharing a child already owned by ThemeDictionaries.
            ((ResourceDictionary)overrides).MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(dockProvider.ResourcePath) });
        }

        if (!_resourceSwapper.TryActivateTheme(provider.ThemeKey, preparedResources))
        {
            ThemeWarning = $"The registered theme '{provider.ThemeKey}' could not be activated.";
            Logger.LogWarning(ThemeWarning);
            if (preparedResources is not null && !_resourceSwapper.TryActivateTheme(provider.ThemeKey))
            {
                Logger.LogWarning($"The fallback theme '{provider.ThemeKey}' could not be activated.");
            }
        }

        ThemeChanged?.Invoke(this, new ThemeChangedEventArgs());
    }

    private IThemeProvider GetProvider(ThemeContext context) => context.UseColorful ? _colorfulThemeProvider : _normalThemeProvider;

    private static BitmapImage? LoadImageSafe(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            // If it looks like a file path and exists, prefer absolute file URI
            if (!Uri.TryCreate(path, UriKind.RelativeOrAbsolute, out var uri))
            {
                return null;
            }

            if (!uri.IsAbsoluteUri && File.Exists(path))
            {
                uri = new Uri(Path.GetFullPath(path));
            }

            return new BitmapImage(uri);
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Failed to load background image '{path}'. {ex.Message}");
            return null;
        }
    }

    public ThemeService(
        ResourceSwapper resourceSwapper,
        ISettingsService settingsService,
        IThemeCatalogService themeCatalogService,
        ThemeResourceCompiler themeResourceCompiler)
    {
        ArgumentNullException.ThrowIfNull(resourceSwapper);

        _settingsService = settingsService;
        _settingsService.SettingsChanged += SettingsOnSettingsChanged;
        _themeCatalogService = themeCatalogService;
        _themeCatalogService.CatalogChanged += ThemeCatalogOnCatalogChanged;
        _themeResourceCompiler = themeResourceCompiler;

        _resourceSwapper = resourceSwapper;

        _uiSettings = new UISettings();
        _uiSettings.ColorValuesChanged += UiSettings_ColorValuesChanged;
        _accessibilitySettings = new AccessibilitySettings();

        _normalThemeProvider = new NormalThemeProvider(_uiSettings);
        _colorfulThemeProvider = new ColorfulThemeProvider(_uiSettings);
        List<IThemeProvider> providers = [_normalThemeProvider, _colorfulThemeProvider];

        foreach (var provider in providers)
        {
            _resourceSwapper.RegisterTheme(provider.ThemeKey, provider.ResourcePath);
        }

        _currentState = new InternalThemeState
        {
            Snapshot = new ThemeSnapshot
            {
                Tint = Colors.Transparent,
                Theme = ElementTheme.Light,
                BackdropParameters = new BackdropParameters(Colors.Black, Colors.Black, EffectiveOpacity: 0.5f, EffectiveLuminosityOpacity: 0.5f),
                BackdropOpacity = 1.0f,
                BackgroundImageOpacity = 1,
                BackgroundImageSource = null,
                BackgroundImageStretch = Stretch.Fill,
                BlurAmount = 0,
                TintIntensity = 1.0f,
                BackgroundBrightness = 0,
                HasColorization = false,
            },
            Provider = _normalThemeProvider,
        };

        _currentDockState = new DockThemeSnapshot
        {
            Tint = Colors.Transparent,
            TintIntensity = 1.0f,
            Theme = ElementTheme.Light,
            Backdrop = DockBackdrop.Acrylic,
            BackdropParameters = new BackdropParameters(Colors.Black, Colors.Black, 0.5f, 0.5f),
            BackgroundImageOpacity = 1,
            BackgroundImageSource = null,
            BackgroundImageStretch = Stretch.Fill,
            BlurAmount = 0,
            BackgroundBrightness = 0,
        };
    }

    private void RequestReload()
    {
        if (_disposed || _dispatcherQueue is not { } queue)
        {
            return;
        }

        // Windows can raise color changes on a worker thread.
        if (!queue.HasThreadAccess)
        {
            queue.TryEnqueue(RequestReload);
            return;
        }

        _dispatcherQueueTimer?.Debounce(Reload, ReloadDebounceInterval);
    }

    private void SettingsOnSettingsChanged(ISettingsService sender, SettingsModel args)
    {
        RequestReload();
    }

    private void UiSettings_ColorValuesChanged(UISettings sender, object args)
    {
        RequestReload();
    }

    private void ThemeCatalogOnCatalogChanged(object? sender, EventArgs args)
    {
        RequestReload();
    }

    private (ThemeDefinition? Light, ThemeDefinition? Dark, ResourceDictionary? Resources) PrepareThemes(SettingsModel settings)
    {
        ThemeWarning = null;
        var lightSelection = settings.GetThemeSelection(dark: false);
        var darkSelection = settings.GetThemeSelection(dark: true);
        if (!lightSelection.HasCustomTheme && !darkSelection.HasCustomTheme)
        {
            return default;
        }

        if (IsHighContrastActive())
        {
            ThemeWarning = "The custom theme is paused while Windows High Contrast is active.";
            return default;
        }

        if (_themeCatalogService.LoadError is { } error)
        {
            ThemeWarning = error;
            return default;
        }

        var resources = new ResourceDictionary();
        if (lightSelection == darkSelection)
        {
            var shared = Prepare(lightSelection, ElementTheme.Default);
            return shared is null ? default : (shared, shared, resources);
        }

        var light = Prepare(lightSelection, ElementTheme.Light);
        var dark = Prepare(darkSelection, ElementTheme.Dark);
        return light is null && dark is null ? default : (light, dark, resources);

        ThemeDefinition? Find(string id)
        {
            if (_themeCatalogService.TryGetTheme(id, out var theme) && theme is not null)
            {
                return theme;
            }

            ThemeWarning ??= $"The selected theme '{id}' was not found. The built-in appearance will be used in its place.";
            return null;
        }

        ThemeDefinition? Prepare(ThemeSelection selection, ElementTheme mode)
        {
            var theme = ThemeComposition.Resolve(selection, Find);
            if (theme is null)
            {
                return null;
            }

            if (!_themeResourceCompiler.TryCompile(theme, mode, resources, out var compileError))
            {
                ThemeWarning ??= compileError;
                return null;
            }

            return theme;
        }
    }

    private bool IsHighContrastActive()
    {
        try
        {
            return _accessibilitySettings.HighContrast;
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Failed to query Windows High Contrast; custom themes will remain disabled. {ex.Message}");
            return true;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _dispatcherQueueTimer?.Stop();
        _uiSettings.ColorValuesChanged -= UiSettings_ColorValuesChanged;
        _settingsService.SettingsChanged -= SettingsOnSettingsChanged;
        _themeCatalogService.CatalogChanged -= ThemeCatalogOnCatalogChanged;
    }

    private sealed class InternalThemeState
    {
        public required ThemeSnapshot Snapshot { get; init; }

        public required IThemeProvider Provider { get; init; }
    }
}
