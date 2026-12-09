// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Settings;
using ManagedCommon;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.Foundation.Collections;

namespace KeyboardManagerEditorUI
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        private readonly SingleInstanceHelper? _singleInstance;

        /// <summary>
        /// Initializes a new instance of the <see cref="App"/> class.
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
            : this(null)
        {
        }

        internal App(SingleInstanceHelper? singleInstance)
        {
            _singleInstance = singleInstance;

            string appLanguage = LanguageHelper.LoadLanguage();
            if (!string.IsNullOrEmpty(appLanguage))
            {
                Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = appLanguage;
            }

            // Initialize the logger synchronously, before anything else can log. Doing this on a
            // background task races window creation, so a failure during startup leaves no trace
            // at all - which is exactly what happened in #49399.
            Logger.InitializeLogger("\\Keyboard Manager\\WinUI3Editor\\Logs");

            this.InitializeComponent();

            UnhandledException += App_UnhandledException;

            SettingsManager.CorrelateServiceAndEditorMappings();
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            Logger.LogInfo("keyboard-manager WinUI3 editor is creating its main window");

            MainWindow = new MainWindow();
            MainWindow mainWindow = MainWindow;
            DispatcherQueue dispatcherQueue = mainWindow.DispatcherQueue;

            _singleInstance?.RegisterActivationCallback(() =>
            {
                dispatcherQueue.TryEnqueue(() => mainWindow.BringToForeground());
            });
            mainWindow.Closed += (_, _) => _singleInstance?.StopListeningForActivation();

            dispatcherQueue.TryEnqueue(() =>
            {
                mainWindow.Activate();
                mainWindow.BringToForeground();
                dispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    (mainWindow.Content as FrameworkElement)?.UpdateLayout();
                });
            });

            Logger.LogInfo("keyboard-manager WinUI3 editor window is launched");
        }

        /// <summary>
        /// Log the unhandled exception for the editor.
        /// </summary>
        private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            Logger.LogError("Unhandled exception", e.Exception);
        }

        internal static MainWindow MainWindow { get; private set; } = null!;
    }
}
