// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// What the engine's reusable windows, for a question and for a choice, share: Text Expander's icon and name in a
/// title bar that follows the theme, a dialog's frame above the app being typed into and out of the taskbar and Alt+Tab,
/// and a size and place on the screen with that app's caret. Used on the prompt thread only.
/// </summary>
internal sealed class PromptWindowChrome
{
    private const string IconFileName = "PowerToys.TextExpander.ico";

    // Loaded once for every window. AppWindow.SetIcon(path) loads the icon again for each window and keeps it after the
    // window closes: a USER object and three GDI objects each time.
    private static readonly Lazy<IconId?> WindowIcon = new(LoadWindowIcon);

    private readonly Window _window;
    private IntPtr _target;
    private RectInt32 _workArea;
    private bool _allowClose;

    /// <param name="window">The WinUI window decorated by this chrome.</param>
    /// <param name="target">The window being typed into. The window opens on the screen with its caret.</param>
    /// <param name="titleBar">The custom title bar element.</param>
    /// <param name="titleBarIcon">The title bar icon image.</param>
    /// <param name="titleText">The title bar caption text block.</param>
    public PromptWindowChrome(Window window, IntPtr target, UIElement titleBar, Image titleBarIcon, TextBlock titleText)
    {
        _window = window;
        _target = target;
        Handle = WinRT.Interop.WindowNative.GetWindowHandle(window);

        window.Title = PromptText.Title;
        titleText.Text = PromptText.Title;
        string icon = Path.Combine(AppContext.BaseDirectory, IconFileName);
        if (File.Exists(icon))
        {
            titleBarIcon.Source = new BitmapImage(new Uri(icon));
        }

        if (WindowIcon.Value is { } iconId)
        {
            window.AppWindow.SetIcon(iconId);
        }

        window.ExtendsContentIntoTitleBar = true;
        window.SetTitleBar(titleBar);
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            // The close button follows the theme too, as in PowerToys' other utilities (TitleBarHelper).
            window.AppWindow.TitleBar.PreferredTheme = PromptApp.ThemeOverride switch
            {
                ApplicationTheme.Light => TitleBarTheme.Light,
                ApplicationTheme.Dark => TitleBarTheme.Dark,
                _ => TitleBarTheme.UseDefaultAppMode,
            };
        }

        // A dialog: no resizing, minimizing or maximizing; above the app it types into; and, like the
        // box it replaces, not in the taskbar or Alt+Tab.
        OverlappedPresenter presenter = OverlappedPresenter.CreateForDialog();
        presenter.IsAlwaysOnTop = true;
        window.AppWindow.SetPresenter(presenter);
        window.AppWindow.IsShownInSwitchers = false;
    }

    public IntPtr Handle { get; }

    /// <summary>Updates the target window before showing this reusable dialog on the target's monitor.</summary>
    public void SetTarget(IntPtr target) => _target = target;

    /// <summary>Shows the window and brings it in front of the app the user was typing in.</summary>
    public void Open()
    {
        _window.AppWindow.Show();
        _window.Activate();
        _ = WindowFocus.Force(Handle);
    }

    /// <summary>Hides the window without destroying its native WinUI title bar or visual tree.</summary>
    public void Hide()
    {
        try
        {
            _window.AppWindow.Hide();
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException)
        {
            // Already gone.
        }
    }

    /// <summary>Allows the window to close permanently during host shutdown.</summary>
    public void CloseForShutdown()
    {
        _allowClose = true;
        try
        {
            _window.Close();
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException)
        {
            // Already gone.
        }
    }

    /// <summary>
    /// Intercepts frame close requests (close button or Alt+F4) to hide instead of destroying the window,
    /// calling <paramref name="closing"/>, and calls <paramref name="closed"/> if the window is actually destroyed.
    /// </summary>
    public void OnClose(Action closing, Action closed)
    {
        AppWindow appWindow = _window.AppWindow;
        TypedEventHandler<AppWindow, AppWindowClosingEventArgs> onClosing = (_, args) =>
        {
            if (!_allowClose)
            {
                args.Cancel = true;
            }

            closing();
        };
        TypedEventHandler<object, WindowEventArgs>? onClosed = null;
        onClosed = (_, _) =>
        {
            // AppWindow isn't a XAML object, so it would keep its handler, and with it the closed window.
            _window.Closed -= onClosed;
            try
            {
                appWindow.Closing -= onClosing;
            }
            catch (Exception ex) when (ex is COMException or ObjectDisposedException)
            {
                // Gone with the window.
            }

            closed();
        };

        appWindow.Closing += onClosing;
        _window.Closed += onClosed;
    }

    /// <summary>
    /// Sizes the window and centers it, a little above the middle, on the screen <see cref="PromptScreen"/> picks: the one
    /// with the caret in the window being typed into, or that window's, or the pointer's if that window has gone.
    /// </summary>
    public void Place(double widthDip, double heightDip)
    {
        IntPtr monitor;
        DisplayArea area;
        PromptScreen.Choice screen = PromptScreen.Choose(_target);
        if (screen.Basis == PromptScreen.Basis.Window)
        {
            monitor = Native.MonitorFromWindow(_target, Native.MONITOR_DEFAULTTONEAREST);
            area = DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_target), DisplayAreaFallback.Nearest);
        }
        else
        {
            monitor = Native.MonitorFromPoint(screen.Point, Native.MONITOR_DEFAULTTONEAREST);
            area = DisplayArea.GetFromPoint(new PointInt32(screen.Point.X, screen.Point.Y), DisplayAreaFallback.Nearest);
        }

        double scale = Native.GetDpiForMonitor(monitor, Native.MDT_EFFECTIVE_DPI, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1.0;
        _workArea = area.WorkArea;

        // Onto that screen first, so a change of scale on the way doesn't resize it afterwards. Then the
        // outer size from the real frame: the client area includes the title bar, so AppWindow.ResizeClient,
        // which leaves room for a system caption, would make the window that much too tall.
        AppWindow appWindow = _window.AppWindow;
        appWindow.Move(new PointInt32(_workArea.X, _workArea.Y));
        SizeInt32 window = appWindow.Size;
        _ = Native.GetClientRect(Handle, out Native.RECT client);
        appWindow.Resize(new SizeInt32(
            PromptWindowSize.WindowPixels(window.Width, client.Right - client.Left, widthDip, scale, _workArea.Width),
            PromptWindowSize.WindowPixels(window.Height, client.Bottom - client.Top, heightDip, scale, _workArea.Height)));
        Center();
    }

    /// <summary>
    /// Sizes the window to its laid-out content: the title bar row, text that wraps, and larger text from
    /// Accessibility settings, at the scale the window actually has.
    /// </summary>
    public void FitToContent(FrameworkElement root)
    {
        if (root.XamlRoot is not { } xamlRoot)
        {
            return;
        }

        double scale = xamlRoot.RasterizationScale;
        if (scale <= 0 || xamlRoot.Size.Width <= 0)
        {
            return;
        }

        root.Measure(new global::Windows.Foundation.Size(xamlRoot.Size.Width, double.PositiveInfinity));

        SizeInt32 window = _window.AppWindow.Size;
        int height = PromptWindowSize.WindowPixels(window.Height, (int)Math.Round(xamlRoot.Size.Height * scale), root.DesiredSize.Height, scale, _workArea.Height);
        if (height != window.Height)
        {
            _window.AppWindow.Resize(new SizeInt32(window.Width, height));
            Center();
        }
    }

    /// <summary>Centers the window across, and a third of the way down, the screen's work area.</summary>
    private void Center()
    {
        SizeInt32 size = _window.AppWindow.Size;
        _window.AppWindow.Move(new PointInt32(_workArea.X + ((_workArea.Width - size.Width) / 2), _workArea.Y + ((_workArea.Height - size.Height) / 3)));
    }

    private static IconId? LoadWindowIcon()
    {
        string icon = Path.Combine(AppContext.BaseDirectory, IconFileName);
        IntPtr handle = File.Exists(icon) ? Native.LoadImageW(IntPtr.Zero, icon, Native.IMAGE_ICON, 0, 0, Native.LR_LOADFROMFILE | Native.LR_DEFAULTSIZE) : IntPtr.Zero;
        return handle == IntPtr.Zero ? null : Win32Interop.GetIconIdFromIcon(handle);
    }
}
