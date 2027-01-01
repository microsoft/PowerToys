// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using ManagedCommon;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;
using WinRT;
using WinRT.Interop;
using WinUIEx;
using MonitorInfo = Microsoft.CmdPal.UI.ViewModels.Models.MonitorInfo;
using RECT = Windows.Win32.Foundation.RECT;

namespace Microsoft.CmdPal.UI.Dock;

#pragma warning disable SA1402 // File may only contain a single type

/// <summary>
/// The main window for the dock feature. Uses the Windows AppBar API to reserve
/// screen work area and position itself at the edge of the display.
/// </summary>
public sealed partial class DockWindow : WindowEx,
    IRecipient<BringToTopMessage>,
    IRecipient<RequestShowPaletteAtMessage>,
    IRecipient<ShowDockMonitorLabelsMessage>,
    IRecipient<QuitMessage>,
    IDisposable
{
    private enum DockAppBarMode
    {
        None,
        Pinned,
        AutoHide,
    }

#pragma warning disable SA1306 // Field names should begin with lower-case letter
#pragma warning disable SA1310 // Field names should not contain underscore
    private readonly uint WM_TASKBAR_RESTART;
#pragma warning restore SA1310 // Field names should not contain underscore
#pragma warning restore SA1306 // Field names should begin with lower-case letter

    private readonly IThemeService _themeService;
    private readonly ThemeFonts _fonts = new(dock: true);
    private readonly ISettingsService _settingsService;
    private readonly IMonitorService _monitorService;
    private readonly DockWindowViewModel _windowViewModel;
    private readonly SurfaceFade _themeFade = new();
    private readonly UISettings _uiSettings = new();
    private readonly TranslateTransform _slideTransform = new();
    private readonly System.Diagnostics.Stopwatch _slideStopwatch = new();
    private readonly HiddenOwnerWindowBehavior _hiddenOwnerWindowBehavior = new();

    private DockThemeSnapshot _appliedTheme;
    private (DockThemeSnapshot Theme, RenderTargetBitmap Frame)? _outgoingFrame;
    private HWND _hwnd = HWND.Null;
    private APPBARDATA _appBarData;
    private uint _callbackMessageId;
    private bool _isWindowTopmost;
    private bool _isFullScreenAppOpen;

    private DockSettings _settings;
    private DockViewModel viewModel;
    private DockControl _dock;
    private DesktopAcrylicController? _acrylicController;
    private MicaController? _micaController;
    private SystemBackdropConfiguration? _configurationSource;
    private bool _isUpdatingBackdrop;
    private BackdropParameters? _lastAppliedAcrylicBackdrop;
    private MicaKind? _lastAppliedMicaKind;
    private DockSize _lastSize;
    private bool _isDisposed;
    private DockAppBarMode _appBarMode;
    private DockAutoHideRegistration? _autoHideRegistration;
    private bool _workAreaChangeQueued;
    private bool _isDockRevealed = true;
    private bool _trackingMouseLeave;
    private RECT _revealedRect;
    private System.Drawing.Rectangle _revealArea;
    private DispatcherQueueTimer? _collapseTimer;
    private DispatcherQueueTimer? _revealPollTimer;
    private DispatcherQueueTimer? _slideTimer;
    private double _visibleFraction = 1;
    private double _slideStart;
    private bool _hasSlideRegion;
    private bool _paletteOpenedFromDock;
    private bool _hasKeyboardFocus;
    private HWND _windowBeforeKeyboardFocus = HWND.Null;
    private static readonly TimeSpan AutoHideCollapseDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan RevealPollInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan SlideRevealDuration = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan SlideCollapseDuration = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan SlideFrameInterval = TimeSpan.FromMilliseconds(8);

    /// <summary>
    /// The monitor this dock window is displayed on. Null means primary monitor (legacy behavior).
    /// </summary>
    private MonitorInfo? _targetMonitor;

    /// <summary>
    /// Per-monitor dock side override. Null means use the global setting.
    /// </summary>
    private DockSide? _sideOverride;

    internal bool HasKeyboardFocus => _hasKeyboardFocus;

    internal DockPreviewWindowMetrics GetPreviewWindowMetrics()
    {
        var scaleFactor = PInvoke.GetDpiForWindow(_hwnd) / 96.0;
        var position = AppWindow.Position;
        var size = AppWindow.Size;
        return new(
            position.X / scaleFactor,
            position.Y / scaleFactor,
            size.Width / scaleFactor,
            size.Height / scaleFactor,
            _isDockRevealed);
    }

    /// <summary>
    /// Gets the effective dock side for this window, respecting per-monitor overrides.
    /// </summary>
    private DockSide EffectiveSide => _sideOverride ?? _settings.Side;

    // Store the original WndProc
    private WNDPROC? _originalWndProc;
    private WNDPROC? _customWndProc;

    // internal Settings CurrentSettings => _settings;
    public DockWindow()
        : this(App.Current.Services.GetService<DockViewModel>()!)
    {
    }

    public DockWindow(DockViewModel dockViewModel)
        : this(dockViewModel, null, null)
    {
    }

    public DockWindow(DockViewModel dockViewModel, MonitorInfo? targetMonitor, DockSide? sideOverride)
    {
        _targetMonitor = targetMonitor;
        _sideOverride = sideOverride;

        var serviceProvider = App.Current.Services;
        var mainSettings = serviceProvider.GetRequiredService<ISettingsService>().Settings;
        _settingsService = serviceProvider.GetRequiredService<ISettingsService>();
        _settingsService.SettingsChanged += SettingsChangedHandler;
        _monitorService = serviceProvider.GetRequiredService<IMonitorService>();
        _settings = mainSettings.DockSettings;
        _lastSize = EffectiveDockSize(_settings, EffectiveSide);

        viewModel = dockViewModel;
        _themeService = serviceProvider.GetRequiredService<IThemeService>();
        _themeService.DockThemeChanging += CaptureDockAsync;
        _themeService.ThemeChanged += ThemeService_ThemeChanged;
        InitializeBackdropSupport();
        _appliedTheme = _themeService.CurrentDockTheme;
        _windowViewModel = new DockWindowViewModel();
        _windowViewModel.ApplyTheme(_appliedTheme);
        _dock = new DockControl(viewModel);
        _dock.KeyboardFocusReleaseRequested += (_, _) => ReleaseKeyboardFocus(restoreForeground: true);

        InitializeComponent();
        Content.RenderTransform = _slideTransform;
        var theme = _appliedTheme;
        ClassicControlResources.SetEnabled(_dock, theme.ClassicControls);
        _fonts.Apply(_dock, theme.DockFont, theme.ClassicControls);
        ThemeSemanticResources.Apply(_dock, theme.SemanticColors);
        _dock.ApplyForeground(theme);
        Root.RequestedTheme = theme.Theme;
        Root.Children.Add(_dock);
        Root.PreviewKeyDown += Root_PreviewKeyDown;
        _hiddenOwnerWindowBehavior.ShowInTaskbar(this, false);
        if (AppWindow.Presenter is OverlappedPresenter overlappedPresenter)
        {
            overlappedPresenter.SetBorderAndTitleBar(false, false);
            overlappedPresenter.IsResizable = false;
        }

        _hwnd = GetWindowHandle(this);
        _dock.OwnerHwnd = (nint)_hwnd;

        // immediately when we're created: make sure to remove our window frame
        // and shadow. We don't _always_ get an Activated when we're first
        // created.
        UpdateWindowFrame();
        this.Activated += DockWindow_Activated;

        WeakReferenceMessenger.Default.Register<BringToTopMessage>(this);
        WeakReferenceMessenger.Default.Register<RequestShowPaletteAtMessage>(this);
        WeakReferenceMessenger.Default.Register<ShowDockMonitorLabelsMessage>(this);
        WeakReferenceMessenger.Default.Register<QuitMessage>(this);

        // Subclass the window to intercept messages
        //
        // Set up custom window procedure to listen for display changes
        // LOAD BEARING: If you don't stick the pointer to HotKeyPrc into a
        // member (and instead like, use a local), then the pointer we marshal
        // into the WindowLongPtr will be useless after we leave this function,
        // and our **WindProc will explode**.
        _customWndProc = CustomWndProc;

        _callbackMessageId = PInvoke.RegisterWindowMessage($"CmdPal_ABM_{_hwnd}");

        // TaskbarCreated is the message that's broadcast when explorer.exe
        // restarts. We need to know when that happens to be able to bring our
        // app bar back
        // And this apparently happens on lock screens / hibernates, too
        WM_TASKBAR_RESTART = PInvoke.RegisterWindowMessage("TaskbarCreated");

        var hotKeyPrcPointer = Marshal.GetFunctionPointerForDelegate(_customWndProc);
        _originalWndProc = Marshal.GetDelegateForFunctionPointer<WNDPROC>(PInvoke.SetWindowLongPtr(_hwnd, WINDOW_LONG_PTR_INDEX.GWL_WNDPROC, hotKeyPrcPointer));

        // Disable minimize and maximize box
        var style = (WINDOW_STYLE)PInvoke.GetWindowLong(_hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        style &= ~WINDOW_STYLE.WS_MINIMIZEBOX; // Remove WS_MINIMIZEBOX
        style &= ~WINDOW_STYLE.WS_MAXIMIZEBOX; // Remove WS_MAXIMIZEBOX
        _ = PInvoke.SetWindowLong(_hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE, (int)style);

        ShowDesktop.AddHook(this);
        var userNotificationFlags = WindowHelper.GetUserNotificationFlags();
        _isFullScreenAppOpen = userNotificationFlags.IsFullscreenState || userNotificationFlags.IsBusy;
        UpdateSettingsOnUiThread();
    }

    private void SettingsChangedHandler(ISettingsService sender, SettingsModel args)
    {
        if (_isDisposed)
        {
            return;
        }

        if (_settings == args.DockSettings)
        {
            return;
        }

        // Apply the new edge and its registration together, between animation frames.
        DispatcherQueue.TryEnqueue(() =>
        {
            _settings = _settingsService.Settings.DockSettings;
            RefreshSideOverride();
            UpdateSettingsOnUiThread();
        });
    }

    private void DockWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            // Focus moved somewhere else on its own, so stop pretending we still hold it.
            ReleaseKeyboardFocus(restoreForeground: false);
        }

        UpdateWindowFrame();
        UpdateTopmostState();
    }

    private void UpdateWindowFrame()
    {
        // These are used for removing the very subtle shadow/border that we get from Windows 11
        HwndExtensions.ToggleWindowStyle(_hwnd, false, WindowStyle.TiledWindow);
        unsafe
        {
            BOOL value = false;
            PInvoke.DwmSetWindowAttribute(_hwnd, DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &value, (uint)sizeof(BOOL));

            // Remove the 1px accent border that Windows 11 DWM draws on all windows.
            // DWMWA_COLOR_NONE (0xFFFFFFFE) instructs DWM to render no border color.
            uint borderColorNone = 0xFFFFFFFE;
            PInvoke.DwmSetWindowAttribute(_hwnd, DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR, &borderColorNone, (uint)sizeof(uint));
        }
    }

    private HWND GetWindowHandle(Window window)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        return new HWND(hwnd);
    }

    private void UpdateSettingsOnUiThread()
    {
        if (_isDisposed)
        {
            return;
        }

        if (MonitorLabelTeachingTip.IsOpen)
        {
            UpdateMonitorLabelTitle();
        }

        this.viewModel.UpdateSettings(_settings);
        UpdateBackdrop();

        _dock.UpdateSettings(_settings, EffectiveSide, _appliedTheme);

        var side = DockSettingsToViews.GetAppBarEdge(EffectiveSide);
        var effectiveSize = EffectiveDockSize(_settings, EffectiveSide);

        if (_appBarData.hWnd != IntPtr.Zero)
        {
            var sameEdge = _appBarData.uEdge == side;
            var sameSize = _lastSize == effectiveSize;

            // A rejected auto-hide request stays pinned until its edge becomes available.
            var sameMode = (_autoHideRegistration is not null) == _settings.AutoHide;

            if (sameEdge && sameSize && sameMode)
            {
                if (_appBarMode == DockAppBarMode.AutoHide)
                {
                    UpdateWindowPosition();
                }

                UpdateTopmostState();
                return;
            }

            DestroyAppBar();
        }

        CreateAppBar(_hwnd);
        UpdateTopmostState();
    }

    private void InitializeBackdropSupport()
    {
        if (DesktopAcrylicController.IsSupported() || MicaController.IsSupported())
        {
            _configurationSource = new SystemBackdropConfiguration
            {
                IsInputActive = true,
            };
        }
    }

    private void UpdateBackdrop()
    {
        // Prevent re-entrance when backdrop changes trigger theme refresh work.
        if (_isUpdatingBackdrop)
        {
            return;
        }

        _isUpdatingBackdrop = true;

        try
        {
            if (_configurationSource is not null)
            {
                _configurationSource.Theme = _appliedTheme.Theme switch
                {
                    ElementTheme.Light => SystemBackdropTheme.Light,
                    ElementTheme.Dark => SystemBackdropTheme.Dark,
                    _ => SystemBackdropTheme.Default,
                };
            }

            var material = _appliedTheme.Material;
            switch (material)
            {
                case ThemeMaterialPreset.Solid:
                case ThemeMaterialPreset.Resource:
                case ThemeMaterialPreset.LinearGradient:
                case ThemeMaterialPreset.Transparent:
                    if (SystemBackdrop is not TransparentTintBackdrop)
                    {
                        CleanupBackdropControllers();
                        SetupTransparentBackdrop();
                    }

                    return;

                case ThemeMaterialPreset.Acrylic:
                    SetupDesktopAcrylic(_appliedTheme.BackdropParameters);
                    return;
            }

            switch (_appliedTheme.Backdrop)
            {
                case DockBackdrop.Transparent:
                    if (SystemBackdrop is not TransparentTintBackdrop)
                    {
                        CleanupBackdropControllers();
                        SetupTransparentBackdrop();
                    }

                    break;

                case DockBackdrop.Mica:
                    SetupMica(MicaKind.Base);
                    break;

                case DockBackdrop.MicaAlt:
                    SetupMica(MicaKind.BaseAlt);
                    break;

                case DockBackdrop.Acrylic:
                default:
                    SetupDesktopAcrylic(_appliedTheme.BackdropParameters);
                    break;
            }
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to update dock backdrop", ex);
        }
        finally
        {
            _isUpdatingBackdrop = false;
        }
    }

    private void SetupTransparentBackdrop()
    {
        if (SystemBackdrop is not TransparentTintBackdrop)
        {
            SystemBackdrop = new TransparentTintBackdrop();
        }

        _lastAppliedAcrylicBackdrop = null;
    }

    private void CleanupBackdropControllers()
    {
        if (_micaController is not null)
        {
            _micaController.RemoveAllSystemBackdropTargets();
            _micaController.Dispose();
            _micaController = null;
        }

        _lastAppliedMicaKind = null;

        if (_acrylicController is not null)
        {
            _acrylicController.RemoveAllSystemBackdropTargets();
            _acrylicController.Dispose();
            _acrylicController = null;
        }

        _lastAppliedAcrylicBackdrop = null;
    }

    private void SetupDesktopAcrylic(BackdropParameters backdrop)
    {
        var needsAcrylicUpdate = _acrylicController is null || _lastAppliedAcrylicBackdrop != backdrop;
        if (!needsAcrylicUpdate)
        {
            return;
        }

        CleanupBackdropControllers();

        // Fall back to the transparent backdrop if acrylic is not supported.
        if (_configurationSource is null || !DesktopAcrylicController.IsSupported())
        {
            SetupTransparentBackdrop();
            return;
        }

        // DesktopAcrylicController and SystemBackdrop can't be active simultaneously.
        SystemBackdrop = null;

        _acrylicController = new DesktopAcrylicController
        {
            Kind = DesktopAcrylicKind.Thin,
            TintColor = backdrop.TintColor,
            TintOpacity = backdrop.EffectiveOpacity,
            FallbackColor = backdrop.FallbackColor,
            LuminosityOpacity = backdrop.EffectiveLuminosityOpacity,
        };

        // Enable the system backdrop.
        // Note: Be sure to have "using WinRT;" to support the Window.As<...>() call.
        _acrylicController.AddSystemBackdropTarget(this.As<ICompositionSupportsSystemBackdrop>());
        _acrylicController.SetSystemBackdropConfiguration(_configurationSource);
        _lastAppliedAcrylicBackdrop = backdrop;
    }

    private void SetupMica(MicaKind kind)
    {
        if (_configurationSource is null || !MicaController.IsSupported())
        {
            // Try Acrylic before the transparent fallback on systems without Mica support.
            SetupDesktopAcrylic(_appliedTheme.BackdropParameters);
            return;
        }

        if (_micaController is not null && _lastAppliedMicaKind == kind)
        {
            return;
        }

        CleanupBackdropControllers();
        SystemBackdrop = null;
        _micaController = new MicaController { Kind = kind };
        _micaController.AddSystemBackdropTarget(this.As<ICompositionSupportsSystemBackdrop>());
        _micaController.SetSystemBackdropConfiguration(_configurationSource);
        _lastAppliedMicaKind = kind;
    }

    private void DisposeBackdrop()
    {
        CleanupBackdropControllers();
        _configurationSource = null;
    }

    private void ThemeService_ThemeChanged(object? sender, ThemeChangedEventArgs e)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            ApplyDockTheme();
        }
        else
        {
            DispatcherQueue.TryEnqueue(ApplyDockTheme);
        }
    }

    private bool CanCaptureDock() =>
        Visible && _isDockRevealed && !_dock.IsEditMode && Root.IsLoaded &&
        Root.ActualWidth > 0 && Root.ActualHeight > 0;

    private async Task CaptureDockAsync(DockThemeSnapshot theme)
    {
        if (_isDisposed || !CanCaptureDock())
        {
            return;
        }

        StopThemeTransition();
        var size = Root.ActualSize;
        var islands = _dock.FindDescendants().OfType<DockSurfaceDecoration>().ToArray();
        var background = Root.Background;
        try
        {
            // Preserve the full client bounds without tinting the live window twice.
            Root.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            foreach (var island in islands)
            {
                island.UpdateFill(forSnapshot: true);
            }

            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(Root).AsTask().WaitAsync(TimeSpan.FromMilliseconds(250));
            if (!_isDisposed && size == Root.ActualSize && bitmap.PixelWidth > 0 && CanCaptureDock())
            {
                _outgoingFrame = (theme, bitmap);
            }
        }
        catch (Exception ex)
        {
            // A window can lose its rendering surface while changing displays.
            Logger.LogDebug($"Skipping dock theme transition: {ex.Message}");
        }
        finally
        {
            Root.Background = background;
            foreach (var island in islands)
            {
                island.UpdateFill();
            }
        }
    }

    private void ApplyDockTheme()
    {
        if (_isDisposed)
        {
            return;
        }

        var theme = _themeService.CurrentDockTheme;
        var changed = !_appliedTheme.HasSameAppearance(theme);
        var previous = _outgoingFrame is { } pending && ReferenceEquals(pending.Theme, theme) && CanCaptureDock()
            ? pending.Frame
            : null;
        _outgoingFrame = null;
        StopThemeTransition();

        if (previous is not null)
        {
            // Native window backdrops are outside the bitmap. Apply their tint
            // to the cover only, leaving the old material untouched during capture.
            var backdrop = _appliedTheme.BackdropParameters;
            ThemeCover.Background = _acrylicController is not null
                ? new SolidColorBrush(backdrop.TintColor) { Opacity = Math.Max(backdrop.EffectiveOpacity, backdrop.EffectiveLuminosityOpacity) }
                : _micaController is not null ? new SolidColorBrush(backdrop.FallbackColor) : null;
            var scale = Root.XamlRoot.RasterizationScale;
            PreviousTheme.Width = previous.PixelWidth / scale;
            PreviousTheme.Height = previous.PixelHeight / scale;
            PreviousTheme.Source = previous;
            ThemeCover.Visibility = Visibility.Visible;
            Root.Opacity = 0;
        }

        _appliedTheme = theme;
        if (changed)
        {
            _windowViewModel.ApplyTheme(theme);
            if (previous is null)
            {
                UpdateBackdrop();
            }

            ClassicControlResources.SetEnabled(_dock, theme.ClassicControls);
            _fonts.Apply(_dock, theme.DockFont, theme.ClassicControls);
            ThemeSemanticResources.Apply(_dock, theme.SemanticColors, refresh: true);
        }

        // A named foreground can change with the system accent even when the saved theme is unchanged.
        _dock.ApplyForeground(theme);

        // A mode change refreshes ThemeResource bindings by itself. A replacement
        // dictionary in the same mode needs one round trip to the opposite mode.
        if (Root.ActualTheme == theme.Theme)
        {
            Root.RequestedTheme = theme.Theme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        }

        Root.RequestedTheme = theme.Theme;
        _dock.UpdateSettings(_settings, EffectiveSide, theme);

        if (previous is not null)
        {
            // Let the coalesced island geometry updates run before revealing the new layout.
            if (!DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (_isDisposed || !ReferenceEquals(theme, _appliedTheme))
                {
                    return;
                }

                Root.UpdateLayout();

                // Native material changes can reach the desktop before XAML.
                // Keep the old controller until the cover is in place.
                UpdateBackdrop();
                if (theme.Appearance?.AnimateChanges != false &&
                    MotionPreferences.AreAnimationsEnabled(_settingsService.Settings.DisableAnimations, _uiSettings.AnimationsEnabled))
                {
                    _themeFade.CrossFade(ThemeCover, Root, StopThemeTransition);
                }
                else
                {
                    // Even with motion off, reveal the finished layout in one step.
                    StopThemeTransition();
                }
            }))
            {
                UpdateBackdrop();
                StopThemeTransition();
            }
        }
    }

    private void StopThemeTransition()
    {
        _themeFade.Stop();
        ThemeCover.Visibility = Visibility.Collapsed;
        ThemeCover.Background = null;
        PreviousTheme.Source = null;
        Root.Opacity = 1;
    }

    /// <summary>
    /// Registers this window as a Windows AppBar. In pinned mode, the dock
    /// reserves work area so maximized windows do not overlap it. In auto-hide
    /// mode, <c>ABM_SETAUTOHIDEBAR</c> is used and no work area is reserved.
    /// </summary>
    private void CreateAppBar(HWND hwnd)
    {
        _appBarData = new APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
            hWnd = hwnd,
            uCallbackMessage = _callbackMessageId,
        };

        _ = PInvoke.SHAppBarMessage(PInvoke.ABM_NEW, ref _appBarData);

        _lastSize = EffectiveDockSize(_settings, EffectiveSide);
        if (_settings.AutoHide)
        {
            _autoHideRegistration = new DockAutoHideRegistration(
                hwnd,
                DockSettingsToViews.GetAppBarEdge(EffectiveSide),
                _targetMonitor is null ? null : GetMonitorBoundsRect(),
                PInvoke.SHAppBarMessage);

            var taskbarConflict = IsTaskbarAutoHideOnSameEdge(EffectiveSide);
            if (_autoHideRegistration.TryRegister(taskbarConflict))
            {
                ActivateAutoHide();
                return;
            }

            var reason = taskbarConflict ? "taskbar auto-hide conflict" : "registration rejected";
            Logger.LogWarning($"Dock auto-hide unavailable ({reason}) on edge {EffectiveSide} for monitor {MonitorForLogs()}. Falling back to pinned mode.");
            WeakReferenceMessenger.Default.Send(new DockAutoHideConflictMessage(true));
        }

        _appBarMode = DockAppBarMode.Pinned;
        UpdateWindowPosition();
    }

    private void ActivateAutoHide()
    {
        _appBarMode = DockAppBarMode.AutoHide;
        WeakReferenceMessenger.Default.Send(new DockAutoHideConflictMessage(false));
        _isDockRevealed = true;
        UpdateWindowPosition();
        ScheduleCollapseAutoHideDock();
    }

    private void DestroyAppBar()
    {
        StopCollapseTimer();
        StopRevealPollTimer();
        if (_appBarMode == DockAppBarMode.AutoHide)
        {
            _isDockRevealed = false;
            FinishSlide();
            _autoHideRegistration?.Unregister();
        }

        _autoHideRegistration = null;
        _ = PInvoke.SHAppBarMessage(PInvoke.ABM_REMOVE, ref _appBarData);
        _appBarData = default;
        _appBarMode = DockAppBarMode.None;
        _trackingMouseLeave = false;
        _isDockRevealed = true;
        _visibleFraction = 1;
        _revealedRect = default;
        _revealArea = default;
    }

    private void UpdateTopmostState(bool bringToFront = false)
    {
        var shouldStayOnTop = _settings.AlwaysOnTop && !_isFullScreenAppOpen;
        const SET_WINDOW_POS_FLAGS flags = SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;

        if (shouldStayOnTop)
        {
            if (_isWindowTopmost && !bringToFront)
            {
                return;
            }

            PInvoke.SetWindowPos(_hwnd, HWND.HWND_TOPMOST, 0, 0, 0, 0, flags);
            _isWindowTopmost = true;
            return;
        }

        if (bringToFront)
        {
            // Win32 trick: briefly set HWND_TOPMOST then immediately clear it
            // with HWND_NOTOPMOST. This brings the window to the foreground
            // without permanently pinning it as topmost.
            PInvoke.SetWindowPos(_hwnd, HWND.HWND_TOPMOST, 0, 0, 0, 0, flags);
        }

        if (!_isWindowTopmost && !bringToFront)
        {
            return;
        }

        var zOrder = _isFullScreenAppOpen ? HWND.HWND_BOTTOM : HWND.HWND_NOTOPMOST;
        PInvoke.SetWindowPos(_hwnd, zOrder, 0, 0, 0, 0, flags);
        _isWindowTopmost = false;
    }

    private void UpdateWindowPosition()
    {
        if (_appBarMode == DockAppBarMode.None)
        {
            return;
        }

        var side = EffectiveSide;
        var size = EffectiveDockSize(_settings, side);
        var thickness = DockGeometry.IsHorizontal(side)
            ? DockSettingsToViews.HeightForSize(size)
            : DockSettingsToViews.WidthForSize(size);
        var scale = _targetMonitor?.ScaleFactor ?? PInvoke.GetDpiForWindow(_hwnd) / 96.0;
        var bounds = GetMonitorBoundsRect();
        var pinned = _appBarMode == DockAppBarMode.Pinned;

        // Query from physical monitor bounds. The work area can already exclude our own reservation.
        var changed = DockAppBar.Position(ref _appBarData, bounds, side, (int)(thickness * scale), pinned, PInvoke.SHAppBarMessage);
        var rect = _appBarData.rc;
        if (!pinned)
        {
            _revealArea = DockAutoHideRevealArea.GetBounds(rect, bounds, side);
            if (_revealedRect.Equals(rect))
            {
                // Duplicate Shell notifications must not interrupt a slide.
                return;
            }

            if (_slideStopwatch.IsRunning || _hasSlideRegion)
            {
                FinishSlide();
            }

            _revealedRect = rect;
        }
        else if (!changed)
        {
            return;
        }

        // Let WinUI adopt the destination DPI before setting the physical size.
        if (_targetMonitor is { } monitor && PInvoke.GetDpiForWindow(_hwnd) != monitor.Dpi)
        {
            const SET_WINDOW_POS_FLAGS move = SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE;
            PInvoke.SetWindowPos(_hwnd, HWND.Null, monitor.Bounds.Left, monitor.Bounds.Top, 0, 0, move);
        }

        PInvoke.MoveWindow(_hwnd, rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top, true);
        if (_isDockRevealed)
        {
            PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            if (!pinned)
            {
                EnsureMouseLeaveTracking();
            }
        }
    }

    /// <summary>
    /// Re-resolves <see cref="_targetMonitor"/> against the current monitor list.
    /// <see cref="MonitorInfo"/> is an immutable record, so the instance captured
    /// at construction time becomes stale whenever the display topography changes.
    /// If the monitor is no longer connected we keep the stale reference; the
    /// <see cref="DockWindowManager"/> will close this window shortly.
    /// </summary>
    private void RefreshTargetMonitor()
    {
        if (_targetMonitor is null)
        {
            return;
        }

        var refreshed = _monitorService.GetMonitorByStableId(_targetMonitor.StableId);
        if (refreshed is not null)
        {
            _targetMonitor = refreshed;
        }
    }

    internal void RefreshForMonitorChange()
    {
        if (_isDisposed)
        {
            return;
        }

        RefreshTargetMonitor();

        if (MonitorLabelTeachingTip.IsOpen)
        {
            UpdateMonitorLabelTitle();
        }

        if (_appBarData.hWnd != IntPtr.Zero)
        {
            // The Shell caches the monitor coordinates from the original
            // ABM_NEW registration, so after a topology change the stale
            // AppBar rect cannot be repositioned correctly. Destroy and
            // recreate to re-register with the new monitor geometry.
            DestroyAppBar();
            CreateAppBar(_hwnd);
        }
        else
        {
            UpdateWindowPosition();
        }
    }

    private void RefreshSideOverride()
    {
        if (_targetMonitor is null)
        {
            _sideOverride = null;
            return;
        }

        _sideOverride = _settings.GetSideForMonitor(_targetMonitor.StableId);
    }

    /// <summary>
    /// Compact mode is only supported for Top/Bottom dock positions.
    /// For Left/Right, always use Default size.
    /// </summary>
    private static DockSize EffectiveDockSize(DockSettings settings, DockSide side)
        => DockGeometry.GetEffectiveSize(settings.DockSize, side);

    /// <summary>
    /// Checks whether the Windows taskbar is set to auto-hide on the same
    /// edge as the dock. When true, the dock should not use auto-hide mode
    /// to avoid competing for the same screen-edge reveal zone.
    /// </summary>
    private bool IsTaskbarAutoHideOnSameEdge(DockSide side)
    {
        var stateAbd = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>() };
        var state = PInvoke.SHAppBarMessage(PInvoke.ABM_GETSTATE, ref stateAbd);
        if ((state & PInvoke.ABS_AUTOHIDE) == 0)
        {
            return false;
        }

        // Taskbar is auto-hiding; check which edge
        var posAbd = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>() };
        _ = PInvoke.SHAppBarMessage(PInvoke.ABM_GETTASKBARPOS, ref posAbd);

        var taskbarEdge = posAbd.uEdge;
        var dockEdge = DockSettingsToViews.GetAppBarEdge(side);

        return taskbarEdge == dockEdge;
    }

    private string MonitorForLogs()
    {
        return _targetMonitor?.StableId ?? "primary";
    }

    private RECT GetMonitorBoundsRect()
    {
        if (_targetMonitor is not null)
        {
            return new RECT
            {
                left = _targetMonitor.Bounds.Left,
                top = _targetMonitor.Bounds.Top,
                right = _targetMonitor.Bounds.Right,
                bottom = _targetMonitor.Bounds.Bottom,
            };
        }

        return new RECT
        {
            left = 0,
            top = 0,
            right = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSCREEN),
            bottom = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYSCREEN),
        };
    }

    /// <summary>
    /// Focuses a dock item, preserving the current focus when traversal reaches the end.
    /// </summary>
    public bool TryFocusNextItem(bool moveFromCurrent, bool wrap, bool reverse, bool restoreLastFocus, DockWindow? previousDock = null)
    {
        if (_isDisposed)
        {
            return false;
        }

        if (!viewModel.StartItems.Concat(viewModel.CenterItems).Concat(viewModel.EndItems).Any(band => band.Items.Count > 0))
        {
            return false;
        }

        // Check before activation can restore focus to the previous item.
        restoreLastFocus &= _dock.HasRememberedFocus;
        var acquiringFocus = !_hasKeyboardFocus;
        if (acquiringFocus)
        {
            var foreground = PInvoke.GetForegroundWindow();

            // Capture the return window before activation releases the previous dock's focus.
            _windowBeforeKeyboardFocus = previousDock?._windowBeforeKeyboardFocus ?? (foreground == _hwnd ? HWND.Null : foreground);
            _hasKeyboardFocus = true;

            // Reveal immediately so the focused item is already visible.
            RevealAutoHideDock(immediate: true);
            StopCollapseTimer();

            ActivateForKeyboardFocus();
        }

        if (_dock.TryFocusNextItem(moveFromCurrent, wrap, reverse, restoreLastFocus))
        {
            return true;
        }

        if (acquiringFocus)
        {
            // A dock without focusable items must not strand the user in its window.
            ReleaseKeyboardFocus(restoreForeground: true);
        }

        return false;
    }

    internal void ResetRememberedFocus() => _dock.ResetRememberedFocus();

    private void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_isDisposed || !_hasKeyboardFocus || e.Handled)
        {
            return;
        }

        var modifiers = KeyModifiers.GetCurrent();
        var chord = KeyChordHelpers.FromModifiers(modifiers.Ctrl, modifiers.Alt, modifiers.Shift, modifiers.Win, e.Key);
        if (DockFocusNavigation.IsReverseShortcut(_settingsService.Settings.DockFocusHotkey, chord))
        {
            e.Handled = true;
            WeakReferenceMessenger.Default.Send(new FocusDockMessage(Reverse: true));
        }
    }

    /// <summary>
    /// Ends keyboard traversal and lets an auto-hide dock slide away again.
    /// </summary>
    /// <param name="restoreForeground">
    /// False when focus already moved elsewhere on its own, so there is nothing to restore.
    /// </param>
    public void ReleaseKeyboardFocus(bool restoreForeground)
    {
        if (!_hasKeyboardFocus)
        {
            return;
        }

        _hasKeyboardFocus = false;

        var previous = _windowBeforeKeyboardFocus;
        _windowBeforeKeyboardFocus = HWND.Null;

        if (restoreForeground && previous != HWND.Null && PInvoke.IsWindow(previous))
        {
            PInvoke.SetForegroundWindow(previous);
        }

        // A pinned dock stays put. Only an auto-hide dock is expected to disappear again.
        if (_appBarMode == DockAppBarMode.AutoHide)
        {
            ScheduleCollapseAutoHideDock();
        }
    }

    /// <summary>
    /// The dock normally goes out of its way to never steal activation, so taking the
    /// foreground has to be done deliberately, including the thread-input attach that
    /// Windows requires to let a background process do it.
    /// </summary>
    private void ActivateForKeyboardFocus()
    {
        var currentThreadId = PInvoke.GetCurrentThreadId();
        var foregroundThreadId = PInvoke.GetWindowThreadProcessId(PInvoke.GetForegroundWindow());

        if (foregroundThreadId != 0 && foregroundThreadId != currentThreadId)
        {
            PInvoke.AttachThreadInput(currentThreadId, foregroundThreadId, true);
            PInvoke.SetForegroundWindow(_hwnd);
            PInvoke.AttachThreadInput(currentThreadId, foregroundThreadId, false);
        }
        else
        {
            PInvoke.SetForegroundWindow(_hwnd);
        }
    }

    private void RevealAutoHideDock(bool immediate = false)
    {
        if (_appBarMode != DockAppBarMode.AutoHide || (_isDockRevealed && !(immediate && _slideStopwatch.IsRunning)))
        {
            return;
        }

        StopCollapseTimer();
        StopRevealPollTimer();
        _isDockRevealed = true;
        SlideDock(immediate);
        UpdateTopmostState(bringToFront: true);
    }

    private void CollapseAutoHideDock(bool immediate = false)
    {
        if (_appBarMode != DockAppBarMode.AutoHide || (!_isDockRevealed && !(immediate && _slideStopwatch.IsRunning)))
        {
            return;
        }

        if (!immediate && !CanCollapseAutoHideDock())
        {
            ScheduleCollapseAutoHideDock();
            return;
        }

        StopCollapseTimer();
        _isDockRevealed = false;
        SlideDock(immediate);

        // Only start the reveal poll timer if no fullscreen app is blocking this monitor
        if (!_isFullScreenAppOpen)
        {
            StartRevealPollTimer();
        }
    }

    private bool CanCollapseAutoHideDock()
    {
        if (_hasKeyboardFocus)
        {
            return false;
        }

        if (_dock.IsEditMode || _dock.HasOpenTransientUi || _dock.IsDragOperationActive)
        {
            return false;
        }

        if (_paletteOpenedFromDock)
        {
            return false;
        }

        if (!PInvoke.GetCursorPos(out var cursor))
        {
            return true;
        }

        var cursorPoint = new System.Drawing.Point(cursor.X, cursor.Y);
        if (IsPointInRect(_revealedRect, cursorPoint))
        {
            // Inside the dock bounds, only block collapse if the cursor is over our actual window.
            var windowUnderCursor = PInvoke.WindowFromPoint(cursorPoint);

            // WindowFromPoint may return a child control (button, panel, etc.)
            // inside the dock. Walk up to the top-level window to compare.
            var rootWindow = PInvoke.GetAncestor(windowUnderCursor, GET_ANCESTOR_FLAGS.GA_ROOT);
            if (rootWindow == _hwnd)
            {
                return false;
            }
        }
        else if (_revealArea.Contains(cursorPoint))
        {
            // Collapsing over the taskbar would immediately reveal the dock again.
            return false;
        }

        return true;
    }

    private static bool IsPointInRect(RECT rect, System.Drawing.Point point)
    {
        return point.X >= rect.left && point.X < rect.right && point.Y >= rect.top && point.Y < rect.bottom;
    }

    private void ScheduleCollapseAutoHideDock()
    {
        if (_appBarMode != DockAppBarMode.AutoHide || !_isDockRevealed)
        {
            return;
        }

        _collapseTimer ??= CreateCollapseTimer();
        _collapseTimer.Stop();
        _collapseTimer.Start();
    }

    private DispatcherQueueTimer CreateCollapseTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = AutoHideCollapseDelay;
        timer.IsRepeating = false;
        timer.Tick += (sender, _) =>
        {
            sender.Stop();
            CollapseAutoHideDock();
        };

        return timer;
    }

    private void StopCollapseTimer()
    {
        _collapseTimer?.Stop();
    }

    private void StartRevealPollTimer()
    {
        _revealPollTimer ??= CreateRevealPollTimer();
        _revealPollTimer.Start();
    }

    private void StopRevealPollTimer()
    {
        _revealPollTimer?.Stop();
    }

    private DispatcherQueueTimer CreateRevealPollTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = RevealPollInterval;
        timer.IsRepeating = true;
        timer.Tick += (_, _) => PollCursorForReveal();
        return timer;
    }

    private void PollCursorForReveal()
    {
        if (_appBarMode != DockAppBarMode.AutoHide || _isDockRevealed)
        {
            StopRevealPollTimer();
            return;
        }

        if (!PInvoke.GetCursorPos(out var cursor))
        {
            return;
        }

        if (_revealArea.Contains(cursor.X, cursor.Y))
        {
            RevealAutoHideDock(immediate: false);
            ScheduleCollapseAutoHideDock();
        }
    }

    private void SlideDock(bool immediate)
    {
        if (immediate || !MotionPreferences.AreAnimationsEnabled(_settingsService.Settings.DisableAnimations, _uiSettings.AnimationsEnabled))
        {
            FinishSlide();
            return;
        }

        // If the pointer returns during collapse, reverse from the current frame.
        _slideStart = _visibleFraction;
        _slideStopwatch.Restart();
        if (_slideTimer is null)
        {
            _slideTimer = DispatcherQueue.CreateTimer();
            _slideTimer.Interval = SlideFrameInterval;
            _slideTimer.Tick += (_, _) => OnSlideTimerTick();
        }

        _slideTimer.Start();
    }

    private void OnSlideTimerTick()
    {
        if (!_slideStopwatch.IsRunning)
        {
            return;
        }

        var distance = _isDockRevealed ? 1 - _slideStart : _slideStart;
        var duration = _isDockRevealed ? SlideRevealDuration : SlideCollapseDuration;
        var elapsed = _slideStopwatch.Elapsed.TotalMilliseconds;
        if (elapsed >= duration.TotalMilliseconds * distance)
        {
            FinishSlide();
            return;
        }

        var t = elapsed / (duration.TotalMilliseconds * distance);
        var fraction = _isDockRevealed ? 1 - (distance * Math.Pow(1 - t, 3)) : distance * (1 - (t * t * t));
        var (dx, dy, region) = DockAutoHideSlide.GetFrame(_revealedRect, EffectiveSide, fraction);
        var previous = DockAutoHideSlide.GetFrame(_revealedRect, EffectiveSide, _visibleFraction);
        _visibleFraction = fraction;
        if (dx == previous.OffsetX && dy == previous.OffsetY)
        {
            return;
        }

        // Keep the HWND entirely on its monitor. Even a clipped HWND can switch DPI
        // halfway through a slide if its center crosses onto a neighboring display.
        var firstReveal = _isDockRevealed && !_hasSlideRegion;
        var scale = Root.XamlRoot.RasterizationScale;
        _slideTransform.X = dx / scale;
        _slideTransform.Y = dy / scale;
        if (!WindowRegion.Set(_hwnd, region.left, region.top, region.right, region.bottom))
        {
            FinishSlide();
            return;
        }

        _hasSlideRegion = true;
        if (firstReveal)
        {
            PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            EnsureMouseLeaveTracking();
        }
    }

    private void FinishSlide()
    {
        _slideTimer?.Stop();
        _slideStopwatch.Stop();
        _visibleFraction = _isDockRevealed ? 1 : 0;
        if (!_isDockRevealed)
        {
            PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_HIDE);
        }

        _slideTransform.X = 0;
        _slideTransform.Y = 0;
        if (_hasSlideRegion)
        {
            _hasSlideRegion = !WindowRegion.Clear(_hwnd);
        }

        if (_isDockRevealed)
        {
            PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            EnsureMouseLeaveTracking();
        }
    }

    private void EnsureMouseLeaveTracking()
    {
        if (_trackingMouseLeave)
        {
            return;
        }

        var track = new TRACKMOUSEEVENT
        {
            cbSize = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(),
            dwFlags = TRACKMOUSEEVENT_FLAGS.TME_LEAVE,
            hwndTrack = _hwnd,
            dwHoverTime = 0,
        };

        if (PInvoke.TrackMouseEvent(ref track))
        {
            _trackingMouseLeave = true;
        }
    }

    private void QueueWorkAreaChange()
    {
        // Shell callbacks can arrive synchronously while another dock is reserving space.
        if (!_workAreaChangeQueued && !_isDisposed)
        {
            _workAreaChangeQueued = DispatcherQueue.TryEnqueue(HandleWorkAreaChanged);
        }
    }

    private void HandleWorkAreaChanged()
    {
        _workAreaChangeQueued = false;
        if (_isDisposed || _appBarMode == DockAppBarMode.None)
        {
            return;
        }

        if (_autoHideRegistration is not null)
        {
            var taskbarConflict = IsTaskbarAutoHideOnSameEdge(EffectiveSide);
            if (taskbarConflict && _appBarMode == DockAppBarMode.AutoHide)
            {
                DestroyAppBar();
                CreateAppBar(_hwnd);
                return;
            }

            if (_appBarMode == DockAppBarMode.Pinned && _autoHideRegistration.TryRecover(taskbarConflict, _appBarData.rc))
            {
                ActivateAutoHide();
                return;
            }
        }

        UpdateWindowPosition();
    }

    private void HandleMouseMoveForAutoHide()
    {
        if (_appBarMode != DockAppBarMode.AutoHide)
        {
            return;
        }

        // The poll timer handles reveal when the dock is collapsed/hidden.
        // WM_MOUSEMOVE only arrives when the dock is visible (revealed),
        // so we just reset the collapse timer to keep it open while active.
        if (!_isDockRevealed)
        {
            return;
        }

        StopCollapseTimer();
        EnsureMouseLeaveTracking();
    }

    private void HandleMouseLeaveForAutoHide()
    {
        _trackingMouseLeave = false;

        if (_appBarMode != DockAppBarMode.AutoHide)
        {
            return;
        }

        ScheduleCollapseAutoHideDock();
    }

    private void HandleDeactivationForAutoHide()
    {
        if (_appBarMode != DockAppBarMode.AutoHide)
        {
            return;
        }

        // When the dock loses activation, the palette (if opened from dock) is closing
        _paletteOpenedFromDock = false;
        ScheduleCollapseAutoHideDock();
    }

    private LRESULT CustomWndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg == PInvoke.WM_SETTINGCHANGE)
        {
            if (wParam == (uint)SYSTEM_PARAMETERS_INFO_ACTION.SPI_SETWORKAREA)
            {
                QueueWorkAreaChange();
            }
        }
        else if (msg == PInvoke.WM_MOUSEMOVE)
        {
            HandleMouseMoveForAutoHide();
        }
        else if (msg == PInvoke.WM_MOUSELEAVE)
        {
            HandleMouseLeaveForAutoHide();
        }
        else if (msg == PInvoke.WM_ACTIVATEAPP && wParam.Value == 0)
        {
            HandleDeactivationForAutoHide();
        }
        else if (msg == PInvoke.WM_ACTIVATE && (wParam.Value & 0xFFFF) == PInvoke.WA_INACTIVE)
        {
            HandleDeactivationForAutoHide();
        }

        // Prevent close, minimize, and maximize system commands.
        else if (msg == PInvoke.WM_SYSCOMMAND)
        {
            var command = (int)(wParam.Value & 0xFFF0);
            if (command == PInvoke.SC_CLOSE || command == PInvoke.SC_MINIMIZE || command == PInvoke.SC_MAXIMIZE)
            {
                return new LRESULT(0);
            }
        }

        // Stop min/max on WM_WINDOWPOSCHANGING too
        else if (msg == PInvoke.WM_WINDOWPOSCHANGING)
        {
            unsafe
            {
                var pWindowPos = (WINDOWPOS*)lParam.Value;

                // Check if the window is being hidden (minimized) or if flags suggest minimize/maximize.
                // Allow hiding when auto-hide is collapsing the dock intentionally.
                if ((pWindowPos->flags & SET_WINDOW_POS_FLAGS.SWP_HIDEWINDOW) != 0
                    && !(_appBarMode == DockAppBarMode.AutoHide && !_isDockRevealed))
                {
                    // Prevent hiding the window (minimize)
                    pWindowPos->flags &= ~SET_WINDOW_POS_FLAGS.SWP_HIDEWINDOW;
                    pWindowPos->flags |= SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW;
                }

                // Additional check: if the window position suggests it's being minimized or maximized
                // by checking for dramatic size changes
                if (pWindowPos->cx <= 0 || pWindowPos->cy <= 0)
                {
                    // Prevent zero or negative size changes (minimize)
                    pWindowPos->flags |= SET_WINDOW_POS_FLAGS.SWP_NOSIZE;
                }
            }
        }

        // Handle WM_SIZE to prevent minimize/maximize state changes
        else if (msg == PInvoke.WM_SIZE)
        {
            var sizeType = (int)wParam.Value;
            if (sizeType == PInvoke.SIZE_MINIMIZED || sizeType == PInvoke.SIZE_MAXIMIZED)
            {
                // Block the size change by not calling the original window procedure
                return new LRESULT(0);
            }
        }

        // Handle WM_SHOWWINDOW to prevent hiding (minimize)
        else if (msg == PInvoke.WM_SHOWWINDOW)
        {
            var isBeingShown = wParam.Value != 0;
            if (!isBeingShown && !(_appBarMode == DockAppBarMode.AutoHide && !_isDockRevealed))
            {
                // Prevent hiding the window (unless auto-hide is intentionally collapsing)
                return new LRESULT(0);
            }
        }

        // Handle double-click on title bar (non-client area)
        else if (msg == PInvoke.WM_NCLBUTTONDBLCLK)
        {
            var hitTest = (int)wParam.Value;
            if (hitTest == PInvoke.HTCAPTION)
            {
                // Block double-click on title bar to prevent maximize
                return new LRESULT(0);
            }
        }

        // Handle WM_GETMINMAXINFO to allow the dock to be smaller than
        // the default minimum window size (SM_CYMINTRACK ~36px).
        else if (msg == PInvoke.WM_GETMINMAXINFO)
        {
            // Call the original WndProc first so it fills default values,
            // then override the minimum tracking size.
            var result = PInvoke.CallWindowProc(_originalWndProc, hwnd, msg, wParam, lParam);
            unsafe
            {
                var minMaxInfo = (MINMAXINFO*)lParam.Value;
                minMaxInfo->ptMinTrackSize.X = 1;
                minMaxInfo->ptMinTrackSize.Y = 1;
            }

            return result;
        }

        // Handle the AppBarMessage message
        // This is needed to update the position when the work area changes.
        // (notably, when the user toggles auto-hide taskbars)
        else if (msg == _callbackMessageId)
        {
            if (wParam.Value == PInvoke.ABN_POSCHANGED)
            {
                QueueWorkAreaChange();
            }
            else if (wParam.Value == PInvoke.ABN_FULLSCREENAPP)
            {
                _isFullScreenAppOpen = lParam != 0;
                if (_isFullScreenAppOpen)
                {
                    StopRevealPollTimer();
                    CollapseAutoHideDock(immediate: true);
                }
                else if (_appBarMode == DockAppBarMode.AutoHide && !_isDockRevealed)
                {
                    // Fullscreen app exited - restart edge detection
                    StartRevealPollTimer();
                }

                UpdateTopmostState();
            }
        }
        else if (msg == WM_TASKBAR_RESTART)
        {
            Logger.LogDebug("WM_TASKBAR_RESTART");

            DispatcherQueue.TryEnqueue(() =>
            {
                if (_appBarData.hWnd != IntPtr.Zero)
                {
                    DestroyAppBar();
                }

                CreateAppBar(_hwnd);
            });

            WeakReferenceMessenger.Default.Send<BringToTopMessage>(new(false));
        }

        // Call the original window procedure for all other messages
        return PInvoke.CallWindowProc(_originalWndProc, hwnd, msg, wParam, lParam);
    }

    void IRecipient<BringToTopMessage>.Receive(BringToTopMessage message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateTopmostState(message.BringToFront);
        });
    }

    public void Receive(QuitMessage message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            DestroyAppBar();

            this.Close();
        });
    }

    void IRecipient<RequestShowPaletteAtMessage>.Receive(RequestShowPaletteAtMessage message)
    {
        if (_isDisposed || message.OwnerHwnd != (nint)_hwnd)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _paletteOpenedFromDock = true;
            RevealAutoHideDock(immediate: true);
            RequestShowPaletteOnUiThread(message.PosDips);
        });
    }

    void IRecipient<ShowDockMonitorLabelsMessage>.Receive(ShowDockMonitorLabelsMessage message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isDisposed)
            {
                return;
            }

            if (message.Show)
            {
                ShowMonitorLabel();
            }
            else
            {
                HideMonitorLabel();
            }
        });
    }

    private void UpdateMonitorLabelTitle()
    {
        var monitor = _targetMonitor ?? _monitorService.GetPrimaryMonitor();
        var name = string.Empty;
        if (monitor is not null)
        {
            var config = _settings.MonitorConfigs.Find(c =>
                string.Equals(c.MonitorDeviceId, monitor.StableId, StringComparison.OrdinalIgnoreCase));
            name = DockMonitorDisplayName.Resolve(monitor, config);
        }

        MonitorLabelTeachingTip.Title = name;
    }

    private void ShowMonitorLabel()
    {
        UpdateMonitorLabelTitle();
        MonitorLabelTeachingTip.Target = Root;

        // Open the tip on the side opposite the dock alignment so it stays
        // within the bounds of the monitor the dock is on (e.g. a top dock
        // shows its tip below the bar).
        MonitorLabelTeachingTip.PreferredPlacement = EffectiveSide switch
        {
            DockSide.Top => TeachingTipPlacementMode.Bottom,
            DockSide.Bottom => TeachingTipPlacementMode.Top,
            DockSide.Left => TeachingTipPlacementMode.Right,
            DockSide.Right => TeachingTipPlacementMode.Left,
            _ => TeachingTipPlacementMode.Bottom,
        };

        MonitorLabelTeachingTip.IsOpen = true;
    }

    private void HideMonitorLabel()
    {
        MonitorLabelTeachingTip.IsOpen = false;
    }

    private void RequestShowPaletteOnUiThread(Point posDips)
    {
        // pos is relative to our root. We need to convert to absolute
        // virtual-screen coords.
        //
        // TransformToVisual(null) yields a point in the XamlRoot's coordinate
        // space (i.e. the window's client area in DIPs), NOT in screen space.
        // To get true screen coordinates we must offset by the window's
        // screen-space origin (GetWindowRect, which is in pixels). Without
        // this offset, X (for Top/Bottom docks) or Y (for Left/Right docks)
        // stays in window-local pixels and the palette ends up on the primary
        // monitor when the dock lives on a secondary monitor.
        var rootPosDips = Root.TransformToVisual(null).TransformPoint(new Point(0, 0));
        var screenPosDips = new Point(rootPosDips.X + posDips.X, rootPosDips.Y + posDips.Y);

        var dpi = PInvoke.GetDpiForWindow(_hwnd);
        var scaleFactor = dpi / 96.0;
        PInvoke.GetWindowRect(_hwnd, out var ourRect);

        var screenPosPixels = new Point(
            ourRect.left + (screenPosDips.X * scaleFactor),
            ourRect.top + (screenPosDips.Y * scaleFactor));

        // Use monitor-specific bounds when available
        // Note: we compute the quadrant in monitor-local coordinates, but
        // keep screenPosPixels in absolute virtual-screen coordinates. Mixing
        // the two below (when only one axis is overridden from ourRect, which
        // is in virtual-screen coords) produced an off-screen final position
        // on secondary monitors.
        int screenWidth, screenHeight;
        double localX, localY;
        if (_targetMonitor is not null)
        {
            screenWidth = _targetMonitor.Bounds.Width;
            screenHeight = _targetMonitor.Bounds.Height;
            localX = screenPosPixels.X - _targetMonitor.Bounds.Left;
            localY = screenPosPixels.Y - _targetMonitor.Bounds.Top;
        }
        else
        {
            screenWidth = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSCREEN);
            screenHeight = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYSCREEN);
            localX = screenPosPixels.X;
            localY = screenPosPixels.Y;
        }

        // Now we're going to find the best position for the palette.

        // We want to anchor the palette on the dock side.
        // on the top:
        //   - anchor to the top, left if we're on the left half of the screen
        //   - anchor to the top, right if we're on the right half of the screen
        // On the left:
        //   - anchor to the top, left if we're on the top half of the screen
        //   - anchor to the bottom, left if we're on the bottom half of the screen
        // On the right:
        //   - anchor to the top, right if we're on the top half of the screen
        //   - anchor to the bottom, right if we're on the bottom half of the screen
        // On the bottom:
        //   - anchor to the bottom, left if we're on the left half of the screen
        //   - anchor to the bottom, right if we're on the right half of the screen
        var onTopHalf = localY < screenHeight / 2;
        var onLeftHalf = localX < screenWidth / 2;
        var onRightHalf = !onLeftHalf;
        var onBottomHalf = !onTopHalf;

        var anchorPoint = EffectiveSide switch
        {
            DockSide.Top => onLeftHalf ? AnchorPoint.TopLeft : AnchorPoint.TopRight,
            DockSide.Bottom => onLeftHalf ? AnchorPoint.BottomLeft : AnchorPoint.BottomRight,
            DockSide.Left => onTopHalf ? AnchorPoint.TopLeft : AnchorPoint.BottomLeft,
            DockSide.Right => onTopHalf ? AnchorPoint.TopRight : AnchorPoint.BottomRight,
            _ => AnchorPoint.TopLeft,
        };

        // we also need to slide the anchor point a bit away from the dock
        var paddingDips = 8;
        var paddingPixels = paddingDips * scaleFactor;

        // Depending on the side we're on, we need to offset differently
        switch (EffectiveSide)
        {
            case DockSide.Top:
                screenPosPixels.Y = ourRect.bottom + paddingPixels;
                break;
            case DockSide.Bottom:
                screenPosPixels.Y = ourRect.top - paddingPixels;
                break;
            case DockSide.Left:
                screenPosPixels.X = ourRect.right + paddingPixels;
                break;
            case DockSide.Right:
                screenPosPixels.X = ourRect.left - paddingPixels;
                break;
        }

        // Now that we know the anchor corner, and where to attempt to place it, we can
        // ask the palette to show itself there.
        WeakReferenceMessenger.Default.Send<ShowPaletteAtMessage>(new(screenPosPixels, anchorPoint));
    }

    public DockWindowViewModel WindowViewModel => _windowViewModel;

    public string? MonitorDeviceId => viewModel.MonitorDeviceId;

    public void Dispose()
    {
        Cleanup();
        GC.SuppressFinalize(this);
    }

    private void DockWindow_Closed(object sender, WindowEventArgs args)
    {
        Dispose();
    }

    private void Cleanup()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        StopThemeTransition();

        _settingsService?.SettingsChanged -= SettingsChangedHandler;

        Activated -= DockWindow_Activated;
        Root.PreviewKeyDown -= Root_PreviewKeyDown;
        _themeService.ThemeChanged -= ThemeService_ThemeChanged;
        _themeService.DockThemeChanging -= CaptureDockAsync;
        WeakReferenceMessenger.Default.UnregisterAll(this);

        StopCollapseTimer();
        DisposeBackdrop();
        _dock.Dispose();

        // Remove our app bar registration
        if (_appBarData.hWnd != IntPtr.Zero)
        {
            DestroyAppBar();
        }

        // Unhook the window procedure
        ShowDesktop.RemoveHook();
    }
}

// Thank you to https://stackoverflow.com/a/35422795/1481137
internal static class ShowDesktop
{
    private const string WORKERW = "WorkerW";
    private const string PROGMAN = "Progman";

    private static WINEVENTPROC? _hookProc;
    private static IntPtr _hookHandle = IntPtr.Zero;

    public static void AddHook(Window window)
    {
        if (IsHooked)
        {
            return;
        }

        IsHooked = true;

        _hookProc = (WINEVENTPROC)WinEventCallback;
        _hookHandle = PInvoke.SetWinEventHook(PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND, HMODULE.Null, _hookProc, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT);
    }

    public static void RemoveHook()
    {
        if (!IsHooked)
        {
            return;
        }

        IsHooked = false;

        PInvoke.UnhookWinEvent((HWINEVENTHOOK)_hookHandle);
        _hookProc = null;
        _hookHandle = IntPtr.Zero;
    }

    private static string GetWindowClass(HWND hwnd)
    {
        unsafe
        {
            fixed (char* c = new char[32])
            {
                _ = PInvoke.GetClassName(hwnd, (PWSTR)c, 32);
                return new string(c);
            }
        }
    }

    internal delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    private static void WinEventCallback(
        HWINEVENTHOOK hWinEventHook,
        uint eventType,
        HWND hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (eventType == PInvoke.EVENT_SYSTEM_FOREGROUND)
        {
            var @class = GetWindowClass(hwnd);
            var bringToFront = string.Equals(@class, WORKERW, StringComparison.Ordinal) || string.Equals(@class, PROGMAN, StringComparison.Ordinal);
            if (bringToFront)
            {
                Logger.LogDebug("ShowDesktop invoked. Bring us back");
            }

            WeakReferenceMessenger.Default.Send<BringToTopMessage>(new(bringToFront));
        }
    }

    public static bool IsHooked { get; private set; }
}

internal sealed record BringToTopMessage(bool BringToFront);

internal sealed record RequestShowPaletteAtMessage(Point PosDips, IntPtr OwnerHwnd);

internal sealed record ShowDockMonitorLabelsMessage(bool Show);

internal sealed record ShowPaletteAtMessage(Point PosPixels, AnchorPoint Anchor);

internal enum AnchorPoint
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

#pragma warning restore SA1402 // File may only contain a single type
