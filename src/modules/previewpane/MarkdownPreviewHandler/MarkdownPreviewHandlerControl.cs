// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.IO.Abstractions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

using Common;
using Microsoft.PowerToys.PreviewHandler.Markdown.Properties;
using Microsoft.PowerToys.PreviewHandler.Markdown.Telemetry.Events;
using Microsoft.PowerToys.Telemetry;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Windows.System;

namespace Microsoft.PowerToys.PreviewHandler.Markdown
{
    /// <summary>
    /// Win Form Implementation for Markdown Preview Handler.
    /// </summary>
    public partial class MarkdownPreviewHandlerControl : FormHandlerControl
    {
        private static readonly IFileSystem FileSystem = new FileSystem();
        private static readonly IPath Path = FileSystem.Path;
        private static readonly IFile File = FileSystem.File;

        /// <summary>
        /// RichTextBox control to display if external images are blocked.
        /// </summary>
        private RichTextBox? _infoBar;

        /// <summary>
        /// Extended Browser Control to display markdown html.
        /// </summary>
        private WebView2? _browser;

        /// <summary>
        /// WebView2 Environment
        /// </summary>
        private CoreWebView2Environment? _webView2Environment;

        /// <summary>
        /// Name of the virtual host
        /// </summary>
        public const string VirtualHostName = "PowerToysLocalMarkdown";

        /// <summary>
        /// URI of the local file saved with the contents
        /// </summary>
        private Uri? _localFileURI;

        /// <summary>
        /// True if external image is blocked, false otherwise.
        /// </summary>
        private bool _infoBarDisplayed;

        private string _markdownDirectory = string.Empty;
        private string _allowedBasePath = string.Empty;
        private bool _allowLocalImages;

        /// <summary>
        /// Gets the path of the current assembly.
        /// </summary>
        /// <remarks>
        /// Source: https://stackoverflow.com/a/283917/14774889
        /// </remarks>
        public static string? AssemblyDirectory
        {
            get
            {
                string codeBase = AppContext.BaseDirectory;
                UriBuilder uri = new UriBuilder(codeBase);
                string path = Uri.UnescapeDataString(uri.Path);
                return Path.GetDirectoryName(path);
            }
        }

        /// <summary>
        /// Represent WebView2 user data folder path.
        /// </summary>
        private string _webView2UserDataFolder = System.Environment.GetEnvironmentVariable("USERPROFILE") +
                                "\\AppData\\LocalLow\\Microsoft\\PowerToys\\MarkdownPreview-Temp";

        /// <summary>
        /// Initializes a new instance of the <see cref="MarkdownPreviewHandlerControl"/> class.
        /// </summary>
        public MarkdownPreviewHandlerControl()
        {
            this.SetBackgroundColor(Settings.BackgroundColor);
        }

        /// <summary>
        /// Start the preview on the Control.
        /// </summary>
        /// <param name="dataSource">Path to the file.</param>
        public override void DoPreview<T>(T dataSource)
        {
            if (global::PowerToys.GPOWrapper.GPOWrapper.GetConfiguredMarkdownPreviewEnabledValue() == global::PowerToys.GPOWrapper.GpoRuleConfigured.Disabled)
            {
                // GPO is disabling this utility. Show an error message instead.
                _infoBarDisplayed = true;
                _infoBar = GetTextBoxControl(Resources.GpoDisabledErrorText);
                Resize += FormResized;
                Controls.Add(_infoBar);
                base.DoPreview(dataSource);

                return;
            }

            FilePreviewCommon.Helper.CleanupTempDir(_webView2UserDataFolder);

            _infoBarDisplayed = false;

            try
            {
                if (!(dataSource is string filePath))
                {
                    throw new ArgumentException($"{nameof(dataSource)} for {nameof(MarkdownPreviewHandlerControl)} must be a string but was a '{typeof(T)}'");
                }

                _allowLocalImages = Settings.GetLocalImagesEnabled();
                _markdownDirectory = Path.GetDirectoryName(filePath) ?? string.Empty;

                _allowedBasePath = _markdownDirectory;
                if (_markdownDirectory.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    string trimmed = _markdownDirectory.Substring(2);
                    int firstSep = trimmed.IndexOf('\\');
                    int secondSep = firstSep >= 0 ? trimmed.IndexOf('\\', firstSep + 1) : -1;
                    if (secondSep >= 0)
                    {
                        _allowedBasePath = string.Concat(@"\\", trimmed.AsSpan(0, secondSep));
                    }
                }

                string fileText = File.ReadAllText(filePath);

                if (!_allowLocalImages)
                {
                    Regex imageTagRegex = new Regex(@"<[ ]*img.*>");
                    if (imageTagRegex.IsMatch(fileText))
                    {
                        _infoBarDisplayed = true;
                    }
                }

                string markdownHTML = FilePreviewCommon.MarkdownHelper.MarkdownHtml(fileText, Settings.GetTheme(), filePath, ImagesBlockedCallBack, _allowLocalImages, _allowedBasePath);

                _browser = new WebView2()
                {
                    Dock = DockStyle.Fill,
                    DefaultBackgroundColor = Color.Transparent,
                };

                var webView2Options = new CoreWebView2EnvironmentOptions("--block-new-web-contents");
                ConfiguredTaskAwaitable<CoreWebView2Environment>.ConfiguredTaskAwaiter
                        webView2EnvironmentAwaiter = CreateWebView2EnvironmentAsync(_webView2UserDataFolder, webView2Options)
                            .ConfigureAwait(true).GetAwaiter();
                webView2EnvironmentAwaiter.OnCompleted(async () =>
                {
                    try
                    {
                        _webView2Environment = webView2EnvironmentAwaiter.GetResult();
                        await _browser.EnsureCoreWebView2Async(_webView2Environment).ConfigureAwait(true);
                        _browser.CoreWebView2.SetVirtualHostNameToFolderMapping(VirtualHostName, AssemblyDirectory, CoreWebView2HostResourceAccessKind.Deny);
                        _browser.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = false;
                        _browser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
                        _browser.CoreWebView2.Settings.AreDevToolsEnabled = false;
                        _browser.CoreWebView2.Settings.AreHostObjectsAllowed = false;
                        _browser.CoreWebView2.Settings.IsGeneralAutofillEnabled = false;
                        _browser.CoreWebView2.Settings.IsPasswordAutosaveEnabled = false;
                        _browser.CoreWebView2.Settings.IsScriptEnabled = false;
                        _browser.CoreWebView2.Settings.IsWebMessageEnabled = false;

                        // Don't load any resources except virtual host mapped ones.
                        _browser.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                        _browser.CoreWebView2.WebResourceRequested += (object? sender, CoreWebView2WebResourceRequestedEventArgs e) =>
                        {
                            // Allow the local HTML file
                            if (_localFileURI != null && new Uri(e.Request.Uri) == _localFileURI)
                            {
                                return;
                            }

                            // Serve virtual host image requests (localmdimages) directly. WebView2
                            // Runtime 150+ no longer serves UNC/network paths through
                            // SetVirtualHostNameToFolderMapping, so the image bytes are read here
                            // after re-validating the resolved path against the allowed base path.
                            if (_allowLocalImages && e.Request.Uri.StartsWith("https://localmdimages/", StringComparison.OrdinalIgnoreCase))
                            {
                                if (FilePreviewCommon.HTMLParsingExtension.TryResolveVirtualUrl(e.Request.Uri, _allowedBasePath, out string? imagePath) && File.Exists(imagePath))
                                {
                                    try
                                    {
                                        var imageStream = new MemoryStream(File.ReadAllBytes(imagePath));
                                        e.Response = _browser.CoreWebView2.Environment.CreateWebResourceResponse(imageStream, 200, "OK", "Content-Type: " + GetImageContentType(imagePath));
                                        return;
                                    }
                                    catch (IOException)
                                    {
                                    }
                                    catch (UnauthorizedAccessException)
                                    {
                                    }
                                }

                                e.Response = _browser.CoreWebView2.Environment.CreateWebResourceResponse(null, 404, "Not Found", null);
                                return;
                            }

                            // Block everything else
                            e.Response = _browser.CoreWebView2.Environment.CreateWebResourceResponse(null, 403, "Forbidden", null);
                        };

                        _browser.CoreWebView2.ContextMenuRequested += (object? sender, CoreWebView2ContextMenuRequestedEventArgs args) =>
                        {
                            var menuItems = args.MenuItems;

                            if (!menuItems.IsReadOnly)
                            {
                                var copyMenuItem = menuItems.FirstOrDefault(menuItem => menuItem.Name == "copy");

                                menuItems.Clear();

                                if (copyMenuItem != null)
                                {
                                    menuItems.Add(copyMenuItem);
                                }
                            }
                        };

                        // WebView2.NavigateToString() limitation
                        // See https://learn.microsoft.com/dotnet/api/microsoft.web.webview2.core.corewebview2.navigatetostring?view=webview2-dotnet-1.0.864.35#remarks
                        // While testing the limit, it turned out it is ~1.5MB of UTF-8 encoded content, so to be on the safe side we check the UTF-8 byte count.
                        // Using character count (string.Length) is not sufficient because multi-byte UTF-8 characters (e.g. CJK) can cause the byte size to exceed the limit even when the character count is below it.
                        if (System.Text.Encoding.UTF8.GetByteCount(markdownHTML) > 1_500_000)
                        {
                            string filename = _webView2UserDataFolder + "\\" + Guid.NewGuid().ToString() + ".html";
                            File.WriteAllText(filename, markdownHTML);
                            _localFileURI = new Uri(filename);
                            _browser.Source = _localFileURI;
                        }
                        else
                        {
                            _browser.NavigateToString(markdownHTML);
                        }

                        Controls.Add(_browser);

                        _browser.NavigationStarting += async (object? sender, CoreWebView2NavigationStartingEventArgs args) =>
                        {
                            if (args.Uri != null && args.Uri != _localFileURI?.ToString() && args.IsUserInitiated)
                            {
                                args.Cancel = true;

                                // Only allow http and https schemes to be opened externally.
                                // Block all other URI schemes (e.g. calculator:, search-ms:, etc.)
                                // to prevent arbitrary protocol handler execution from the preview pane.
                                if (Uri.TryCreate(args.Uri, UriKind.Absolute, out Uri? uri) &&
                                    (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                                {
                                    await Launcher.LaunchUriAsync(uri);
                                }
                            }
                        };

                        if (_infoBarDisplayed)
                        {
                            string message = _allowLocalImages
                                ? Resources.RemoteImagesBlockedInfoText
                                : Resources.BlockedImageInfoText;
                            _infoBar = GetTextBoxControl(message);
                            Resize += FormResized;
                            Controls.Add(_infoBar);
                        }
                    }
                    catch (NullReferenceException)
                    {
                    }
                    catch (Exception ex)
                    {
                        // WebView2 initialization can fail with a COMException (e.g. timeout or resource in use).
                        // This callback is async void, so an escaping exception would crash the preview host.
                        if (!IsDisposed && !Disposing)
                        {
                            ShowPreviewError(ex);
                        }
                    }
                });

                try
                {
                    PowerToysTelemetry.Log.WriteEvent(new MarkdownFilePreviewed());
                }
                catch
                { // Should not crash if sending telemetry is failing. Ignore the exception.
                }
            }
            catch (Exception ex)
            {
                ShowPreviewError(ex);
            }
            finally
            {
                base.DoPreview(dataSource);
            }
        }

        /// <summary>
        /// Creates the WebView2 environment used to render the Markdown preview.
        /// </summary>
        /// <param name="userDataFolder">The WebView2 user data folder path.</param>
        /// <param name="options">The WebView2 environment options.</param>
        /// <returns>A task representing the asynchronous environment creation.</returns>
        protected virtual Task<CoreWebView2Environment> CreateWebView2EnvironmentAsync(string userDataFolder, CoreWebView2EnvironmentOptions options)
        {
            return CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder, options: options);
        }

        /// <summary>
        /// Reports a preview failure and replaces the preview with an error info bar.
        /// </summary>
        /// <param name="ex">The exception which occurred.</param>
        private void ShowPreviewError(Exception ex)
        {
            try
            {
                PowerToysTelemetry.Log.WriteEvent(new MarkdownFilePreviewError { Message = ex.Message });
            }
            catch
            { // Should not crash if sending telemetry is failing. Ignore the exception.
            }

            Controls.Clear();
            _infoBarDisplayed = true;
            _infoBar = GetTextBoxControl(Resources.MarkdownNotPreviewedError);
            Resize += FormResized;
            Controls.Add(_infoBar);
        }

        /// <summary>
        /// Gets a textbox control.
        /// </summary>
        /// <param name="message">Message to be displayed in textbox.</param>
        /// <returns>An object of type <see cref="RichTextBox"/>.</returns>
        private RichTextBox GetTextBoxControl(string message)
        {
            RichTextBox richTextBox = new RichTextBox
            {
                Text = message,
                BackColor = Color.LightYellow,
                Multiline = true,
                Dock = DockStyle.Top,
                ReadOnly = true,
            };
            richTextBox.ContentsResized += RTBContentsResized;
            richTextBox.ScrollBars = RichTextBoxScrollBars.None;
            richTextBox.BorderStyle = BorderStyle.None;

            return richTextBox;
        }

        /// <summary>
        /// Callback when RichTextBox is resized.
        /// </summary>
        /// <param name="sender">Reference to resized control.</param>
        /// <param name="e">Provides data for the resize event.</param>
        private void RTBContentsResized(object? sender, ContentsResizedEventArgs e)
        {
            if (sender is RichTextBox richTextBox)
            {
                richTextBox.Height = e.NewRectangle.Height + 5;
            }
        }

        /// <summary>
        /// Callback when form is resized.
        /// </summary>
        /// <param name="sender">Reference to resized control.</param>
        /// <param name="e">Provides data for the event.</param>
        private void FormResized(object? sender, EventArgs e)
        {
            if (_infoBarDisplayed && _infoBar != null)
            {
                _infoBar.Width = Width;
            }
        }

        /// <summary>
        /// Returns the HTTP Content-Type for an image file based on its extension.
        /// </summary>
        /// <param name="imagePath">Path of the image file.</param>
        /// <returns>The content type string.</returns>
        private static string GetImageContentType(string imagePath)
        {
            return Path.GetExtension(imagePath).ToUpperInvariant() switch
            {
                ".PNG" => "image/png",
                ".JPG" or ".JPEG" => "image/jpeg",
                ".GIF" => "image/gif",
                ".BMP" => "image/bmp",
                ".WEBP" => "image/webp",
                ".SVG" => "image/svg+xml",
                ".ICO" => "image/x-icon",
                ".TIF" or ".TIFF" => "image/tiff",
                ".AVIF" => "image/avif",
                _ => "application/octet-stream",
            };
        }

        /// <summary>
        /// Callback when image is blocked by extension.
        /// </summary>
        private void ImagesBlockedCallBack()
        {
            _infoBarDisplayed = true;
        }
    }
}
