// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using ManagedCommon;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinUIEx;

namespace Microsoft.PowerToys.TextExpander.Editor;

public partial class App : Application
{
    private const uint WmClose = 0x0010;

    private readonly HashSet<int> _runners = new();
    private DispatcherQueue _dispatcher;
    private WindowEx _window;

    public App()
    {
        string language = LanguageHelper.LoadLanguage();
        if (!string.IsNullOrEmpty(language))
        {
            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language;
        }

        InitializeComponent();
        UnhandledException += (_, e) => Logger.LogError("Unhandled Text Expander editor exception.", e.Exception);
    }

    internal static Window EditorWindow { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new WindowEx
        {
            Title = ResourceLoaderInstance.ResourceLoader.GetString("TextExpander_EditorTitle"),
            MinWidth = 640,
            MinHeight = 480,
            Width = 1000,
            Height = 800,
            SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop(),
        };

        string icon = Path.Combine(AppContext.BaseDirectory, "PowerToys.TextExpander.ico");
        if (File.Exists(icon))
        {
            _window.AppWindow.SetIcon(icon);
        }

        EditorWindow = _window;
        var page = new TextExpanderPage();
        _window.Content = page;

        // Keyboard Manager's title bar: the page draws it, with the search box, and the caption buttons follow the theme.
        _window.ExtendsContentIntoTitleBar = true;
        _window.SetTitleBar(page.AppTitleBar);
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            _window.AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        }

        WindowHelpers.ForceTopBorder1PixelInsetOnWindows10(_window.GetWindowHandle());

        // The snippet dialog covers only the content, so the title bar's close button and Alt+F4 would
        // otherwise lose an edited snippet without asking.
        _window.AppWindow.Closing += (_, e) =>
        {
            if (page.AskToDiscardBeforeClosing())
            {
                // Shown, in case the close came from the taskbar while the window was minimized.
                e.Cancel = true;
                ActivateEditor();
            }
        };
        _window.Closed += (_, _) =>
        {
            EditorWindow = null;
            _window = null;
        };
        _dispatcher = _window.DispatcherQueue;
        ActivateEditor();
        FollowRunner(Program.RunnerProcessId(Environment.CommandLine));
    }

    /// <summary>
    /// Closes the editor when the PowerToys runner that opened it exits, as Settings and the other PowerToys windows close.
    /// It closes as the title bar's close button does, so a snippet with changes not saved yet asks first.
    /// </summary>
    internal void FollowRunner(int? runnerProcessId)
    {
        if (runnerProcessId is not int runner)
        {
            return;
        }

        lock (_runners)
        {
            if (!_runners.Add(runner))
            {
                return;
            }
        }

        RunnerHelper.WaitForPowerToysRunner(runner, () => _dispatcher?.TryEnqueue(() =>
        {
            if (_window is not null)
            {
                _ = PostMessageW(_window.GetWindowHandle(), WmClose, 0, 0);
            }
        }));
    }

    internal void ActivateEditor()
    {
        WindowEx window = _window;
        if (window is null)
        {
            return;
        }

        window.DispatcherQueue.TryEnqueue(() =>
        {
            if (_window is null)
            {
                return;
            }

            if (_window.AppWindow.Presenter is OverlappedPresenter presenter
                && presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            _window.Activate();
            _window.BringToFront();
        });
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint window, uint message, nint wParam, nint lParam);
}
