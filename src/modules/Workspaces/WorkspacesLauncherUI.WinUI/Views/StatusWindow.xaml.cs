// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

using ManagedCommon;
using Microsoft.PowerToys.Common.UI.Controls.Window;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

using WorkspacesLauncherUI.Helpers;
using WorkspacesLauncherUI.ViewModels;
using WorkspacesLauncherUI.Views;

namespace WorkspacesLauncherUI
{
    /// <summary>
    /// Status window showing workspace launch progress.
    /// Hosts <see cref="StatusPage"/> which owns the ViewModel and renders the app list.
    /// </summary>
    public sealed partial class StatusWindow : Window
    {
        internal const int DefaultWindowWidthDip = 360;
        internal const int DefaultWindowHeightDip = 340;

        private readonly IntPtr _hwnd;
        private bool _closed;

        public StatusWindow(MainViewModel mainViewModel)
        {
            this.InitializeComponent();
            RootGrid.FlowDirection = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            StatusPageView.Initialize(mainViewModel);

            // Set title from resources before configuring the custom title bar
            string title;
            try
            {
                title = ResourceLoaderInstance.ResourceLoader?.GetString("LauncherWindowTitle");
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to load window title resource: " + ex.Message);
                title = null;
            }

            if (string.IsNullOrEmpty(title))
            {
                title = "Workspaces";
            }

            this.Title = title;
            AppTitleBar.Title = title;

            _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
            TitleBarHelper.SetPreferredTheme(this);
            WindowHelpers.ForceTopBorder1PixelInsetOnWindows10(_hwnd);
            ThemeHelpers.SetImmersiveDarkMode(_hwnd, RootGrid.ActualTheme == ElementTheme.Dark);
            RootGrid.ActualThemeChanged += RootGrid_ActualThemeChanged;

            // Configure window size and behavior
            var appWindow = this.AppWindow;
            var dpi = GetDpiForWindow(_hwnd);
            var scale = (dpi == 0 ? 96 : dpi) / 96.0;
            var width = (int)(DefaultWindowWidthDip * scale);
            var height = (int)(DefaultWindowHeightDip * scale);
            var displayArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Nearest);
            if (displayArea != null)
            {
                width = Math.Min(width, displayArea.WorkArea.Width);
                height = Math.Min(height, displayArea.WorkArea.Height);
            }

            appWindow.Resize(new Windows.Graphics.SizeInt32(width, height));
            appWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Workspaces", "Workspaces.ico"));

            if (appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = false;
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = false;
                presenter.IsAlwaysOnTop = true;
            }

            StatusPageView.CloseRequested += StatusPage_CloseRequested;

            this.Closed += Window_Closed;

            // Center on screen
            CenterOnScreen(appWindow);
        }

        private void RootGrid_ActualThemeChanged(FrameworkElement sender, object args)
        {
            if (!_closed)
            {
                ThemeHelpers.SetImmersiveDarkMode(_hwnd, RootGrid.ActualTheme == ElementTheme.Dark);
            }
        }

        private static void CenterOnScreen(AppWindow appWindow)
        {
            var displayArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Nearest);
            if (displayArea != null)
            {
                var bounds = WindowPlacement.GetCenteredBounds(displayArea.WorkArea, appWindow.Size);
                appWindow.Move(new Windows.Graphics.PointInt32(bounds.X, bounds.Y));
            }
        }

        private void StatusPage_CloseRequested(object sender, EventArgs e)
        {
            Close();
        }

        private void Window_Closed(object sender, WindowEventArgs args)
        {
            if (StatusPageView.ViewModel?.IsCancellationPending == true)
            {
                args.Handled = true;
                return;
            }

            _closed = true;
            RootGrid.ActualThemeChanged -= RootGrid_ActualThemeChanged;
            StatusPageView.ViewModel?.Dispose();
            (Application.Current as App)?.OnMainWindowClosed();
        }

        [LibraryImport("user32.dll")]
        private static partial uint GetDpiForWindow(IntPtr window);
    }
}
