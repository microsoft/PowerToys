// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;

using ManagedCommon.Threading;
using Microsoft.PowerToys.Telemetry;
using PowerToys.Interop;

namespace Microsoft.PowerToys.PreviewHandler.Markdown
{
    internal static class Program
    {
        private static CancellationTokenSource _tokenSource = new CancellationTokenSource();

        private static MarkdownPreviewHandlerControl? _previewHandlerControl;

        /// <summary>
        ///  The main entry point for the application.
        /// </summary>
        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                // The out-of-process preview host inherits File Explorer's working directory, which can be
                // an AppContainer-ACL-restricted folder that breaks WebView2's sandboxed child processes.
                // Reset it to this handler's own install directory. Best-effort by design: if the directory
                // cannot be changed we still continue, so only the expected filesystem/ACL exceptions are swallowed.
                System.IO.Directory.SetCurrentDirectory(AppContext.BaseDirectory);
            }
            catch (Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException or System.Security.SecurityException or System.ArgumentException)
            {
            }

            ApplicationConfiguration.Initialize();
            if (args != null)
            {
                if (args.Length == 6)
                {
                    ETWTrace etwTrace = new ETWTrace(Path.Combine(Environment.GetEnvironmentVariable("USERPROFILE")!, "AppData", "LocalLow", "Microsoft", "PowerToys", "etw"));

                    string filePath = args[0];
                    IntPtr hwnd = IntPtr.Parse(args[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

                    int left = Convert.ToInt32(args[2], 10);
                    int right = Convert.ToInt32(args[3], 10);
                    int top = Convert.ToInt32(args[4], 10);
                    int bottom = Convert.ToInt32(args[5], 10);
                    Rectangle s = new Rectangle(left, top, right - left, bottom - top);

                    _previewHandlerControl = new MarkdownPreviewHandlerControl();

                    if (!_previewHandlerControl.SetWindow(hwnd, s))
                    {
                        return;
                    }

                    _previewHandlerControl.DoPreview(filePath);

                    var syncContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
                    NativeEventWaiter.WaitForEventLoop(
                        Constants.MarkdownPreviewResizeEvent(),
                        () =>
                        {
                            Rectangle s = default;
                            if (!_previewHandlerControl.SetRect(s))
                            {
                                etwTrace?.Dispose();

                                // When the parent HWND became invalid, the application won't respond to Application.Exit().
                                Environment.Exit(0);
                            }
                        },
                        action => syncContext.Post(_ => action(), null),
                        _tokenSource.Token);

                    etwTrace?.Dispose();
                }
                else
                {
                    MessageBox.Show("Wrong number of args: " + args.Length.ToString(CultureInfo.InvariantCulture));
                }
            }

            // To customize application configuration such as set high DPI settings or default font,
            // see https://aka.ms/applicationconfiguration.
            Application.Run();
        }
    }
}
