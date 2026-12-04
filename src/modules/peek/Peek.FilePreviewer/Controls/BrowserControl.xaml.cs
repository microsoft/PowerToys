// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using ManagedCommon;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using Peek.Common.Constants;
using Peek.Common.Helpers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.System;
using Windows.UI;

namespace Peek.FilePreviewer.Controls
{
    public sealed partial class BrowserControl : UserControl, IDisposable
    {
        /// <summary>
        /// Helper private Uri where we cache the last navigated page
        /// so we can redirect internal PDF or Webpage links to external
        /// web browser, avoiding WebView internal navigation.
        /// </summary>
        private Uri? _navigatedUri;

        private Color? _originalBackgroundColor;

        /// <summary>
        /// URI of the current source being previewed (for resource filtering)
        /// </summary>
        private Uri? _currentSourceUri;

        private ContextMenuSession? _activeContextMenu;

        public delegate void NavigationCompletedHandler(WebView2? sender, CoreWebView2NavigationCompletedEventArgs? args);

        public delegate void DOMContentLoadedHandler(CoreWebView2? sender, CoreWebView2DOMContentLoadedEventArgs? args);

        public event NavigationCompletedHandler? NavigationCompleted;

        public event DOMContentLoadedHandler? DOMContentLoaded;

        public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
                nameof(Source),
                typeof(Uri),
                typeof(BrowserControl),
                new PropertyMetadata(null, new PropertyChangedCallback((d, e) => ((BrowserControl)d).SourcePropertyChanged())));

        public Uri? Source
        {
            get { return (Uri)GetValue(SourceProperty); }
            set { SetValue(SourceProperty, value); }
        }

        public static readonly DependencyProperty IsDevFilePreviewProperty = DependencyProperty.Register(
            nameof(IsDevFilePreview),
            typeof(bool),
            typeof(BrowserControl),
            new PropertyMetadata(null, new PropertyChangedCallback((d, e) => ((BrowserControl)d).OnIsDevFilePreviewChanged())));

        // Will actually be true for Markdown files as well.
        public bool IsDevFilePreview
        {
            get
            {
                return (bool)GetValue(IsDevFilePreviewProperty);
            }

            set
            {
                SetValue(IsDevFilePreviewProperty, value);
            }
        }

        public static readonly DependencyProperty CustomContextMenuProperty = DependencyProperty.Register(
            nameof(CustomContextMenu),
            typeof(bool),
            typeof(BrowserControl),
            null);

        public bool CustomContextMenu
        {
            get
            {
                return (bool)GetValue(CustomContextMenuProperty);
            }

            set
            {
                SetValue(CustomContextMenuProperty, value);
            }
        }

        public BrowserControl()
        {
            this.InitializeComponent();
            Unloaded += BrowserControl_Unloaded;
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", TempFolderPath.Path, EnvironmentVariableTarget.Process);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "--block-new-web-contents", EnvironmentVariableTarget.Process);
        }

        public void Dispose()
        {
            Unloaded -= BrowserControl_Unloaded;
            CloseActiveContextMenu();

            if (PreviewBrowser.CoreWebView2 != null)
            {
                PreviewBrowser.CoreWebView2.DOMContentLoaded -= CoreWebView2_DOMContentLoaded;
                PreviewBrowser.CoreWebView2.ContextMenuRequested -= CoreWebView2_ContextMenuRequested;
                RemoveResourceFilter();
            }
        }

        /// <summary>
        /// Navigate to the to the <see cref="Uri"/> set in <see cref="Source"/>.
        /// Calling <see cref="Navigate"/> will always trigger a navigation/refresh
        /// even if web target file is the same.
        /// </summary>
        public void Navigate()
        {
            var value = Environment.GetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS");

            _navigatedUri = null;

            if (Source != null && PreviewBrowser.CoreWebView2 != null)
            {
                /* CoreWebView2.Navigate() will always trigger a navigation even if the content/URI is the same.
                 * Use WebView2.Source to avoid re-navigating to the same content. */
                _currentSourceUri = Source;

                // Only apply resource filter for non-dev files
                if (!IsDevFilePreview)
                {
                    ApplyResourceFilter();
                }

                PreviewBrowser.CoreWebView2.Navigate(Source.ToString());
            }
        }

        /// <summary>
        /// Replaces the current document with a blank page and waits until the renderer has painted it.
        /// WebView2 keeps its last painted frame while hidden and presents it again the next time it is
        /// shown, so clearing before Peek hides prevents the previous file from flashing on next open.
        /// Must be called while the control is still visible, otherwise the renderer does not paint.
        /// </summary>
        public async Task ClearAsync()
        {
            var core = PreviewBrowser.CoreWebView2;
            if (core == null)
            {
                return;
            }

            try
            {
                // Avoid NavigationStarting treating about:blank as a user navigation (open-in-browser dialog).
                _navigatedUri = null;

                var navigated = new TaskCompletionSource();
                void OnCompleted(CoreWebView2 s, CoreWebView2NavigationCompletedEventArgs a) => navigated.TrySetResult();
                core.NavigationCompleted += OnCompleted;
                try
                {
                    core.Navigate("about:blank");

                    // Cap the wait so closing Peek is never held up noticeably; if the renderer is slower, the old frame may still flash.
                    var deadline = Task.Delay(100);
                    if (await Task.WhenAny(navigated.Task, deadline) == deadline)
                    {
                        return;
                    }

                    // DevTools Runtime.evaluate awaits the promise and works even when page scripts are disabled.
                    var painted = core.CallDevToolsProtocolMethodAsync(
                        "Runtime.evaluate",
                        "{\"expression\":\"new Promise(r => requestAnimationFrame(() => requestAnimationFrame(() => r(0))))\",\"awaitPromise\":true}").AsTask();
                    await Task.WhenAny(painted, deadline);
                }
                finally
                {
                    core.NavigationCompleted -= OnCompleted;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("BrowserControl.ClearAsync failed: " + ex.Message);
            }
        }

        private void SourcePropertyChanged()
        {
            CloseActiveContextMenu();
            OpenUriDialog.Hide();

            // Setting the background color to transparent.
            // This ensures that non-HTML files are displayed with a transparent background.
            PreviewBrowser.DefaultBackgroundColor = Color.FromArgb(0, 0, 0, 0);

            Navigate();
        }

        private void BrowserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            CloseActiveContextMenu();
        }

        private void CloseActiveContextMenu()
        {
            var activeContextMenu = _activeContextMenu;
            _activeContextMenu = null;
            activeContextMenu?.Close();
        }

        private void OnIsDevFilePreviewChanged()
        {
            if (PreviewBrowser.CoreWebView2 != null)
            {
                PreviewBrowser.CoreWebView2.Settings.IsScriptEnabled = IsDevFilePreview;
                if (IsDevFilePreview)
                {
                    PreviewBrowser.CoreWebView2.SetVirtualHostNameToFolderMapping(Microsoft.PowerToys.FilePreviewCommon.MonacoHelper.VirtualHostName, Microsoft.PowerToys.FilePreviewCommon.MonacoHelper.MonacoDirectory, CoreWebView2HostResourceAccessKind.Allow);

                    // Remove resource filter for dev files (Monaco needs to load resources)
                    RemoveResourceFilter();
                }
                else
                {
                    PreviewBrowser.CoreWebView2.ClearVirtualHostNameToFolderMapping(Microsoft.PowerToys.FilePreviewCommon.MonacoHelper.VirtualHostName);
                    ApplyResourceFilter();
                }
            }
        }

        private async void PreviewWV2_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                await PreviewBrowser.EnsureCoreWebView2Async();

                // Storing the original background color so it can be reset later for specific file types like HTML.
                if (!_originalBackgroundColor.HasValue)
                {
                    // HACK: We used to store PreviewBrowser.DefaultBackgroundColor here, but WebView started returning transparent when running without a debugger attached. We want html files to be seen as in the browser, which has white as a default background color.
                    _originalBackgroundColor = Microsoft.UI.Colors.White;
                }

                // Setting the background color to transparent when initially loading the WebView2 component.
                // This ensures that non-HTML files are displayed with a transparent background.
                PreviewBrowser.DefaultBackgroundColor = Color.FromArgb(0, 0, 0, 0);

                PreviewBrowser.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = false;
                PreviewBrowser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
                PreviewBrowser.CoreWebView2.Settings.AreDevToolsEnabled = false;
                PreviewBrowser.CoreWebView2.Settings.AreHostObjectsAllowed = false;
                PreviewBrowser.CoreWebView2.Settings.IsGeneralAutofillEnabled = false;
                PreviewBrowser.CoreWebView2.Settings.IsPasswordAutosaveEnabled = false;
                PreviewBrowser.CoreWebView2.Settings.IsScriptEnabled = IsDevFilePreview;
                PreviewBrowser.CoreWebView2.Settings.IsWebMessageEnabled = false;

                // Disable browser-level accelerator keys (Ctrl+W, Ctrl+T, F5, etc.) as a
                // defense-in-depth measure. This alone does not guarantee XAML KeyboardAccelerators
                // work when WebView2 has focus (a low-level keyboard hook in MainWindow handles
                // that), but it prevents WebView2 from consuming shortcuts like Ctrl+W internally.
                PreviewBrowser.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;

                if (IsDevFilePreview)
                {
                    PreviewBrowser.CoreWebView2.SetVirtualHostNameToFolderMapping(Microsoft.PowerToys.FilePreviewCommon.MonacoHelper.VirtualHostName, Microsoft.PowerToys.FilePreviewCommon.MonacoHelper.MonacoDirectory, CoreWebView2HostResourceAccessKind.Allow);
                }
                else
                {
                    PreviewBrowser.CoreWebView2.ClearVirtualHostNameToFolderMapping(Microsoft.PowerToys.FilePreviewCommon.MonacoHelper.VirtualHostName);
                }

                PreviewBrowser.CoreWebView2.DOMContentLoaded += CoreWebView2_DOMContentLoaded;
                PreviewBrowser.CoreWebView2.NewWindowRequested += CoreWebView2_NewWindowRequested;
                PreviewBrowser.CoreWebView2.ContextMenuRequested += CoreWebView2_ContextMenuRequested;
            }
            catch (Exception ex)
            {
                Logger.LogError("WebView2 loading failed. " + ex.Message);
            }

            Navigate();
        }

        private List<MenuFlyoutItemBase> CreateCustomContextMenuItems(CoreWebView2 sender, ContextMenuSession session)
        {
            MenuFlyoutItem CreateCommandMenuItem(string resourceId, string commandName)
            {
                MenuFlyoutItem commandMenuItem = new()
                {
                    Text = ResourceLoaderInstance.ResourceLoader.GetString(resourceId),
                    IsEnabled = true,
                };

                commandMenuItem.Click += async (_, _) =>
                {
                    if (!session.TryCompleteDeferral(null))
                    {
                        return;
                    }

                    try
                    {
                        if (PreviewBrowser.IsLoaded)
                        {
                            PreviewBrowser.Focus(FocusState.Programmatic);
                        }

                        await sender.ExecuteScriptAsync($"{commandName}()");
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError($"Failed to execute context menu command '{commandName}'. {ex.Message}");
                    }
                };

                return commandMenuItem;
            }

            // When using Monaco, we show menu items that call the appropriate JS functions -
            // WebView2 isn't able to show a "Copy" menu item of its own.
            return [
                CreateCommandMenuItem("ContextMenu_Copy", "runCopyCommand"),
                new MenuFlyoutSeparator(),
                CreateCommandMenuItem("ContextMenu_ToggleTextWrapping", "runToggleTextWrapCommand"),
                CreateCommandMenuItem("ContextMenu_ToggleMinimap", "runToggleMinimap"),
            ];
        }

        private static List<MenuFlyoutItemBase> CreateWebViewContextMenuItems(
            List<CoreWebView2ContextMenuItem> webViewMenuItems,
            ContextMenuSession session)
        {
            MenuFlyoutItem CreateMenuItemFromWebViewMenuItem(CoreWebView2ContextMenuItem webViewMenuItem)
            {
                MenuFlyoutItem menuItem = new()
                {
                    Text = BrowserContextMenuHelper.FormatMenuItemLabel(webViewMenuItem.Label),
                    IsEnabled = webViewMenuItem.IsEnabled,
                };

                if (!string.IsNullOrEmpty(webViewMenuItem.ShortcutKeyDescription))
                {
                    menuItem.KeyboardAcceleratorTextOverride = webViewMenuItem.ShortcutKeyDescription;
                }

                int commandId = webViewMenuItem.CommandId;
                menuItem.Click += (_, _) =>
                {
                    _ = session.TryCompleteDeferral(commandId);
                };

                return menuItem;
            }

            return webViewMenuItems.Select(CreateMenuItemFromWebViewMenuItem)
                                   .ToList<MenuFlyoutItemBase>();
        }

        private void CoreWebView2_ContextMenuRequested(CoreWebView2 sender, CoreWebView2ContextMenuRequestedEventArgs args)
        {
            CloseActiveContextMenu();
            args.Handled = true;

            if (!PreviewBrowser.IsLoaded || PreviewBrowser.XamlRoot is not { } xamlRoot)
            {
                return;
            }

            List<CoreWebView2ContextMenuItem>? copyMenuItems = null;
            if (!CustomContextMenu)
            {
                // When not using Monaco, we keep the "Copy" menu item from WebView2's default context menu.
                copyMenuItems = args.MenuItems.Where(menuItem => menuItem.Name == "copy").ToList();
                if (copyMenuItems.Count == 0)
                {
                    return;
                }
            }

            var showOptions = new FlyoutShowOptions
            {
                Position = BrowserContextMenuHelper.GetMenuPosition(args.Location, xamlRoot.RasterizationScale),
                ShowMode = FlyoutShowMode.Standard,
            };

            var session = new ContextMenuSession(
                args,
                args.GetDeferral(),
                DispatcherQueue,
                completedSession =>
                {
                    if (ReferenceEquals(_activeContextMenu, completedSession))
                    {
                        _activeContextMenu = null;
                    }
                });

            try
            {
                List<MenuFlyoutItemBase> menuItems = CustomContextMenu
                    ? CreateCustomContextMenuItems(sender, session)
                    : CreateWebViewContextMenuItems(copyMenuItems!, session);

                foreach (var menuItem in menuItems)
                {
                    session.MenuFlyout.Items.Add(menuItem);
                }

                _activeContextMenu = session;
                session.ShowAt(PreviewBrowser, showOptions);
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to show WebView2 context menu. " + ex.Message);
                session.Close();
                if (ReferenceEquals(_activeContextMenu, session))
                {
                    _activeContextMenu = null;
                }
            }
        }

        /// <summary>
        /// Applies strict resource filtering for non-dev files to block external resources.
        /// This prevents XSS attacks and unwanted external content loading.
        /// </summary>
        private void ApplyResourceFilter()
        {
            // Remove existing handler to prevent duplicate subscriptions
            RemoveResourceFilter();

            // Add filter and subscribe to resource requests
            PreviewBrowser.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            PreviewBrowser.CoreWebView2.WebResourceRequested += CoreWebView2_WebResourceRequested;
        }

        private void RemoveResourceFilter()
        {
            PreviewBrowser.CoreWebView2.WebResourceRequested -= CoreWebView2_WebResourceRequested;
        }

        private void CoreWebView2_WebResourceRequested(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs args)
        {
            if (_currentSourceUri == null)
            {
                return;
            }

            var requestUri = new Uri(args.Request.Uri);

            // Allow loading the source file itself
            if (requestUri == _currentSourceUri)
            {
                return;
            }

            // For local file:// resources, allow same directory and subdirectories
            if (requestUri.Scheme == "file" && _currentSourceUri.Scheme == "file")
            {
                try
                {
                    var sourceDirectory = System.IO.Path.GetDirectoryName(_currentSourceUri.LocalPath);
                    var requestPath = requestUri.LocalPath;

                    // Allow resources in the same directory or subdirectories
                    if (!string.IsNullOrEmpty(sourceDirectory) &&
                        requestPath.StartsWith(sourceDirectory, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }
                catch
                {
                    // If path processing fails, block for security
                }
            }

            // Block all other resources including http(s) requests to prevent external tracking,
            // data exfiltration, and XSS attacks
            args.Response = PreviewBrowser.CoreWebView2.Environment.CreateWebResourceResponse(null, 403, "Forbidden", null);
        }

        private void CoreWebView2_DOMContentLoaded(CoreWebView2 sender, CoreWebView2DOMContentLoadedEventArgs args)
        {
            // If the file being previewed is HTML or HTM, reset the background color to its original state.
            // This is done to ensure that HTML and HTM files are displayed as intended, with their own background settings.
            // This shouldn't be done for dev file previewer.
            if (!IsDevFilePreview &&
                (Source?.ToString().EndsWith(".html", StringComparison.OrdinalIgnoreCase) == true ||
                Source?.ToString().EndsWith(".htm", StringComparison.OrdinalIgnoreCase) == true))
            {
                // Reset to default behavior for HTML files
                if (_originalBackgroundColor.HasValue)
                {
                    PreviewBrowser.DefaultBackgroundColor = _originalBackgroundColor.Value;
                }
            }

            DOMContentLoaded?.Invoke(sender, args);
        }

        private async void CoreWebView2_NewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
        {
            // Monaco opens URI in a new window. We open the URI in the default web browser.
            if (args.Uri != null && args.IsUserInitiated)
            {
                args.Handled = true;
                await ShowOpenUriDialogAsync(new Uri(args.Uri));
            }
        }

        private async void PreviewBrowser_NavigationStarting(WebView2 sender, CoreWebView2NavigationStartingEventArgs args)
        {
            if (_navigatedUri == null)
            {
                return;
            }

            // In case user starts or tries to navigate from within the HTML file we launch default web browser for navigation.
            // TODO: && args.IsUserInitiated - always false for PDF files, revert the workaround when fixed in WebView2: https://github.com/microsoft/PowerToys/issues/27403
            if (args.Uri != null && args.Uri != _navigatedUri?.ToString())
            {
                args.Cancel = true;
                await ShowOpenUriDialogAsync(new Uri(args.Uri));
            }
        }

        private void PreviewWV2_NavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            if (args.IsSuccess)
            {
                _navigatedUri = Source;
            }

            // Don't raise NavigationCompleted event if NavigationStarting has been cancelled
            if (args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
            {
                NavigationCompleted?.Invoke(sender, args);
            }
        }

        private async Task ShowOpenUriDialogAsync(Uri uri)
        {
            OpenUriDialogContent.Text = uri.ToString();
            var result = await OpenUriDialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                await Launcher.LaunchUriAsync(uri);
            }
        }

        private void OpenUriDialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            var dataPackage = new DataPackage();
            dataPackage.SetText(OpenUriDialogContent.Text);
            Clipboard.SetContent(dataPackage);
        }

        private sealed partial class ContextMenuFlyout : MenuFlyout
        {
            protected override Control CreatePresenter()
            {
                Control presenter = base.CreatePresenter();
                presenter.KeyDown += Presenter_KeyDown;
                presenter.KeyUp += Presenter_KeyUp;
                return presenter;
            }

            private static void Presenter_KeyDown(object sender, KeyRoutedEventArgs e)
            {
                if (e.Handled ||
                    e.Key is VirtualKey.Escape or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu ||
                    e.KeyStatus.IsMenuKeyDown)
                {
                    return;
                }

                // Prevent unhandled keys (such as Left/Right, Ctrl+C, or Enter when no
                // enabled item is focused) from bubbling out of PopupRoot and invoking
                // Peek's unscoped global KeyboardAccelerators while the menu is open.
                e.Handled = true;
            }

            private static void Presenter_KeyUp(object sender, KeyRoutedEventArgs e)
            {
                if (!e.Handled && e.Key == VirtualKey.Delete)
                {
                    // Prevent Delete from bubbling to MainWindow.Content_KeyUp when all menu items are disabled.
                    e.Handled = true;
                }
            }
        }

        private sealed class ContextMenuSession
        {
            private readonly CoreWebView2ContextMenuRequestedEventArgs _args;
            private readonly Deferral _deferral;
            private readonly Microsoft.UI.Dispatching.DispatcherQueue? _dispatcherQueue;
            private readonly Action<ContextMenuSession> _onFinished;
            private bool _deferralCompleted;
            private bool _isClosed;
            private bool _isShown;

            public ContextMenuSession(
                CoreWebView2ContextMenuRequestedEventArgs args,
                Deferral deferral,
                Microsoft.UI.Dispatching.DispatcherQueue? dispatcherQueue,
                Action<ContextMenuSession> onFinished)
            {
                _args = args;
                _deferral = deferral;
                _dispatcherQueue = dispatcherQueue;
                _onFinished = onFinished;

                MenuFlyout = new ContextMenuFlyout();
                MenuFlyout.Closed += MenuFlyout_Closed;
            }

            public MenuFlyout MenuFlyout { get; }

            public void ShowAt(FrameworkElement placementTarget, FlyoutShowOptions showOptions)
            {
                _isShown = true;
                MenuFlyout.ShowAt(placementTarget, showOptions);
            }

            public bool TryCompleteDeferral(int? selectedCommandId)
            {
                if (_deferralCompleted)
                {
                    return false;
                }

                _deferralCompleted = true;

                try
                {
                    if (selectedCommandId.HasValue)
                    {
                        _args.SelectedCommandId = selectedCommandId.Value;
                    }
                }
                catch (Exception ex)
                {
                    Logger.LogError("Failed to set WebView2 context menu SelectedCommandId. " + ex.Message);
                }
                finally
                {
                    try
                    {
                        _deferral.Complete();
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError("Failed to complete WebView2 context menu deferral. " + ex.Message);
                    }

                    NotifyIfFinished();
                }

                return true;
            }

            public void Close()
            {
                _ = TryCompleteDeferral(null);

                if (_isShown && !_isClosed)
                {
                    _isClosed = true;
                    try
                    {
                        MenuFlyout.Hide();
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError("Failed to hide WebView2 context menu. " + ex.Message);
                    }
                }
                else
                {
                    _isClosed = true;
                }

                NotifyIfFinished();
            }

            private void MenuFlyout_Closed(object? sender, object e)
            {
                _isClosed = true;

                // In WinUI 3, MenuFlyout.Closed can fire before MenuFlyoutItem.Click.
                // Queue deferral completion at Low priority so a Click handler can set
                // args.SelectedCommandId before the deferral completes.
                if (!_deferralCompleted)
                {
                    if (_dispatcherQueue is null ||
                        !_dispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => _ = TryCompleteDeferral(null)))
                    {
                        _ = TryCompleteDeferral(null);
                    }
                }
                else
                {
                    NotifyIfFinished();
                }
            }

            private void NotifyIfFinished()
            {
                if (_isClosed && _deferralCompleted)
                {
                    _onFinished(this);
                }
            }
        }
    }
}
