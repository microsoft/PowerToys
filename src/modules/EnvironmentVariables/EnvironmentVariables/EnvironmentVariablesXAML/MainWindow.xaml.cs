// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using EnvironmentVariables.Win32;
using EnvironmentVariablesUILib;
using EnvironmentVariablesUILib.Helpers;
using EnvironmentVariablesUILib.ViewModels;
using ManagedCommon;
using Microsoft.PowerToys.Common.UI.Controls.Window;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIEx;
using WinUIEx.Messaging;

namespace EnvironmentVariables
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The activation monitor is owned by the WinUI window and disposed in its Closed handler.")]
    public sealed partial class MainWindow : WindowEx
    {
        private readonly WindowMessageMonitor _activationMonitor;

        private EnvironmentVariablesMainPage MainPage { get; }

        public MainWindow()
        {
            this.InitializeComponent();

            const string fallbackTitle = "Environment Variables";
            Title = fallbackTitle;
            titleBar.Title = fallbackTitle;

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(titleBar);
            TitleBarHelper.SetPreferredTheme(this);

            AppWindow.SetIcon("Assets/EnvironmentVariables/EnvironmentVariables.ico");

            var loader = ResourceLoaderInstance.ResourceLoader;
            var title = App.GetService<IElevationHelper>().IsElevated ? loader.GetString("WindowAdminTitle") : loader.GetString("WindowTitle");

            // The WinUI TitleBar control reads the owning window's title (AppWindow.Title) during a
            // deferred layout pass. If the native window title is empty at that instant, the windowing
            // layer can fault while resolving it and terminate the process. ResourceLoader.GetString
            // returns an empty string when the resource map can't be resolved at runtime, which would
            // leave the title empty here, so fall back to a non-empty product name to keep the native
            // window title populated.
            if (string.IsNullOrEmpty(title))
            {
                title = fallbackTitle;
            }

            Title = title;
            titleBar.Title = title;

            var handle = this.GetWindowHandle();
            RegisterWindow(handle);

            _activationMonitor = new WindowMessageMonitor(this);
            _activationMonitor.WindowMessageReceived += (_, e) =>
            {
                if (ModuleDirectLaunch.HandleActivationMessage(handle, e.Message.MessageId))
                {
                    e.Result = 0;
                    e.Handled = true;
                }
            };
            ModuleDirectLaunch.RegisterActivationWindow(handle);

            WindowHelpers.ForceTopBorder1PixelInsetOnWindows10(handle);
            WindowHelpers.BringToForeground(handle);

            MainPage = App.GetService<EnvironmentVariablesMainPage>();
        }

        private void Grid_Loaded(object sender, RoutedEventArgs e)
        {
            MainGrid.Children.Add(MainPage);
            Grid.SetRow(MainPage, 1);
        }

        private static readonly DispatcherQueue _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        private static NativeMethods.WinProc newWndProc;
        private static IntPtr oldWndProc = IntPtr.Zero;

        private void RegisterWindow(IntPtr handle)
        {
            newWndProc = new NativeMethods.WinProc(WndProc);

            oldWndProc = NativeMethods.SetWindowLongPtr(handle, NativeMethods.WindowLongIndexFlags.GWL_WNDPROC, newWndProc);
        }

        private static IntPtr WndProc(IntPtr hWnd, NativeMethods.WindowMessage msg, IntPtr wParam, IntPtr lParam)
        {
            switch (msg)
            {
                case NativeMethods.WindowMessage.WM_SETTINGSCHANGED:
                    {
                        var lParamStr = Marshal.PtrToStringUni(lParam);
                        if (lParamStr == "Environment")
                        {
                            // Do not react on self - not nice, re-check this
                            if (wParam != (IntPtr)0x12345)
                            {
                                var viewModel = App.GetService<MainViewModel>();
                                viewModel.EnvironmentState = EnvironmentVariablesUILib.Models.EnvironmentState.EnvironmentMessageReceived;
                            }
                        }

                        break;
                    }

                default:
                    break;
            }

            return NativeMethods.CallWindowProc(oldWndProc, hWnd, msg, wParam, lParam);
        }

        private void Window_Closed(object sender, WindowEventArgs args)
        {
            _activationMonitor.Dispose();
            (App.Current as EnvironmentVariables.App).EtwTrace?.Dispose();
        }
    }
}
