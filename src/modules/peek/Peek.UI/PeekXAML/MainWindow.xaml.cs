// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using ManagedCommon;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Peek.Common.Constants;
using Peek.Common.Extensions;
using Peek.Common.Helpers;
using Peek.FilePreviewer.Models;
using Peek.FilePreviewer.Previewers;
using Peek.UI.Extensions;
using Peek.UI.Helpers;
using Peek.UI.Models;
using Peek.UI.Native;
using Peek.UI.Telemetry.Events;
using Windows.Foundation;
using WinUIEx;

namespace Peek.UI
{
    /// <summary>
    /// An empty window that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class MainWindow : WindowEx, IDisposable
    {
        public MainWindowViewModel ViewModel { get; }

        private readonly ThemeListener? themeListener;
        private readonly IUserSettings userSettings;
        private readonly LaunchMonitorTarget _launchMonitorTarget = new();

        /// <summary>
        /// Whether the delete confirmation dialog is currently open. Used to ensure only one
        /// dialog is open at a time.
        /// </summary>
        private bool _isDeleteInProgress;
        private bool _exitAfterClose;
        private bool _pendingInitialShow;
        private bool _isPositioned;

        private IntPtr _keyboardHookHandle;
        private NativeMethods.LowLevelKeyboardProc? _keyboardHookProc;
        private Windows.Win32.Foundation.HWND _cachedWindowHandle;
        private int _navigationSessionId;

        public MainWindow()
        {
            InitializeComponent();
            this.Activated += PeekWindow_Activated;

            try
            {
                themeListener = new ThemeListener();
                themeListener.ThemeChanged += (_) => HandleThemeChange();
            }
            catch (Exception e)
            {
                Logger.LogError($"HandleThemeChange exception. Please install .NET 4.", e);
            }

            ViewModel = Application.Current.GetService<MainWindowViewModel>();

            TitleBarControl.SetTitleBarToWindow(this);
            ExtendsContentIntoTitleBar = true;
            WindowHelpers.ForceTopBorder1PixelInsetOnWindows10(this.GetWindowHandle());
            AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
            AppWindow.SetIcon("Assets/Peek/Icon.ico");

            AppWindow.Closing += AppWindow_Closing;

            userSettings = Application.Current.GetService<IUserSettings>();
            userSettings.Changed += UpdateWindowBySettings;
            UpdateWindowBySettings(null, EventArgs.Empty);
        }

        private void UpdateWindowBySettings(object? sender, EventArgs e)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                IsAlwaysOnTop = userSettings.AlwaysOnTop;
                IsShownInSwitchers = userSettings.ShowTaskbarIcon;
            });
        }

        private async void Content_KeyUp(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Delete)
            {
                e.Handled = true;
                await DeleteItem();
            }
        }

        private async Task DeleteItem()
        {
            if (ViewModel.CurrentItem == null ||
                _isDeleteInProgress ||
                !FilePreviewer.IsDisplayedPreviewCurrent(ViewModel.CurrentItem))
            {
                return;
            }

            try
            {
                _isDeleteInProgress = true;
                ViewModel.SuspendNavigation();

                if (userSettings.ConfirmFileDelete)
                {
                    if (await ShowDeleteConfirmationDialogAsync() == ContentDialogResult.Primary)
                    {
                        // Delete after asking for confirmation. Persist the "Don't warn again" choice if set.
                        ViewModel.DeleteItem(DeleteDontWarnCheckbox.IsChecked, this.GetWindowHandle());
                    }
                }
                else
                {
                    // Delete without confirmation.
                    ViewModel.DeleteItem(true, this.GetWindowHandle());
                }
            }
            finally
            {
                ViewModel.ResumeNavigation();
                _isDeleteInProgress = false;
            }
        }

        private async Task<ContentDialogResult> ShowDeleteConfirmationDialogAsync()
        {
            DeleteDontWarnCheckbox.IsChecked = false;
            DeleteConfirmationDialog.XamlRoot = Content.XamlRoot;

            return await DeleteConfirmationDialog.ShowAsync();
        }

        /// <summary>
        /// Toggling the window visibility and querying files when necessary.
        /// </summary>
        public void Toggle(bool firstActivation, SelectedItem selectedItem, bool exitAfterClose)
        {
            if (exitAfterClose)
            {
                _exitAfterClose = true;
            }

            var launchWindowHandle = GetLaunchWindowHandle(selectedItem);

            if (firstActivation)
            {
                // Establish the launch monitor's DPI before activation replaces Explorer
                // as the foreground window and before the first preview is sized.
                if (IsValidWindowHandle(launchWindowHandle))
                {
                    this.CenterOnMonitor(launchWindowHandle);
                }

                // Keep the newly created window cloaked until the first PreviewSizeChanged
                // resizes it, avoiding a visible jump from WinUI's default window dimensions.
                SetCloaked(true);
                Activate();
                _pendingInitialShow = true;
                Initialize(selectedItem, launchWindowHandle);

                if (ViewModel.CurrentItem == null)
                {
                    _pendingInitialShow = false;
                    this.Hide();
                    SetCloaked(false);
                }

                return;
            }

            if (DeleteConfirmationDialog.Visibility == Visibility.Visible)
            {
                DeleteConfirmationDialog.Hide();
            }

            if (AppWindow.IsVisible)
            {
                if (IsNewSingleSelectedItem(selectedItem))
                {
                    Initialize(selectedItem, launchWindowHandle);
                    if (ViewModel.CurrentItem != null && !_pendingInitialShow)
                    {
                        Activate(); // Brings existing window into focus in case it was previously minimized
                        WindowHelpers.BringToForeground(this.GetWindowHandle());
                    }
                }
                else
                {
                    Uninitialize();
                }
            }
            else
            {
                Initialize(selectedItem, launchWindowHandle);
            }
        }

        private void HandleThemeChange()
        {
            AppWindow appWindow = this.AppWindow;

            appWindow.TitleBar.ButtonForegroundColor = ThemeHelpers.GetAppTheme() == AppTheme.Light ? Colors.DarkSlateGray : Colors.White;
        }

        private void PeekWindow_Activated(object sender, WindowActivatedEventArgs args)
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
            {
                Interlocked.Increment(ref _navigationSessionId);
                ViewModel.CancelPendingNavigation();

                var userSettings = Application.Current.GetService<IUserSettings>();
                if (userSettings.CloseAfterLosingFocus)
                {
                    Uninitialize();
                }
            }
        }

        private void PreviousNavigationInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            _launchMonitorTarget.Clear();
            ViewModel.AttemptPreviousNavigation(byRow: sender.Key == Windows.System.VirtualKey.Up);
            args.Handled = true;
        }

        private void NextNavigationInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            _launchMonitorTarget.Clear();
            ViewModel.AttemptNextNavigation(byRow: sender.Key == Windows.System.VirtualKey.Down);
            args.Handled = true;
        }

        private void CloseInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            Uninitialize();
            args.Handled = true;
        }

        private void Initialize(SelectedItem selectedItem, Windows.Win32.Foundation.HWND launchWindowHandle)
        {
            var bootTime = new System.Diagnostics.Stopwatch();
            bootTime.Start();

            Interlocked.Increment(ref _navigationSessionId);
            _launchMonitorTarget.BeginInitialization((nint)launchWindowHandle);

            FilePreviewer.ShowFilePreviewTooltip = Application.Current.GetService<IUserSettings>().ShowFilePreviewTooltip;

            ViewModel.Initialize(selectedItem);

            // If no files were found (e.g., user is typing in rename/search box, or in virtual folders),
            // don't show anything - just return silently to avoid stealing focus
            if (ViewModel.CurrentItem == null)
            {
                _launchMonitorTarget.Clear();
                return;
            }

            // Reopening a hidden, unpinned window must move to the invoking monitor before reading
            // its DPI or showing, so delayed sizing does not fall back to the previous monitor.
            bool wasHidden = !AppWindow.IsVisible;
            if (wasHidden && !TitleBarControl.Pinned && IsValidWindowHandle(launchWindowHandle))
            {
                this.CenterOnMonitor(launchWindowHandle);
            }

            ViewModel.ScalingFactor = this.GetMonitorScale();
            this.Content.KeyUp -= Content_KeyUp;
            this.Content.KeyUp += Content_KeyUp;

            _cachedWindowHandle = new Windows.Win32.Foundation.HWND(this.GetWindowHandle());
            InstallKeyboardHook();

            bootTime.Stop();

            PowerToysTelemetry.Log.WriteEvent(new OpenedEvent() { FileExtension = ViewModel.CurrentItem?.Extension ?? string.Empty, HotKeyToVisibleTimeMs = bootTime.ElapsedMilliseconds });
        }

        private void Uninitialize()
        {
            _isPositioned = false;

            try
            {
                // Keep teardown best-effort: one failure must not skip later cleanup
                // or prevent the CLI/-FilePath exit-after-close contract.
                _pendingInitialShow = false;
                Interlocked.Increment(ref _navigationSessionId);
                TryRunUninitializeStep(_launchMonitorTarget.Clear, nameof(LaunchMonitorTarget));
                TryRunUninitializeStep(UninstallKeyboardHook, nameof(UninstallKeyboardHook));
                TryRunUninitializeStep(this.Restore, "Restore");
                TryRunUninitializeStep(() => this.Hide(), "Hide");
                TryRunUninitializeStep(CancelPendingUncloak, nameof(CancelPendingUncloak));
                TryRunUninitializeStep(ViewModel.Uninitialize, nameof(ViewModel.Uninitialize));
                TryRunUninitializeStep(() => ViewModel.ScalingFactor = 1, nameof(ViewModel.ScalingFactor));
                TryRunUninitializeStep(() => this.Content.KeyUp -= Content_KeyUp, nameof(Content_KeyUp));
                TryRunUninitializeStep(ShellPreviewHandlerPreviewer.ReleaseHandlerFactories, nameof(ShellPreviewHandlerPreviewer.ReleaseHandlerFactories));
            }
            finally
            {
                if (_exitAfterClose)
                {
                    Environment.Exit(0);
                }
            }
        }

        private static void TryRunUninitializeStep(Action action, string stepName)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logger.LogError($"Unhandled exception in Peek MainWindow.Uninitialize step '{stepName}'; continuing cleanup.", ex);
            }
        }

        private static Windows.Win32.Foundation.HWND GetLaunchWindowHandle(SelectedItem selectedItem)
        {
            return selectedItem is SelectedItemByWindowHandle selectedWindow
                ? selectedWindow.WindowHandle
                : Windows.Win32.PInvoke_PeekUI.GetForegroundWindow();
        }

        private static bool IsValidWindowHandle(Windows.Win32.Foundation.HWND windowHandle)
        {
            return (nint)windowHandle != 0 && Windows.Win32.PInvoke_PeekUI.GetDpiForWindow(windowHandle) != 0;
        }

        /// <summary>
        /// Handle FilePreviewerSizeChanged event to adjust window size and position accordingly.
        /// </summary>
        /// <param name="sender">object</param>
        /// <param name="e">PreviewSizeChangedArgs</param>
        private void FilePreviewer_PreviewSizeChanged(object sender, PreviewSizeChangedArgs e)
        {
            var peekWindowHandle = new Windows.Win32.Foundation.HWND(this.GetWindowHandle());
            var targetWindowHandle = new Windows.Win32.Foundation.HWND(
                _launchMonitorTarget.ResolveForSizeUpdate(
                    TitleBarControl.Pinned,
                    (nint)peekWindowHandle,
                    handle => IsValidWindowHandle(new Windows.Win32.Foundation.HWND(handle))));

            if (!TitleBarControl.Pinned && !this.IsOnSameMonitor(targetWindowHandle))
            {
                // Move Peek onto the target monitor before reading Peek's own DPI,
                // as the invoking window may have a different DPI awareness context.
                this.CenterOnMonitor(targetWindowHandle);
            }

            var monitorSize = targetWindowHandle.GetMonitorSize();
            var monitorScale = this.GetMonitorScale();

            // If no size is requested, try to fit to the monitor size.
            Size requestedSize = e.PreviewSize.MonitorSize ?? monitorSize;
            var contentScale = e.PreviewSize.UseEffectivePixels ? 1 : monitorScale;
            Size scaledRequestedSize = new(requestedSize.Width / contentScale, requestedSize.Height / contentScale);

            // TODO: Investigate why portrait images do not perfectly fit edge-to-edge --> WindowHeightContentPadding can be 0 (or close to that) if custom? [Jay]
            Size monitorMinContentSize = GetMonitorMinContentSize(monitorScale);
            Size monitorMaxContentSize = GetMonitorMaxContentSize(monitorSize, monitorScale);
            Size adjustedContentSize = scaledRequestedSize.Fit(monitorMaxContentSize, monitorMinContentSize);

            var titleBarHeight = TitleBarControl.ActualHeight;
            var desiredWindowWidth = Math.Max(adjustedContentSize.Width, MinWidth);
            var desiredWindowHeight = Math.Max(adjustedContentSize.Height + titleBarHeight, MinHeight);

            if (!TitleBarControl.Pinned)
            {
                this.CenterOnMonitor(targetWindowHandle, desiredWindowWidth, desiredWindowHeight, keepCenter: _isPositioned);
            }

            _isPositioned = true;

            ViewModel.ScalingFactor = this.GetMonitorScale();

            // Keep activation in the open path so a delayed resize does not reactivate Peek
            // if the user switched away while an image was decoding.
            if (!AppWindow.IsVisible || _pendingInitialShow)
            {
                bool alreadyCloaked = _pendingInitialShow;
                _pendingInitialShow = false;
                ShowWindowAndBringToForeground(alreadyCloaked);
            }
        }

        private void ShowWindowAndBringToForeground(bool alreadyCloaked = false)
        {
            // A hidden WinUI window has no frame yet; showing it directly flashes black. Keep it cloaked until XAML has rendered.
            bool needsUncloak = alreadyCloaked || !AppWindow.IsVisible;
            if (!alreadyCloaked && !AppWindow.IsVisible)
            {
                SetCloaked(true);
            }

            this.Show();
            WindowHelpers.BringToForeground(this.GetWindowHandle());

            if (needsUncloak)
            {
                UncloakAfterFirstFrames();
            }
        }

        private EventHandler<object>? _uncloakOnRendering;

        private void CancelPendingUncloak()
        {
            if (_uncloakOnRendering != null)
            {
                Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= _uncloakOnRendering;
                _uncloakOnRendering = null;
            }

            SetCloaked(false);
        }

        private void SetCloaked(bool cloaked)
        {
            int value = cloaked ? 1 : 0;
            int hr = NativeMethods.DwmSetWindowAttribute(this.GetWindowHandle(), NativeMethods.DWMWA_CLOAK, ref value, sizeof(int));
            if (hr != 0)
            {
                Logger.LogWarning($"DwmSetWindowAttribute(DWMWA_CLOAK={value}) failed: 0x{hr:X8}");
            }
        }

        private void UncloakAfterFirstFrames()
        {
            if (_uncloakOnRendering != null)
            {
                Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= _uncloakOnRendering;
            }

            int frames = 0;
            void Uncloak()
            {
                Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= _uncloakOnRendering;
                _uncloakOnRendering = null;
                SetCloaked(false);
            }

            // Rendering fires before a frame is drawn; the second one means the first frame is on its way to DWM.
            _uncloakOnRendering = (_, _) =>
            {
                if (++frames >= 2)
                {
                    Uncloak();
                }
            };
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += _uncloakOnRendering;

            // Fallback so the window can never stay invisible if XAML stops rendering.
            var pending = _uncloakOnRendering;
            DispatcherQueue.TryEnqueue(async () =>
            {
                await Task.Delay(250);
                if (_uncloakOnRendering == pending)
                {
                    Uncloak();
                }
            });
        }

        private Size GetMonitorMaxContentSize(Size monitorSize, double scaling)
        {
            var titleBarHeight = TitleBarControl.ActualHeight;
            var maxContentWidth = monitorSize.Width * WindowConstants.MaxWindowToMonitorRatio;
            var maxContentHeight = (monitorSize.Height - titleBarHeight) * WindowConstants.MaxWindowToMonitorRatio;
            return new Size(maxContentWidth / scaling, maxContentHeight / scaling);
        }

        private Size GetMonitorMinContentSize(double scaling)
        {
            var titleBarHeight = TitleBarControl.ActualHeight;
            var minContentWidth = WindowConstants.MinWindowWidth;
            var minContentHeight = WindowConstants.MinWindowHeight - titleBarHeight;
            return new Size(minContentWidth / scaling, minContentHeight / scaling);
        }

        /// <summary>
        /// Handle AppWindow closing to prevent app termination on close.
        /// </summary>
        /// <param name="sender">AppWindow</param>
        /// <param name="args">AppWindowClosingEventArgs</param>
        private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            // Any exception that escapes a WinRT event handler is projected back to
            // the CsWinRT dispatcher as a failed HRESULT, and CFlat fail-fasts the
            // process. We want a Closing handler that can never crash Peek, even if
            // a callee (e.g., a cached preview-handler RCW that has been separated
            // during teardown) throws InvalidComObjectException.
            try
            {
                args.Cancel = true;
                PowerToysTelemetry.Log.WriteEvent(new ClosedEvent());
                Uninitialize();
            }
            catch (Exception ex)
            {
                Logger.LogError("Unhandled exception in Peek MainWindow.AppWindow_Closing; suppressing to avoid fail-fast.", ex);
                args.Cancel = true;
            }
        }

        private bool IsNewSingleSelectedItem(SelectedItem selectedItem)
        {
            try
            {
                return selectedItem.Matches(ViewModel.CurrentItem?.Path);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex.Message);
            }

            return false;
        }

        private void InstallKeyboardHook()
        {
            if (_keyboardHookHandle != IntPtr.Zero)
            {
                return;
            }

            _keyboardHookProc = LowLevelKeyboardHookCallback;
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var moduleHandle = NativeMethods.GetModuleHandle(process.MainModule?.ModuleName);

            _keyboardHookHandle = NativeMethods.SetWindowsHookEx(
                NativeMethods.WH_KEYBOARD_LL,
                _keyboardHookProc!,
                moduleHandle,
                0);

            if (_keyboardHookHandle == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                _keyboardHookProc = null;
                Logger.LogError($"Failed to install keyboard hook for Peek window. Win32 error: {error}");
            }
        }

        private void UninstallKeyboardHook()
        {
            if (_keyboardHookHandle != IntPtr.Zero)
            {
                if (NativeMethods.UnhookWindowsHookEx(_keyboardHookHandle))
                {
                    _keyboardHookHandle = IntPtr.Zero;
                    _keyboardHookProc = null;
                }
                else
                {
                    var error = Marshal.GetLastWin32Error();
                    Logger.LogError($"Failed to uninstall keyboard hook for Peek window. Win32 error: {error}");
                }
            }
        }

        private IntPtr LowLevelKeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            const int WM_KEYDOWN = 0x0100;
            const int WM_SYSKEYDOWN = 0x0104;
            const uint VK_W = 0x57;
            const uint VK_ESCAPE = 0x1B;
            const uint VK_LEFT = 0x25;
            const uint VK_RIGHT = 0x27;
            const int VK_CONTROL = 0x11;
            const int VK_ALT = 0x12;
            const int VK_SHIFT = 0x10;
            const int VK_LWIN = 0x5B;
            const int VK_RWIN = 0x5C;
            const int KEY_PRESSED_MASK = 0x8000;
            const uint LLKHF_ALTDOWN = 0x20;

            try
            {
                if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN) && lParam != IntPtr.Zero)
                {
                    // Only handle when our window is in the foreground (cheap check before marshaling)
                    var foreground = Windows.Win32.PInvoke_PeekUI.GetForegroundWindow();
                    if (foreground != _cachedWindowHandle)
                    {
                        return NativeMethods.CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
                    }

                    var hookStruct = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);

                    // Fast-path: skip keys we never handle. Only intercept Ctrl+W, Escape, and Alt+Left/Right
                    // so that normal arrow keys and other inputs reach focused preview controls (e.g. WebView2).
                    if (hookStruct.vkCode is not VK_W and not VK_ESCAPE and not VK_LEFT and not VK_RIGHT)
                    {
                        return NativeMethods.CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
                    }

                    bool ctrlPressed = (NativeMethods.GetAsyncKeyState(VK_CONTROL) & KEY_PRESSED_MASK) != 0;
                    bool altPressed = (hookStruct.flags & LLKHF_ALTDOWN) != 0 ||
                                      (NativeMethods.GetAsyncKeyState(VK_ALT) & KEY_PRESSED_MASK) != 0;
                    bool shiftPressed = (NativeMethods.GetAsyncKeyState(VK_SHIFT) & KEY_PRESSED_MASK) != 0;
                    bool winPressed = (NativeMethods.GetAsyncKeyState(VK_LWIN) & KEY_PRESSED_MASK) != 0 ||
                                      (NativeMethods.GetAsyncKeyState(VK_RWIN) & KEY_PRESSED_MASK) != 0;
                    bool handled = false;

                    // Pass keys through while delete confirmation dialog is showing
                    if (_isDeleteInProgress)
                    {
                        return NativeMethods.CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
                    }

                    if (ctrlPressed && !altPressed && !shiftPressed && !winPressed && hookStruct.vkCode == VK_W)
                    {
                        handled = DispatcherQueue.TryEnqueue(() =>
                        {
                            if (!_isDeleteInProgress)
                            {
                                Uninitialize();
                            }
                        });
                    }
                    else if (!ctrlPressed && !altPressed && !shiftPressed && !winPressed && hookStruct.vkCode == VK_ESCAPE)
                    {
                        handled = DispatcherQueue.TryEnqueue(() =>
                        {
                            if (!_isDeleteInProgress)
                            {
                                Uninitialize();
                            }
                        });
                    }
                    else if (!ctrlPressed && altPressed && !shiftPressed && !winPressed && hookStruct.vkCode == VK_LEFT)
                    {
                        if (ViewModel.DisplayItemCount > 1)
                        {
                            var sessionId = Volatile.Read(ref _navigationSessionId);
                            handled = DispatcherQueue.TryEnqueue(() =>
                            {
                                if (!CanDispatchKeyboardNavigation(sessionId))
                                {
                                    return;
                                }

                                _launchMonitorTarget.Clear();
                                ViewModel.AttemptPreviousNavigation();
                            });
                        }
                    }
                    else if (!ctrlPressed && altPressed && !shiftPressed && !winPressed && hookStruct.vkCode == VK_RIGHT)
                    {
                        if (ViewModel.DisplayItemCount > 1)
                        {
                            var sessionId = Volatile.Read(ref _navigationSessionId);
                            handled = DispatcherQueue.TryEnqueue(() =>
                            {
                                if (!CanDispatchKeyboardNavigation(sessionId))
                                {
                                    return;
                                }

                                _launchMonitorTarget.Clear();
                                ViewModel.AttemptNextNavigation();
                            });
                        }
                    }

                    if (handled)
                    {
                        return (IntPtr)1;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("Unhandled exception in Peek keyboard hook.", ex);
            }

            return NativeMethods.CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
        }

        private bool CanDispatchKeyboardNavigation(int expectedSessionId)
        {
            return Volatile.Read(ref _navigationSessionId) == expectedSessionId &&
                AppWindow.IsVisible &&
                !_isDeleteInProgress &&
                Windows.Win32.PInvoke_PeekUI.GetForegroundWindow() == _cachedWindowHandle;
        }

        public void Dispose()
        {
            UninstallKeyboardHook();
            themeListener?.Dispose();
            userSettings.Changed -= UpdateWindowBySettings;
        }

        /// <summary>
        /// Returns Visibility.Collapsed when error is showing, Visibility.Visible when not.
        /// </summary>
        public Visibility ContentVisibility(bool isErrorVisible)
        {
            return isErrorVisible ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>
        /// Handle InfoBar closed - if there's no current item, close the window.
        /// </summary>
        private void ErrorInfoBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
        {
            if (ViewModel.CurrentItem == null)
            {
                Uninitialize();
            }
        }
    }
}
