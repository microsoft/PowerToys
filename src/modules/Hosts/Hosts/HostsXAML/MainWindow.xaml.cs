// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Hosts.Helpers;
using HostsEditor.Telemetry;
using HostsUILib.Helpers;
using HostsUILib.Views;
using ManagedCommon;
using Microsoft.PowerToys.Common.UI.Controls.Window;
using Microsoft.PowerToys.Telemetry;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.ApplicationModel.Resources;
using WinUIEx;
using WinUIEx.Messaging;

namespace Hosts
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The activation monitor is owned by the WinUI window and disposed in its Closed handler.")]
    public sealed partial class MainWindow : WindowEx
    {
        private readonly WindowMessageMonitor _activationMonitor;

        private HostsMainPage MainPage { get; }

        public MainWindow()
        {
            InitializeComponent();

            const string fallbackTitle = "Hosts File Editor";
            Title = fallbackTitle;
            titleBar.Title = fallbackTitle;

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(titleBar);
            TitleBarHelper.SetPreferredTheme(this);

            AppWindow.SetIcon("Assets/Hosts/Hosts.ico");

            var loader = new ResourceLoader("PowerToys.HostsUILib.pri", "PowerToys.HostsUILib/Resources");

            var title = Host.GetService<IElevationHelper>().IsElevated ? loader.GetString("WindowAdminTitle") : loader.GetString("WindowTitle");

            // Guard against an empty title: ResourceLoader.GetString returns "" when the resource
            // map can't be resolved, and an empty native window title can fault the WinUI TitleBar
            // control while it reads AppWindow.Title during a deferred layout pass.
            if (string.IsNullOrEmpty(title))
            {
                title = fallbackTitle;
            }

            Title = title;
            titleBar.Title = title;

            var handle = this.GetWindowHandle();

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

            MainPage = Host.GetService<HostsMainPage>();

            PowerToysTelemetry.Log.WriteEvent(new HostEditorStartFinishEvent() { TimeStamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
        }

        private void Grid_Loaded(object sender, RoutedEventArgs e)
        {
            MainGrid.Children.Add(MainPage);
            Grid.SetRow(MainPage, 1);
        }

        private void WindowEx_Closed(object sender, WindowEventArgs args)
        {
            _activationMonitor.Dispose();
            (Application.Current as App).EtwTrace?.Dispose();
        }
    }
}
