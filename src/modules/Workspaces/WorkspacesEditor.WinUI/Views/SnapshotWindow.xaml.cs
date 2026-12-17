// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using CommunityToolkit.Mvvm.Messaging;
using ManagedCommon;
using Microsoft.PowerToys.Common.UI.Controls.Window;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;
using WinUIEx;
using WorkspacesEditor.Helpers;
using WorkspacesEditor.Messages;

namespace WorkspacesEditor.Views
{
    public sealed partial class SnapshotWindow : WindowEx
    {
        internal const int DialogWidthDip = 420;

        private bool _captured;
        private bool _suppressCancelNotification;
        private bool _isClosed;

        public SnapshotWindow()
        {
            this.InitializeComponent();

            this.Title = ResourceLoaderInstance.ResourceLoader?.GetString("SnapshotWindowTitle") ?? "Snapshot Creator";

            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Workspaces", "Workspaces.ico"));

            // Custom title bar
            ExtendsContentIntoTitleBar = true;
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
            }

            SetTitleBar(AppTitleBar);
            TitleBarHelper.SetPreferredTheme(this);
            WindowHelpers.ForceTopBorder1PixelInsetOnWindows10(WindowNative.GetWindowHandle(this));
            AppTitleBar.Title = this.Title;

            // Center the small dialog on screen within the display work area
            CenterOnScreenClamped();

            RootGrid.Loaded += OnRootGridLoaded;
            this.Closed += OnClosed;

            // Set focus to the Capture button when window loads
            this.Activated += (s, e) =>
            {
                if (_captured || _suppressCancelNotification || _isClosed || e.WindowActivationState == WindowActivationState.Deactivated)
                {
                    return;
                }

                SnapshotButton.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
            };

            // Handle Escape key to cancel
            this.Content.KeyDown += (s, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Escape && !_isClosed)
                {
                    this.Close();
                }
            };
        }

        private void OnRootGridLoaded(object sender, RoutedEventArgs e)
        {
            RootGrid.Loaded -= OnRootGridLoaded;
            if (_isClosed)
            {
                return;
            }

            SizeToContent();
        }

        private void SizeToContent()
        {
            if (_isClosed || AppWindow == null)
            {
                return;
            }

            var dpi = this.GetDpiForWindow();
            var scale = RootGrid.XamlRoot?.RasterizationScale is > 0
                ? RootGrid.XamlRoot.RasterizationScale
                : (dpi == 0 ? 96 : dpi) / 96.0;

            var availableWidth = AppWindow.ClientSize.Width > 0
                ? AppWindow.ClientSize.Width / scale
                : DialogWidthDip;

            AppTitleBar.Measure(new Windows.Foundation.Size(availableWidth, double.PositiveInfinity));
            ContentGrid.Measure(new Windows.Foundation.Size(availableWidth, double.PositiveInfinity));

            var nativeTitleBarHeight = AppWindowTitleBar.IsCustomizationSupported()
                ? AppWindow.TitleBar.Height / scale
                : 0;
            var titleBarHeight = Math.Max(AppTitleBar.DesiredSize.Height, nativeTitleBarHeight);
            var desiredClientHeight = titleBarHeight + ContentGrid.DesiredSize.Height;
            if (desiredClientHeight <= 0)
            {
                return;
            }

            var frameHeightPx = Math.Max(0, AppWindow.Size.Height - AppWindow.ClientSize.Height);
            var pixelWidth = (int)Math.Ceiling(DialogWidthDip * scale);
            var pixelHeight = (int)Math.Ceiling(desiredClientHeight * scale) + frameHeightPx;

            var displayArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
            if (displayArea != null)
            {
                pixelWidth = Math.Min(pixelWidth, displayArea.WorkArea.Width);
                pixelHeight = Math.Min(pixelHeight, displayArea.WorkArea.Height);
            }

            AppWindow.Resize(new SizeInt32(pixelWidth, pixelHeight));
            CenterOnScreenClamped();
        }

        private void CenterOnScreenClamped()
        {
            var displayArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
            if (displayArea == null)
            {
                this.CenterOnScreen();
                return;
            }

            var workArea = displayArea.WorkArea;
            var size = AppWindow.Size;
            var clampedWidth = Math.Min(size.Width, workArea.Width);
            var clampedHeight = Math.Min(size.Height, workArea.Height);
            if (clampedWidth != size.Width || clampedHeight != size.Height)
            {
                AppWindow.Resize(new SizeInt32(clampedWidth, clampedHeight));
                size = AppWindow.Size;
            }

            var maxX = Math.Max(workArea.X, workArea.X + workArea.Width - size.Width);
            var maxY = Math.Max(workArea.Y, workArea.Y + workArea.Height - size.Height);
            var x = Math.Clamp(workArea.X + ((workArea.Width - size.Width) / 2), workArea.X, maxX);
            var y = Math.Clamp(workArea.Y + ((workArea.Height - size.Height) / 2), workArea.Y, maxY);
            AppWindow.Move(new PointInt32(x, y));
        }

        private void SnapshotButtonClicked(object sender, RoutedEventArgs e)
        {
            if (_captured || _suppressCancelNotification || _isClosed)
            {
                return;
            }

            _captured = true;
            this.Close();
            StrongReferenceMessenger.Default.Send(new SnapshotCapturedMessage());
        }

        private void CancelButtonClicked(object sender, RoutedEventArgs e)
        {
            if (!_isClosed)
            {
                this.Close();
            }
        }

        internal void CloseWithoutNotification()
        {
            _suppressCancelNotification = true;
            if (!_isClosed)
            {
                this.Close();
            }
        }

        private void OnClosed(object sender, WindowEventArgs args)
        {
            _isClosed = true;
            RootGrid.Loaded -= OnRootGridLoaded;

            if (!_captured && !_suppressCancelNotification)
            {
                StrongReferenceMessenger.Default.Send(new SnapshotCancelledMessage());
            }
        }
    }
}
