// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Awake.Core;
using Awake.Properties;
using Awake.ViewModels;
using DesktopFlyouts;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.UI.Xaml;

namespace Awake
{
    /// <summary>
    /// Shows and hides the Awake flyout for the tray icon and the activation shortcut, resets it to
    /// the main page each time it opens, and runs the countdown while it is on screen. The flyout
    /// (<see cref="AwakeFlyout"/>) does the placement, the open and close transitions and the
    /// closing when it loses activation. Created on first use; must be used on the UI thread.
    /// </summary>
    internal sealed partial class AwakeFlyoutHost : IDisposable
    {
        // Delay the working-set trim after hide so quick toggles don't trigger aggressive
        // GC; cancel it on re-show. The trim only releases idle UI/heap pages back to the OS —
        // it has no effect on the keep-awake state (driven by SetThreadExecutionState in Manager).
        private static readonly TimeSpan MemoryTrimDelay = TimeSpan.FromSeconds(2);

        // Clicking the tray icon while the flyout is open first deactivates (and so closes) the
        // flyout, then delivers the click. Within this window, that click must not reopen it.
        private const long TrayClickSuppressMs = 1000;

        // The title DesktopFlyouts gives the window that hosts the flyout.
        private const string LibraryHostWindowTitle = "DesktopFlyoutHostWindow";

        private readonly AwakeFlyoutViewModel _viewModel;
        private readonly AwakeFlyout _flyout;
        private readonly DispatcherTimer _countdownTimer;
        private DesktopFlyoutTransitionState _state;
        private bool _hideRequested;
        private bool _resetOnOpening;
        private bool _hostWindowNamed;
        private long _suppressToggleUntil;
        private bool _disposed;

        public AwakeFlyoutHost()
        {
            _viewModel = new AwakeFlyoutViewModel(SettingsUtils.Default, AwakeApp.Current?.StartedFromPowerToys ?? true);

            _flyout = new AwakeFlyout();
            _flyout.Shell.Initialize(_viewModel);
            _flyout.Shell.CloseRequested += OnCloseRequested;
            _flyout.TransitionStateChanged += OnTransitionStateChanged;

            _countdownTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1),
            };
            _countdownTimer.Tick += OnCountdownTick;
        }

        public void Toggle()
        {
            if (_disposed)
            {
                return;
            }

            if (_flyout.TransitionState is DesktopFlyoutTransitionState.Opening or DesktopFlyoutTransitionState.Open)
            {
                Hide();
                return;
            }

            if (Environment.TickCount64 < _suppressToggleUntil)
            {
                // This click on the tray icon is what just closed the flyout.
                _suppressToggleUntil = 0;
                return;
            }

            Show();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            MemoryTrimmer.Cancel();
            _countdownTimer.Stop();
            _countdownTimer.Tick -= OnCountdownTick;
            _flyout.TransitionStateChanged -= OnTransitionStateChanged;
            _flyout.Shell.CloseRequested -= OnCloseRequested;
            _flyout.Dispose();
            _viewModel.Dispose();
        }

        private void Show()
        {
            if (_flyout.TransitionState == DesktopFlyoutTransitionState.Closed)
            {
                ResetContent();
            }
            else
            {
                // Still closing: the flyout reopens when the close transition ends, so reset it then
                // rather than while it is on its way out.
                _resetOnOpening = true;
            }

            _hideRequested = false;
            _flyout.Show(GetPosition());
        }

        private void Hide()
        {
            _hideRequested = true;
            _flyout.Hide();
        }

        // Each time the flyout opens it shows fresh state on the main page.
        private void ResetContent()
        {
            _resetOnOpening = false;
            MemoryTrimmer.Cancel();
            _viewModel.IsViewVisible = true;
            _viewModel.Refresh();
            _flyout.Shell.NavigateToLaunch();
        }

        private void OnTransitionStateChanged(object? sender, EventArgs e)
        {
            DesktopFlyoutTransitionState previous = _state;
            _state = _flyout.TransitionState;

            switch (_state)
            {
                case DesktopFlyoutTransitionState.Opening:
                    if (_resetOnOpening)
                    {
                        ResetContent();
                    }

                    _hideRequested = false;
                    NameHostWindow();
                    _flyout.Shell.SetFlyoutVisible(true);
                    _flyout.Shell.FocusContent();
                    _countdownTimer.Start();
                    break;

                case DesktopFlyoutTransitionState.Open:
                    _flyout.Shell.FocusContent();
                    break;

                case DesktopFlyoutTransitionState.Closing:
                case DesktopFlyoutTransitionState.Closed:
                    // The flyout closes itself when it loses activation. If that came from a click on
                    // the tray icon, the same click must not open it again.
                    if (previous is DesktopFlyoutTransitionState.Opening or DesktopFlyoutTransitionState.Open
                        && !_hideRequested && AwakeApp.Current?.IsTrayIconBeingClicked() == true)
                    {
                        _suppressToggleUntil = Environment.TickCount64 + TrayClickSuppressMs;
                    }

                    if (_state == DesktopFlyoutTransitionState.Closed)
                    {
                        _countdownTimer.Stop();
                        _viewModel.IsViewVisible = false;
                        _flyout.Shell.SetFlyoutVisible(false);
                        MemoryTrimmer.Schedule(MemoryTrimDelay);
                    }

                    break;
            }
        }

        private void OnCloseRequested(object? sender, EventArgs e) => Hide();

        private void OnCountdownTick(object? sender, object e) => _viewModel.UpdateCountdown();

        // Open above the tray icon and follow it while open. Without an icon position (e.g. the shell
        // was restarted), open in the corner of the screen under the pointer.
        private static DesktopFlyoutPosition GetPosition()
        {
            Rectangle? initialBounds = AwakeApp.Current?.GetTrayIconBounds();
            if (initialBounds is null)
            {
                return DesktopFlyoutPosition.InWorkArea(DesktopFlyoutWorkAreaPosition.BottomRight, DesktopFlyoutMonitorSelection.Cursor);
            }

            return DesktopFlyoutPosition.FromTrayIconBounds(() =>
            {
                // Reuse the bounds already looked up for the first placement, then ask the shell again.
                Rectangle? bounds = initialBounds;
                initialBounds = null;
                return bounds ?? AwakeApp.Current?.GetTrayIconBounds();
            });
        }

        // The library gives its host window a generic title; use the flyout's title instead, so screen
        // readers announce "PowerToys Awake" as they did for the previous flyout window.
        private void NameHostWindow()
        {
            if (_hostWindowNamed)
            {
                return;
            }

            uint processId = (uint)Environment.ProcessId;
            nint window = 0;
            while ((window = FindWindowExNative(0, window, null, LibraryHostWindowTitle)) != 0)
            {
                _ = GetWindowThreadProcessIdNative(window, out uint owner);
                if (owner == processId)
                {
                    _hostWindowNamed = SetWindowTextNative(window, Resources.AWAKE_FLYOUT_TITLE);
                    return;
                }
            }
        }

        [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial nint FindWindowExNative(nint hWndParent, nint hWndChildAfter, string? lpszClass, string? lpszWindow);

        [LibraryImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
        private static partial uint GetWindowThreadProcessIdNative(nint hWnd, out uint lpdwProcessId);

        [LibraryImport("user32.dll", EntryPoint = "SetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetWindowTextNative(nint hWnd, string lpString);
    }
}
