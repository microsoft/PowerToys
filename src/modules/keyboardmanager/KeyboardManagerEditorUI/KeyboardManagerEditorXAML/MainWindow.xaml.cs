// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using KeyboardManagerEditorUI.Helpers;
using ManagedCommon;
using Microsoft.PowerToys.Common.UI.Controls.Window;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.Foundation;
using Windows.Foundation.Collections;
using WinUIEx;

namespace KeyboardManagerEditorUI
{
    public sealed partial class MainWindow : WindowEx
    {
        private const int SwRestore = 9;
        private bool _isClosed;
        private bool _refreshedServiceStatusDuringBringToForeground;
        private bool _suppressServiceStatusRefreshOnActivate;

        public MainWindow()
        {
            this.InitializeComponent();
            SetTitleBar();
            this.Activated += MainWindow_Activated;
            this.Closed += MainWindow_Closed;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        internal void ActivateOnLaunch()
        {
            if (_isClosed)
            {
                return;
            }

            // MainPage() just refreshed service status during construction, so skip the redundant
            // synchronous process enumeration during the initial launch activation sequence.
            _suppressServiceStatusRefreshOnActivate = true;
            try
            {
                this.Activate();
                BringToForegroundCore();
            }
            finally
            {
                _suppressServiceStatusRefreshOnActivate = false;
            }
        }

        internal void BringToForeground()
        {
            if (_isClosed)
            {
                return;
            }

            _refreshedServiceStatusDuringBringToForeground = false;
            if (!BringToForegroundCore())
            {
                return;
            }

            if (!_isClosed && !_refreshedServiceStatusDuringBringToForeground)
            {
                MainPageContent?.RefreshServiceStatus();
            }
        }

        private bool BringToForegroundCore()
        {
            if (_isClosed)
            {
                return false;
            }

            IntPtr hwnd = this.GetWindowHandle();
            if (hwnd == IntPtr.Zero)
            {
                return false;
            }

            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SwRestore);
            }

            WindowHelpers.BringToForeground(hwnd);
            this.Activate();
            return true;
        }

        private void SetTitleBar()
        {
            ExtendsContentIntoTitleBar = true;
            this.SetIcon(@"Assets\KeyboardManagerEditor\Keyboard.ico");
            this.SetTitleBar(titleBar);
            TitleBarHelper.SetPreferredTheme(this);

            Title = "Keyboard Manager";
            WindowHelpers.ForceTopBorder1PixelInsetOnWindows10(this.GetWindowHandle());
        }

        private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
            {
                // Release the keyboard hook when the window is deactivated
                try
                {
                    KeyboardHookHelper.Instance.CleanupHook();
                }
                finally
                {
                    MainPageContent?.FlushPendingRemapCountTelemetry();
                }
            }
            else
            {
                if (!_suppressServiceStatusRefreshOnActivate)
                {
                    _refreshedServiceStatusDuringBringToForeground = true;
                    MainPageContent?.RefreshServiceStatus();
                }

                MainPageContent?.ReloadIfChangedOnDisk();
            }
        }

        private void MainWindow_Closed(object sender, WindowEventArgs args)
        {
            _isClosed = true;
            try
            {
                KeyboardHookHelper.Instance.Dispose();
            }
            finally
            {
                MainPageContent?.Dispose();
            }

            this.Activated -= MainWindow_Activated;
            this.Closed -= MainWindow_Closed;
        }

        private void SearchBox_FindInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (!SearchBox.IsEnabled)
            {
                return;
            }

            SearchBox.Focus(FocusState.Programmatic);
            args.Handled = true;
        }
    }
}
