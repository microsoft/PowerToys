// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using CommunityToolkit.Mvvm.Messaging;
using ManagedCommon;
using Microsoft.PowerToys.Common.UI.Controls.Window;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI.ViewManagement;
using WinRT.Interop;
using WinUIEx;
using WorkspacesEditor.Helpers;
using WorkspacesEditor.Messages;
using WorkspacesEditor.Views;

namespace WorkspacesEditor
{
    public sealed partial class MainWindow : WindowEx, IDisposable
    {
        public const int MinWindowWidth = 750;
        public const int MinWindowHeight = 680;
        internal const int DefaultWindowWidth = 1100;
        internal const int DefaultWindowHeight = 760;

        private const string WindowSettingsFileName = "editor-window.json";
        private const string WorkspacesModuleName = "Workspaces";
        private readonly CancellationTokenSource _cancellationToken = new();
        private readonly IDictionary<string, object> _windowPlacementStorage;
        private readonly UISettings _uiSettings = new();
        private bool _lastPreviewIsDark;
        private System.ComponentModel.PropertyChangedEventHandler _vmPropertyChangedHandler;
        private Thread _hotkeyEventThread;
        private AppWindow _appWindow;
        private SnapshotWindow _snapshotWindow;
        private OverlayBorder _overlayBorder;
        private bool _hasObservedSnapshotMinimize;
        private bool _isClosingSnapshot;
        private bool _cancelSnapshotQueued;
        private bool _isDisposed;

        public MainWindow()
            : this(null)
        {
        }

        internal MainWindow(WaitHandle moduleActivationEvent)
        {
            this.InitializeComponent();

            var hwnd = WindowNative.GetWindowHandle(this);

            // Unpackaged WindowEx windows need durable backing storage for persistence.
            _windowPlacementStorage = LoadWindowPlacement();
            WindowManager.PersistenceStorage = _windowPlacementStorage;
            PersistenceId = "WorkspacesEditor";
            ApplyInitialWindowBounds();

            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Workspaces", "Workspaces.ico"));

            // Set title from resource or fallback
            try
            {
                this.Title = ResourceLoaderInstance.ResourceLoader?.GetString("MainTitle") ?? "Workspaces";
            }
            catch
            {
                this.Title = "Workspaces";
            }

            ExtendsContentIntoTitleBar = true;
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
            }

            SetTitleBar(AppTitleBar);
            TitleBarHelper.SetPreferredTheme(this);
            WindowHelpers.ForceTopBorder1PixelInsetOnWindows10(hwnd);
            AppTitleBar.Title = this.Title;

            _appWindow = AppWindow;
            _appWindow.Changed += OnAppWindowChanged;
            this.Activated += OnMainWindowActivated;
            _lastPreviewIsDark = ThemeHelper.IsDarkTheme();
            RootGrid.ActualThemeChanged += OnActualThemeChanged;
            _uiSettings.ColorValuesChanged += OnColorValuesChanged;
            this.Closed += OnClosed;

            // Listen for hotkey toggle event
            StartHotkeyEventLoop(hwnd, moduleActivationEvent);

            // Wire ViewModel navigation via messenger
            // Use StrongReferenceMessenger for MainWindow since Window is not rooted
            // in the visual tree and WeakReferenceMessenger may GC the registration.
            var vm = App.MainViewModel;
            WorkspaceNotifications.DataContext = vm;
            StrongReferenceMessenger.Default.Register<NavigateToEditorMessage>(this, (r, m) =>
            {
                if (ContentFrame.Content is Views.WorkspacesEditorPage editorPage)
                {
                    editorPage.UpdateProject(m.Project);
                }
                else
                {
                    ContentFrame.Navigate(typeof(Views.WorkspacesEditorPage), (vm, m.Project));
                }

                SearchBox.Visibility = Visibility.Collapsed;
                AppTitleBar.IsBackButtonVisible = true;
                AppTitleBar.Title = m.Project.EditorWindowTitle;
            });
            StrongReferenceMessenger.Default.Register<GoBackMessage>(this, (r, m) =>
            {
                if (ContentFrame.CanGoBack)
                {
                    ContentFrame.GoBack();
                }

                if (ContentFrame.Content is not Views.MainPage)
                {
                    ContentFrame.Navigate(typeof(Views.MainPage), vm);
                }

                ContentFrame.BackStack.Clear();
                ContentFrame.ForwardStack.Clear();
                SearchBox.Text = string.Empty;
                SearchBox.Visibility = Visibility.Visible;
                AppTitleBar.IsBackButtonVisible = false;
                AppTitleBar.Title = this.Title;
                DispatcherQueue.TryEnqueue(FocusSearchBoxIfMainPage);
            });
            StrongReferenceMessenger.Default.Register<MinimizeWindowMessage>(this, (r, m) =>
            {
                ShowWindow(WindowNative.GetWindowHandle(this), 6); // SW_MINIMIZE
            });
            StrongReferenceMessenger.Default.Register<RestoreWindowMessage>(this, (r, m) =>
            {
                var windowHandle = WindowNative.GetWindowHandle(this);
                if (IsIconic(windowHandle))
                {
                    ShowWindow(windowHandle, 9); // SW_RESTORE
                }
            });

            // Listen for snapshot window requests from ViewModel
            StrongReferenceMessenger.Default.Register<ShowSnapshotWindowMessage>(this, (r, m) =>
            {
                ShowSnapshotWindow();
            });
            StrongReferenceMessenger.Default.Register<CloseSnapshotWindowMessage>(this, (r, m) =>
            {
                CloseSnapshotWindow();
            });

            // Bind loading ring to ViewModel.IsLoading
            _vmPropertyChangedHandler = (s, e) =>
            {
                if (e.PropertyName == nameof(vm.IsLoading))
                {
                    LoadingRing.IsActive = vm.IsLoading;
                    LoadingRing.Visibility = vm.IsLoading
                        ? Microsoft.UI.Xaml.Visibility.Visible
                        : Microsoft.UI.Xaml.Visibility.Collapsed;
                }
            };
            vm.PropertyChanged += _vmPropertyChangedHandler;

            // Navigate to main page
            ContentFrame.Navigate(typeof(Views.MainPage), vm);

            Microsoft.PowerToys.Telemetry.PowerToysTelemetry.Log.WriteEvent(new Telemetry.WorkspacesEditorStartFinishEvent() { TimeStamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
        }

        internal static RectInt32 GetInitialWindowBounds(RectInt32 workArea, uint dpi)
        {
            double scale = (dpi == 0 ? 96 : dpi) / 96.0;
            int desiredWidth = (int)Math.Round(DefaultWindowWidth * scale, MidpointRounding.AwayFromZero);
            int desiredHeight = (int)Math.Round(DefaultWindowHeight * scale, MidpointRounding.AwayFromZero);
            int width = Math.Max(1, Math.Min(desiredWidth, workArea.Width));
            int height = Math.Max(1, Math.Min(desiredHeight, workArea.Height));
            int maxX = Math.Max(workArea.X, workArea.X + workArea.Width - width);
            int maxY = Math.Max(workArea.Y, workArea.Y + workArea.Height - height);
            int x = Math.Clamp(workArea.X + ((workArea.Width - width) / 2), workArea.X, maxX);
            int y = Math.Clamp(workArea.Y + ((workArea.Height - height) / 2), workArea.Y, maxY);
            return new RectInt32(x, y, width, height);
        }

        private void ApplyInitialWindowBounds()
        {
            var displayArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
            if (displayArea == null)
            {
                this.CenterOnScreen();
                return;
            }

            uint dpi = this.GetDpiForWindow();
            double scale = (dpi == 0 ? 96 : dpi) / 96.0;
            var workArea = displayArea.WorkArea;
            double maxMinWidth = Math.Max(1, workArea.Width / scale);
            double maxMinHeight = Math.Max(1, workArea.Height / scale);
            if (maxMinWidth < MinWindowWidth)
            {
                this.MinWidth = maxMinWidth;
            }

            if (maxMinHeight < MinWindowHeight)
            {
                this.MinHeight = maxMinHeight;
            }

            AppWindow.MoveAndResize(GetInitialWindowBounds(workArea, dpi));
        }

        private void OnActualThemeChanged(FrameworkElement sender, object args)
        {
            RefreshPreviewsIfThemeChanged();
        }

        private void OnColorValuesChanged(UISettings sender, object args)
        {
            App.DispatcherQueue?.TryEnqueue(RefreshPreviewsIfThemeChanged);
        }

        private void RefreshPreviewsIfThemeChanged()
        {
            if (_isDisposed)
            {
                return;
            }

            bool isDarkTheme = ThemeHelper.IsDarkTheme();
            if (isDarkTheme == _lastPreviewIsDark)
            {
                return;
            }

            _lastPreviewIsDark = isDarkTheme;
            App.MainViewModel?.RefreshPreviews();
        }

        private void ShortcutNotice_CloseButtonClick(InfoBar sender, object args)
        {
            App.MainViewModel.DismissShortcutNotice();
        }

        private void AppTitleBar_Loaded(object sender, RoutedEventArgs e)
        {
            AppTitleBar.Loaded -= AppTitleBar_Loaded;
            if (FindVisualDescendant<TextBlock>(AppTitleBar, "PART_TitleText") is { } titleText)
            {
                AutomationProperties.SetHeadingLevel(titleText, AutomationHeadingLevel.Level1);
            }

            FocusSearchBoxIfMainPage();
        }

        private void FocusSearchBoxIfMainPage()
        {
            if (!_isDisposed &&
                ContentFrame.Content is Views.MainPage &&
                SearchBox.Visibility == Visibility.Visible &&
                SearchBox.IsEnabled &&
                !WorkspaceDeleteDialog.IsDialogOpen)
            {
                SearchBox.Focus(FocusState.Programmatic);
            }
        }

        private void SearchBox_FindInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (_isDisposed ||
                ContentFrame.Content is not Views.MainPage ||
                SearchBox.Visibility != Visibility.Visible ||
                !SearchBox.IsEnabled ||
                WorkspaceDeleteDialog.IsDialogOpen)
            {
                return;
            }

            SearchBox.Focus(FocusState.Keyboard);
            args.Handled = true;
        }

        private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            App.MainViewModel.SearchTerm = sender.Text;
        }

        private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            // Keep the user on the filtered MainPage list so they can launch or inspect matches directly.
            App.MainViewModel.SearchTerm = args.QueryText ?? string.Empty;
        }

        private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Escape && !string.IsNullOrEmpty(SearchBox.Text))
            {
                SearchBox.Text = string.Empty;
                e.Handled = true;
            }
        }

        private static T FindVisualDescendant<T>(DependencyObject parent, string name)
            where T : FrameworkElement
        {
            int childCount = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < childCount; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is T typedChild && typedChild.Name == name)
                {
                    return typedChild;
                }

                T nested = FindVisualDescendant<T>(child, name);
                if (nested != null)
                {
                    return nested;
                }
            }

            return null;
        }

        private void AppTitleBar_BackRequested(Microsoft.UI.Xaml.Controls.TitleBar sender, object args)
        {
            // Discard any in-progress edits (same behavior as the editor's Cancel), then return to the overview.
            App.MainViewModel.SwitchToMainView();
        }

        internal enum ActivationOutcome
        {
            CloseApplication,
            FocusMainWindow,
            FocusSnapshotWindow,
        }

        internal static ActivationOutcome ResolveActivationOutcome(bool isToggle, bool isApplicationInFocus, bool hasSnapshotWindow)
        {
            if (isToggle && isApplicationInFocus)
            {
                return ActivationOutcome.CloseApplication;
            }

            return hasSnapshotWindow
                ? ActivationOutcome.FocusSnapshotWindow
                : ActivationOutcome.FocusMainWindow;
        }

        private void StartHotkeyEventLoop(IntPtr hwnd, WaitHandle moduleActivationEvent)
        {
            var token = _cancellationToken.Token;
            var cancellationHandle = token.WaitHandle;
            _hotkeyEventThread = new Thread(() =>
            {
                using var eventHandle = new EventWaitHandle(false, EventResetMode.AutoReset, PowerToys.Interop.Constants.WorkspacesHotkeyEvent());
                WaitHandle[] waitHandles = moduleActivationEvent == null
                    ? [cancellationHandle, eventHandle]
                    : [cancellationHandle, eventHandle, moduleActivationEvent];
                while (!token.IsCancellationRequested)
                {
                    int signaled = WaitHandle.WaitAny(waitHandles);
                    if (signaled == 0)
                    {
                        return;
                    }

                    bool toggle = signaled == 1;
                    App.DispatcherQueue.TryEnqueue(() =>
                    {
                        if (_isDisposed)
                        {
                            return;
                        }

                        var outcome = ResolveActivationOutcome(toggle, ApplicationIsInFocus(), _snapshotWindow != null);
                        if (outcome == ActivationOutcome.CloseApplication)
                        {
                            StrongReferenceMessenger.Default.Send(new CloseApplicationMessage());
                        }
                        else
                        {
                            var target = outcome == ActivationOutcome.FocusSnapshotWindow
                                ? WindowNative.GetWindowHandle(_snapshotWindow)
                                : hwnd;
                            if (IsIconic(target))
                            {
                                ShowWindow(target, 9); // SW_RESTORE
                            }

                            WindowHelpers.BringToForeground(target);
                        }
                    });
                }
            }) { IsBackground = true };
            _hotkeyEventThread.Start();
        }

        private void OnClosed(object sender, WindowEventArgs args)
        {
            try
            {
                // WindowEx has already written the native placement to its backing dictionary.
                SettingsUtils.Default.SaveSettings(WindowPlacementStorage.Serialize(_windowPlacementStorage), WorkspacesModuleName, WindowSettingsFileName);
            }
            finally
            {
                try
                {
                    Dispose();
                }
                finally
                {
                    (Microsoft.UI.Xaml.Application.Current as App)?.OnMainWindowClosed();
                }
            }
        }

        private static IDictionary<string, object> LoadWindowPlacement()
        {
            try
            {
                var path = SettingsUtils.Default.GetSettingsFilePath(WorkspacesModuleName, WindowSettingsFileName);
                if (File.Exists(path))
                {
                    return WindowPlacementStorage.Deserialize(File.ReadAllText(path));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Logger.LogError("Failed to load Workspaces Editor window placement.", ex);
            }

            return new Dictionary<string, object>(StringComparer.Ordinal);
        }

        private void ShowSnapshotWindow()
        {
            if (_snapshotWindow != null)
            {
                WindowHelpers.BringToForeground(WindowNative.GetWindowHandle(_snapshotWindow));
                return;
            }

            _cancelSnapshotQueued = false;
            _hasObservedSnapshotMinimize = IsMainWindowMinimized();

            OverlayBorder overlay = null;
            try
            {
                overlay = OverlayBorder.CreateForAllMonitors(OverlayBorder.GetAllMonitorBounds());
                var snapshotWindow = new SnapshotWindow();
                snapshotWindow.Closed += OnSnapshotWindowClosed;
                _overlayBorder = overlay;
                _snapshotWindow = snapshotWindow;
                overlay = null;
                snapshotWindow.Activate();
            }
            catch
            {
                overlay?.Dispose();
                CloseSnapshotWindow();
                throw;
            }
        }

        private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (_isDisposed || _snapshotWindow == null || _isClosingSnapshot)
            {
                return;
            }

            if (IsMainWindowMinimized())
            {
                _hasObservedSnapshotMinimize = true;
                return;
            }

            if (_hasObservedSnapshotMinimize)
            {
                QueueCancelSnapshotOnRestore();
            }
        }

        private void OnMainWindowActivated(object sender, WindowActivatedEventArgs args)
        {
            if (_isDisposed || _snapshotWindow == null || _isClosingSnapshot || args.WindowActivationState == WindowActivationState.Deactivated)
            {
                return;
            }

            if (!IsMainWindowMinimized() && _hasObservedSnapshotMinimize)
            {
                QueueCancelSnapshotOnRestore();
            }
        }

        private void QueueCancelSnapshotOnRestore()
        {
            if (_cancelSnapshotQueued)
            {
                return;
            }

            _cancelSnapshotQueued = true;
            if (!DispatcherQueue.TryEnqueue(() =>
            {
                _cancelSnapshotQueued = false;
                if (_isDisposed || _snapshotWindow == null || _isClosingSnapshot || IsMainWindowMinimized())
                {
                    return;
                }

                App.MainViewModel?.CancelSnapshot();
                CloseSnapshotWindow();
            }))
            {
                _cancelSnapshotQueued = false;
                App.MainViewModel?.CancelSnapshot();
                CloseSnapshotWindow();
            }
        }

        private bool IsMainWindowMinimized()
        {
            var windowHandle = WindowNative.GetWindowHandle(this);
            if (IsIconic(windowHandle))
            {
                return true;
            }

            return _appWindow?.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        }

        private void OnSnapshotWindowClosed(object sender, WindowEventArgs args)
        {
            if (sender is not SnapshotWindow window)
            {
                return;
            }

            window.Closed -= OnSnapshotWindowClosed;
            if (!ReferenceEquals(_snapshotWindow, window))
            {
                return;
            }

            _snapshotWindow = null;
            _hasObservedSnapshotMinimize = false;
            _cancelSnapshotQueued = false;
            var overlay = _overlayBorder;
            _overlayBorder = null;
            overlay?.Dispose();
        }

        private void CloseSnapshotWindow()
        {
            if (_isClosingSnapshot)
            {
                return;
            }

            var window = _snapshotWindow;
            var overlay = _overlayBorder;
            _snapshotWindow = null;
            _overlayBorder = null;
            _hasObservedSnapshotMinimize = false;
            _cancelSnapshotQueued = false;

            if (window == null && overlay == null)
            {
                return;
            }

            _isClosingSnapshot = true;
            try
            {
                if (window != null)
                {
                    window.Closed -= OnSnapshotWindowClosed;
                    window.CloseWithoutNotification();
                }
            }
            finally
            {
                _isClosingSnapshot = false;
                overlay?.Dispose();
            }
        }

        internal void CloseForShutdown()
        {
            CloseSnapshotWindow();
            this.Close();
        }

        private static bool ApplicationIsInFocus()
        {
            var activatedHandle = GetForegroundWindow();
            if (activatedHandle == IntPtr.Zero)
            {
                return false;
            }

            var procId = Environment.ProcessId;
            _ = GetWindowThreadProcessId(activatedHandle, out int activeProcId);

            return activeProcId == procId;
        }

        public void Dispose()
        {
            if (!_isDisposed)
            {
                _isDisposed = true;
                StrongReferenceMessenger.Default.UnregisterAll(this);
                this.Activated -= OnMainWindowActivated;
                RootGrid.ActualThemeChanged -= OnActualThemeChanged;
                _uiSettings.ColorValuesChanged -= OnColorValuesChanged;
                this.Closed -= OnClosed;
                if (_appWindow != null)
                {
                    try
                    {
                        _appWindow.Changed -= OnAppWindowChanged;
                    }
                    catch (Exception ex) when (ex is COMException or ObjectDisposedException)
                    {
                    }

                    _appWindow = null;
                }

                if (_vmPropertyChangedHandler != null && App.MainViewModel != null)
                {
                    App.MainViewModel.PropertyChanged -= _vmPropertyChangedHandler;
                }

                CloseSnapshotWindow();
                _cancellationToken.Cancel();
                _hotkeyEventThread?.Join();
                _cancellationToken.Dispose();
            }

            GC.SuppressFinalize(this);
        }

        // Win32 interop
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int processId);
    }
}
