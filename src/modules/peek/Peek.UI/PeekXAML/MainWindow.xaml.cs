// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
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

        /// <summary>
        /// Whether the delete confirmation dialog is currently open. Used to ensure only one
        /// dialog is open at a time.
        /// </summary>
        private bool _isDeleteInProgress;
        private bool _exitAfterClose;
        private bool _hasActivated;
        private bool _isCloakedPendingReveal;
        private bool _isInitializing;
        private int _initializationGeneration;

        private IntPtr _keyboardHookHandle;
        private NativeMethods.LowLevelKeyboardProc? _keyboardHookProc;
        private Windows.Win32.Foundation.HWND _cachedWindowHandle;
        private Windows.Win32.Foundation.HWND _targetForegroundWindowHandle;
        private DispatcherTimer? _pendingShowTimer;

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
            if (ViewModel.CurrentItem == null || ViewModel.CurrentItem.IsTemporary || _isDeleteInProgress)
            {
                return;
            }

            try
            {
                _isDeleteInProgress = true;

                if (userSettings.ConfirmFileDelete)
                {
                    if (await ShowDeleteConfirmationDialogAsync() == ContentDialogResult.Primary)
                    {
                        // Delete after asking for confirmation. Persist the "Don't warn again" choice if set.
                        await ViewModel.DeleteItemAsync(DeleteDontWarnCheckbox.IsChecked, this.GetWindowHandle());
                    }
                }
                else
                {
                    // Delete without confirmation.
                    await ViewModel.DeleteItemAsync(true, this.GetWindowHandle());
                }
            }
            finally
            {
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
        public async Task ToggleAsync(SelectedItem selectedItem, bool exitAfterClose)
        {
            if (exitAfterClose)
            {
                _exitAfterClose = true;
            }

            if (DeleteConfirmationDialog.Visibility == Visibility.Visible)
            {
                DeleteConfirmationDialog.Hide();
            }

            if (AppWindow.IsVisible || _isInitializing)
            {
                if (IsNewSingleSelectedItem(selectedItem))
                {
                    await InitializeAsync(selectedItem);
                }
                else
                {
                    Uninitialize();
                }
            }
            else
            {
                await InitializeAsync(selectedItem);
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
                var userSettings = Application.Current.GetService<IUserSettings>();
                if (userSettings.CloseAfterLosingFocus)
                {
                    Uninitialize();
                }
            }
        }

        private void PreviousNavigationInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            ViewModel.AttemptPreviousNavigation();
        }

        private void NextNavigationInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            ViewModel.AttemptNextNavigation();
        }

        private void CloseInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            Uninitialize();
        }

        private async Task InitializeAsync(SelectedItem selectedItem)
        {
            int generation = Interlocked.Increment(ref _initializationGeneration);
            _isInitializing = true;
            StopPendingShowTimer();

            var bootTime = new System.Diagnostics.Stopwatch();
            bootTime.Start();

            try
            {
                FilePreviewer.ShowFilePreviewTooltip = Application.Current.GetService<IUserSettings>().ShowFilePreviewTooltip;

                _targetForegroundWindowHandle = selectedItem is SelectedItemByWindowHandle byHandle && byHandle.WindowHandle != default
                    ? byHandle.WindowHandle
                    : Windows.Win32.PInvoke_PeekUI.GetForegroundWindow();

                // Query selection first (fast & synchronous). If no items were found (e.g., user is typing in
                // rename/search box, or in virtual folders), return silently without showing or stealing focus.
                if (!ViewModel.TryPrepareItems(selectedItem))
                {
                    return;
                }

                ViewModel.ScalingFactor = this.GetMonitorScale();
                this.Content.KeyUp -= Content_KeyUp;
                this.Content.KeyUp += Content_KeyUp;

                _cachedWindowHandle = new Windows.Win32.Foundation.HWND(this.GetWindowHandle());
                InstallKeyboardHook();

                if (!_hasActivated)
                {
                    ActivateCloakedAtDefaultSize();
                    StartPendingShowTimer(generation);
                }
                else if (!AppWindow.IsVisible)
                {
                    StartPendingShowTimer(generation);
                }
                else
                {
                    Activate(); // Brings existing window into focus in case it was previously minimized
                }

                await ViewModel.LoadCurrentItemAsync();

                if (generation != _initializationGeneration)
                {
                    return;
                }

                if (ViewModel.CurrentItem == null)
                {
                    StopPendingShowTimer();
                    ViewModel.IsAwaitingInitialPreview = false;

                    if (ViewModel.IsErrorVisible && (!AppWindow.IsVisible || _isCloakedPendingReveal))
                    {
                        ShowWindowAtDefaultSize();
                    }
                }

                bootTime.Stop();

                PowerToysTelemetry.Log.WriteEvent(new OpenedEvent() { FileExtension = ViewModel.CurrentItem?.Extension ?? string.Empty, HotKeyToVisibleTimeMs = bootTime.ElapsedMilliseconds });
            }
            finally
            {
                if (generation == _initializationGeneration)
                {
                    _isInitializing = false;
                }
            }
        }

        private void Uninitialize()
        {
            int closedGeneration = Interlocked.Increment(ref _initializationGeneration);

            try
            {
                // Invalidate any in-flight InitializeAsync before tearing down state.
                _isInitializing = false;
                StopPendingShowTimer();
                CancelPendingUncloak();

                // Keep teardown best-effort: one failure must not skip later cleanup
                // or prevent the CLI/-FilePath exit-after-close contract.
                TryRunUninitializeStep(UninstallKeyboardHook, nameof(UninstallKeyboardHook));
                TryRunUninitializeStep(this.Restore, "Restore");
                TryRunUninitializeStep(() => this.Hide(), "Hide");
                TryRunUninitializeStep(ViewModel.Uninitialize, nameof(ViewModel.Uninitialize));
                TryRunUninitializeStep(() => ViewModel.ScalingFactor = 1, nameof(ViewModel.ScalingFactor));
                TryRunUninitializeStep(() => this.Content.KeyUp -= Content_KeyUp, nameof(Content_KeyUp));
                TryRunUninitializeStep(ShellPreviewHandlerPreviewer.ReleaseHandlerFactories, nameof(ShellPreviewHandlerPreviewer.ReleaseHandlerFactories));
                TryRunUninitializeStep(() => ShellItemStreamHelper.DeleteTempDirectory(suppressErrors: !_exitAfterClose), nameof(ShellItemStreamHelper.DeleteTempDirectory));

                if (!_exitAfterClose && Directory.Exists(ShellItemStreamHelper.GetTempBaseDirectory()))
                {
                    ScheduleDeferredTempCleanup(closedGeneration);
                }
            }
            finally
            {
                if (_exitAfterClose)
                {
                    Environment.Exit(0);
                }
            }
        }

        private void ScheduleDeferredTempCleanup(int closedGeneration)
        {
            _ = Task.Run(async () =>
            {
                int[] retryDelaysMs = [150, 500, 1500];
                string tempBaseDir = ShellItemStreamHelper.GetTempBaseDirectory();

                for (int i = 0; i < retryDelaysMs.Length; i++)
                {
                    await Task.Delay(retryDelaysMs[i]).ConfigureAwait(false);

                    // If Peek was reopened in the meantime, do not delete the new session's temp files.
                    if (Volatile.Read(ref _initializationGeneration) != closedGeneration || !Directory.Exists(tempBaseDir))
                    {
                        return;
                    }

                    bool isFinalAttempt = i == retryDelaysMs.Length - 1;
                    ShellItemStreamHelper.DeleteTempDirectory(tempBaseDir, suppressErrors: !isFinalAttempt);
                }
            });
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

        private void StartPendingShowTimer(int generation)
        {
            StopPendingShowTimer();

            _pendingShowTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(MainWindowViewModel.LoadingIndicationDelayMs),
            };

            _pendingShowTimer.Tick += (_, _) =>
            {
                StopPendingShowTimer();

                if (generation == _initializationGeneration && (!AppWindow.IsVisible || _isCloakedPendingReveal))
                {
                    ViewModel.IsAwaitingInitialPreview = true;
                    ShowWindowAtDefaultSize();
                }
            };

            _pendingShowTimer.Start();
        }

        private void StopPendingShowTimer()
        {
            _pendingShowTimer?.Stop();
            _pendingShowTimer = null;
        }

        private void ActivateCloakedAtDefaultSize()
        {
            CenterWindowAtDefaultSize();
            SetCloaked(true);
            _isCloakedPendingReveal = true;
            _hasActivated = true;
            Activate();
        }

        private void CenterWindowAtDefaultSize()
        {
            var targetHandle = GetTargetMonitorWindowHandle();
            if (!TitleBarControl.Pinned)
            {
                var monitorScale = targetHandle.GetMonitorScale();
                double defaultWidth = Math.Max(WindowConstants.MinWindowWidth / monitorScale, MinWidth);
                double defaultHeight = Math.Max(WindowConstants.MinWindowHeight / monitorScale, MinHeight);
                this.CenterOnMonitor(targetHandle, defaultWidth, defaultHeight);
            }
        }

        private void ShowWindowAtDefaultSize()
        {
            CenterWindowAtDefaultSize();
            ShowAndBringToForeground();
        }

        private Windows.Win32.Foundation.HWND GetTargetMonitorWindowHandle()
        {
            if ((!AppWindow.IsVisible || _isCloakedPendingReveal) && _targetForegroundWindowHandle != default)
            {
                return _targetForegroundWindowHandle;
            }

            return Windows.Win32.PInvoke_PeekUI.GetForegroundWindow();
        }

        /// <summary>
        /// Handle FilePreviewerSizeChanged event to adjust window size and position accordingly.
        /// </summary>
        /// <param name="sender">object</param>
        /// <param name="e">PreviewSizeChangedArgs</param>
        private void FilePreviewer_PreviewSizeChanged(object sender, PreviewSizeChangedArgs e)
        {
            if (ViewModel.CurrentItem == null)
            {
                return;
            }

            StopPendingShowTimer();
            ViewModel.IsAwaitingInitialPreview = false;

            var foregroundWindowHandle = GetTargetMonitorWindowHandle();

            var monitorSize = foregroundWindowHandle.GetMonitorSize();
            var monitorScale = foregroundWindowHandle.GetMonitorScale();

            // If no size is requested, try to fit to the monitor size.
            Size requestedSize = e.PreviewSize.MonitorSize ?? monitorSize;
            var contentScale = e.PreviewSize.UseEffectivePixels ? 1 : monitorScale;
            Size scaledRequestedSize = new(requestedSize.Width / contentScale, requestedSize.Height / contentScale);

            // TODO: Investigate why portrait images do not perfectly fit edge-to-edge --> WindowHeightContentPadding can be 0 (or close to that) if custom? [Jay]
            var titleBarHeight = TitleBarControl.ActualHeight > 0 ? TitleBarControl.ActualHeight : 48;
            Size monitorMinContentSize = GetMonitorMinContentSize(monitorScale, titleBarHeight);
            Size monitorMaxContentSize = GetMonitorMaxContentSize(monitorSize, monitorScale, titleBarHeight);
            Size adjustedContentSize = scaledRequestedSize.Fit(monitorMaxContentSize, monitorMinContentSize);

            var desiredWindowWidth = adjustedContentSize.Width;
            var desiredWindowHeight = adjustedContentSize.Height + titleBarHeight;

            if (!TitleBarControl.Pinned)
            {
                this.CenterOnMonitor(foregroundWindowHandle, desiredWindowWidth, desiredWindowHeight);
            }

            ShowAndBringToForeground();
        }

        private void ShowAndBringToForeground()
        {
            // A hidden WinUI window has no frame yet; showing it directly flashes black. Keep it cloaked until XAML has rendered.
            bool needsUncloak = !AppWindow.IsVisible || _isCloakedPendingReveal;
            if (!AppWindow.IsVisible)
            {
                SetCloaked(true);
            }

            if (!_hasActivated)
            {
                _hasActivated = true;
                Activate();
            }
            else if (!AppWindow.IsVisible)
            {
                this.Show();
            }

            WindowHelpers.BringToForeground(this.GetWindowHandle());

            if (needsUncloak)
            {
                _isCloakedPendingReveal = false;
                UncloakAfterFirstFrames();
            }
        }

        private void CancelPendingUncloak()
        {
            bool wasCloaked = _isCloakedPendingReveal;
            _isCloakedPendingReveal = false;

            if (_uncloakOnRendering != null)
            {
                Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= _uncloakOnRendering;
                _uncloakOnRendering = null;
                wasCloaked = true;
            }

            if (wasCloaked)
            {
                SetCloaked(false);
            }
        }

        private EventHandler<object>? _uncloakOnRendering;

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

        private static Size GetMonitorMaxContentSize(Size monitorSize, double scaling, double titleBarHeight)
        {
            var maxContentWidth = monitorSize.Width * WindowConstants.MaxWindowToMonitorRatio;
            var maxContentHeight = (monitorSize.Height - titleBarHeight) * WindowConstants.MaxWindowToMonitorRatio;
            return new Size(maxContentWidth / scaling, maxContentHeight / scaling);
        }

        private static Size GetMonitorMinContentSize(double scaling, double titleBarHeight)
        {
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
                return selectedItem.Matches(ViewModel.CurrentItem?.Path, ViewModel.MatchesCurrentShellItem);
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
                            handled = DispatcherQueue.TryEnqueue(() => ViewModel.AttemptPreviousNavigation());
                        }
                    }
                    else if (!ctrlPressed && altPressed && !shiftPressed && !winPressed && hookStruct.vkCode == VK_RIGHT)
                    {
                        if (ViewModel.DisplayItemCount > 1)
                        {
                            handled = DispatcherQueue.TryEnqueue(() => ViewModel.AttemptNextNavigation());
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

        public void Dispose()
        {
            StopPendingShowTimer();
            CancelPendingUncloak();
            UninstallKeyboardHook();
            themeListener?.Dispose();
            userSettings.Changed -= UpdateWindowBySettings;
            ViewModel.Dispose();
        }

        /// <summary>
        /// Returns Visibility.Collapsed when error is showing or an item is loading, Visibility.Visible otherwise.
        /// </summary>
        public Visibility ContentVisibility(bool isErrorVisible, bool isLoadingItem)
        {
            return isErrorVisible || isLoadingItem ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>
        /// Returns Visibility.Visible while an item is taking noticeably long to resolve.
        /// </summary>
        public Visibility LoadingIndicatorVisibility(bool isLoading)
        {
            return isLoading ? Visibility.Visible : Visibility.Collapsed;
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
