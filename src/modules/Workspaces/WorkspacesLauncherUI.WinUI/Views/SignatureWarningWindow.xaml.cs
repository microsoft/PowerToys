// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using ManagedCommon;
using Microsoft.PowerToys.Common.UI.Controls.Window;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.UI.Core;
using WorkspacesLauncherUI.Helpers;
using WorkspacesLauncherUI.Models;
using VirtualKey = Windows.System.VirtualKey;

namespace WorkspacesLauncherUI
{
    public sealed partial class SignatureWarningWindow : Window, ISignatureWarningWindow
    {
        private const double DesiredWidthDip = 600;
        private const double InitialHeightDip = 540;
        private const double MaxHeightDip = 700;

        private readonly SignatureWarningRequest _request;
        private readonly IntPtr _windowHandle;
        private readonly IntPtr _owner;
        private readonly RectInt32? _ownerBounds;
        private readonly CopyErrorDialogController _copyErrorController = new CopyErrorDialogController();
        private bool _readyForChoice;
        private bool _dismissedByOwner;
        private bool _closed;
        private bool _rendered;
        private bool _resizePending;
        private bool _pendingBringDetailsIntoView;

        public SignatureWarningWindow(SignatureWarningRequest request)
        {
            _request = request;
            InitializeComponent();
            Root.DataContext = request;
            var title = string.IsNullOrEmpty(request.Title) ? "Workspaces" : request.Title;
            Title = title;
            AppTitleBar.Title = title;
            Root.Language = CultureInfo.CurrentUICulture.IetfLanguageTag;
            Root.FlowDirection = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

            _windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
            TitleBarHelper.SetPreferredTheme(this);
            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Workspaces", "Workspaces.ico"));
            WindowHelpers.ForceTopBorder1PixelInsetOnWindows10(_windowHandle);
            ThemeHelpers.SetImmersiveDarkMode(_windowHandle, Root.ActualTheme == ElementTheme.Dark);
            Root.ActualThemeChanged += Root_ActualThemeChanged;

            var owner = (Application.Current as App)?.MainWindow;
            var displayId = AppWindow.Id;
            if (owner != null)
            {
                _owner = WinRT.Interop.WindowNative.GetWindowHandle(owner);
                SetWindowLongPtrW(_windowHandle, -8, _owner);
                var ownerAppWindow = owner.AppWindow;
                displayId = ownerAppWindow.Id;
                var ownerPosition = ownerAppWindow.Position;
                var ownerSize = ownerAppWindow.Size;
                _ownerBounds = new RectInt32(ownerPosition.X, ownerPosition.Y, ownerSize.Width, ownerSize.Height);
            }

            AppWindow.IsShownInSwitchers = _owner == IntPtr.Zero;

            var display = DisplayArea.GetFromWindowId(displayId, DisplayAreaFallback.Nearest);
            var dpi = GetDpiForWindow(_owner != IntPtr.Zero ? _owner : _windowHandle);
            var scale = (dpi == 0 ? 96 : dpi) / 96.0;
            var initialSize = new SizeInt32((int)Math.Ceiling(DesiredWidthDip * scale), (int)Math.Ceiling(InitialHeightDip * scale));
            var bounds = WindowPlacement.GetCenteredBounds(display.WorkArea, initialSize, _ownerBounds);

            // A cross-monitor move can apply WM_DPICHANGED's suggested bounds; repeat to keep the requested physical size and position.
            AppWindow.MoveAndResize(bounds);
            AppWindow.MoveAndResize(bounds);
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = false;
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = false;
                presenter.IsAlwaysOnTop = true;
            }

            Root.Loaded += (_, _) =>
            {
                UpdateWindowHeightToContent(recenter: true);
                SkipButton.Focus(FocusState.Programmatic);
                CompositionTarget.Rendering += OnRendering;
            };
            Closed += (_, _) =>
            {
                _closed = true;
                Root.ActualThemeChanged -= Root_ActualThemeChanged;
                CompositionTarget.Rendering -= OnRendering;
                HideCopyErrorDialog();
                if (_owner != IntPtr.Zero)
                {
                    EnableWindow(_owner, true);
                }

                if (!_dismissedByOwner)
                {
                    ChoiceMade?.Invoke(this, false);
                }
            };
        }

        private void Root_ActualThemeChanged(FrameworkElement sender, object args)
        {
            if (!_closed)
            {
                ThemeHelpers.SetImmersiveDarkMode(_windowHandle, Root.ActualTheme == ElementTheme.Dark);
            }
        }

        private void ContentPanel_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ScheduleResize(recenter: !_rendered);
        }

        private void DetailsExpander_Expanding(Expander sender, ExpanderExpandingEventArgs args)
        {
            _pendingBringDetailsIntoView = true;
            ScheduleResize(recenter: false);
        }

        private void DetailsExpander_Collapsed(Expander sender, ExpanderCollapsedEventArgs args)
        {
            _pendingBringDetailsIntoView = false;
            ScheduleResize(recenter: false);
        }

        private void ScheduleResize(bool recenter)
        {
            if (_closed || _resizePending)
            {
                return;
            }

            _resizePending = true;
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                _resizePending = false;
                if (_closed)
                {
                    return;
                }

                UpdateWindowHeightToContent(recenter);
                if (_pendingBringDetailsIntoView && DetailsExpander.IsExpanded)
                {
                    _pendingBringDetailsIntoView = false;
                    DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                    {
                        if (!_closed && DetailsExpander.IsExpanded)
                        {
                            ContentScrollViewer.UpdateLayout();
                            if (ContentScrollViewer.ScrollableHeight > 0)
                            {
                                ContentScrollViewer.ChangeView(null, ContentScrollViewer.ScrollableHeight, null);
                            }
                        }
                    });
                }
            });
        }

        private void UpdateWindowHeightToContent(bool recenter)
        {
            if (_closed || AppWindow == null || ContentPanel.ActualHeight <= 0)
            {
                return;
            }

            var dpi = GetDpiForWindow(_windowHandle);
            var scale = Root.XamlRoot?.RasterizationScale is > 0
                ? Root.XamlRoot.RasterizationScale
                : (dpi == 0 ? 96 : dpi) / 96.0;

            var titleBarHeight = AppTitleBar.ActualHeight > 0 ? AppTitleBar.ActualHeight : 32;
            var actionsHeight = WarningActions.ActualHeight + WarningActions.Margin.Top + WarningActions.Margin.Bottom;
            var desiredClientHeightDip = titleBarHeight + BodyGrid.Padding.Top + BodyGrid.Padding.Bottom + ContentPanel.ActualHeight + actionsHeight;
            var nonClientHeightPx = Math.Max(0, AppWindow.Size.Height - AppWindow.ClientSize.Height);

            var desiredSize = WindowPlacement.GetAdaptiveWindowSize(
                DesiredWidthDip,
                desiredClientHeightDip,
                MaxHeightDip,
                nonClientHeightPx,
                scale);

            var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
            if (display == null)
            {
                return;
            }

            var targetBounds = recenter
                ? WindowPlacement.GetCenteredBounds(display.WorkArea, desiredSize, _ownerBounds)
                : WindowPlacement.GetAnchoredResizedBounds(display.WorkArea, AppWindow.Position, desiredSize);

            var currentPos = AppWindow.Position;
            var currentSize = AppWindow.Size;
            if (Math.Abs(targetBounds.X - currentPos.X) <= 1 &&
                Math.Abs(targetBounds.Y - currentPos.Y) <= 1 &&
                Math.Abs(targetBounds.Width - currentSize.Width) <= 1 &&
                Math.Abs(targetBounds.Height - currentSize.Height) <= 1)
            {
                return;
            }

            AppWindow.MoveAndResize(targetBounds);
        }

        public event EventHandler Rendered;

        public event EventHandler<bool> ChoiceMade;

        public bool IsVisible => !_closed && AppWindow.IsVisible;

        public Visibility EscapedDisplayVisibility => _request.HasEscapedDisplayValues ? Visibility.Visible : Visibility.Collapsed;

        public void Show()
        {
            if (_owner != IntPtr.Zero)
            {
                EnableWindow(_owner, false);
            }

            Activate();
        }

        private void OnRendering(object sender, object args)
        {
            CompositionTarget.Rendering -= OnRendering;
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (!_closed && !_dismissedByOwner && !_rendered && IsVisible)
                {
                    _rendered = true;
                    Rendered?.Invoke(this, EventArgs.Empty);
                }
            });
        }

        public void EnableRunChoice()
        {
            if (!_dismissedByOwner && !_closed)
            {
                _readyForChoice = true;
                RunAnywayButton.IsEnabled = true;
            }
        }

        public void DismissWithoutResponse()
        {
            _dismissedByOwner = true;
            _readyForChoice = false;
            RunAnywayButton.IsEnabled = false;
            HideCopyErrorDialog();
            CloseIfOpen();
        }

        private void RunAnyway_Click(object sender, RoutedEventArgs e)
        {
            if (_readyForChoice && !_dismissedByOwner && !_closed)
            {
                ChoiceMade?.Invoke(this, true);
            }
        }

        private void Skip_Click(object sender, RoutedEventArgs e) => CloseIfOpen();

        private void CloseIfOpen()
        {
            if (!_closed)
            {
                Close();
            }
        }

        private void HideCopyErrorDialog() =>
            _copyErrorController.HideIfOpen(exception => Logger.LogError("Unable to close Workspaces elevation warning copy-error dialog", exception));

        private static bool HasModifierKeys() =>
            IsKeyDown(VirtualKey.Control) ||
            IsKeyDown(VirtualKey.Menu) ||
            IsKeyDown(VirtualKey.Shift) ||
            IsKeyDown(VirtualKey.LeftWindows) ||
            IsKeyDown(VirtualKey.RightWindows);

        private static bool IsKeyDown(VirtualKey key) =>
            InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

        private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Escape)
            {
                if (SignatureWarningKeyboardHelper.ShouldTriggerSkipOnEscape(
                    _copyErrorController.IsOpen,
                    _dismissedByOwner || _closed,
                    e.Handled,
                    e.KeyStatus.WasKeyDown,
                    HasModifierKeys()))
                {
                    e.Handled = true;
                    CloseIfOpen();
                }

                return;
            }

            if (e.Key == VirtualKey.Enter)
            {
                var focusedElement = Root.XamlRoot != null ? FocusManager.GetFocusedElement(Root.XamlRoot) : null;
                if (SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(
                    e.OriginalSource,
                    focusedElement,
                    _copyErrorController.IsOpen,
                    _dismissedByOwner || _closed,
                    e.Handled,
                    e.KeyStatus.WasKeyDown,
                    HasModifierKeys()))
                {
                    e.Handled = true;
                    CloseIfOpen();
                }
            }
        }

        private async void CopyDetails_Click(object sender, RoutedEventArgs e)
        {
            if (_dismissedByOwner || _closed || _copyErrorController.IsOpen)
            {
                return;
            }

            try
            {
                var content = new DataPackage();
                content.SetText(_request.DetailsText);
                Clipboard.SetContent(content);
                Clipboard.Flush();
            }
            catch (Exception exception) when (exception is ExternalException || exception is InvalidOperationException)
            {
                Logger.LogError("Unable to copy Workspaces elevation warning details", exception);
                var xamlRoot = Root.IsLoaded ? Root.XamlRoot : null;
                await _copyErrorController.TryShowAsync(
                    canShow: !_dismissedByOwner && !_closed && xamlRoot != null,
                    createDialog: () =>
                    {
                        var dialog = new ContentDialog
                        {
                            XamlRoot = xamlRoot,
                            Title = Title,
                            Content = _request.CopyDetailsErrorText,
                            CloseButtonText = _request.CopyDetailsAcknowledgementText,
                            DefaultButton = ContentDialogButton.Close,
                        };
                        return (async () => { await dialog.ShowAsync(); }, dialog.Hide);
                    },
                    onError: showException => Logger.LogError("Unable to display Workspaces elevation warning copy-error dialog", showException));
            }
        }

        [LibraryImport("user32.dll")]
        private static partial uint GetDpiForWindow(IntPtr window);

        [LibraryImport("user32.dll")]
        private static partial IntPtr SetWindowLongPtrW(IntPtr window, int index, IntPtr value);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool EnableWindow(IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool enable);
    }
}
