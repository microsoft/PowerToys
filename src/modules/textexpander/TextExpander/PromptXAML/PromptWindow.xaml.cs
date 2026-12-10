// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.System;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Reusable dialog window shared by <c>{{prompt:Label}}</c> questions and multi-match clipboard choices.
/// Kept hidden between uses on the lazily-started prompt STA thread so the engine never repeatedly destroys
/// extended-titlebar WinUI windows (avoiding microsoft/microsoft-ui-xaml#12210 and stop-the-world GC pauses
/// inside the keyboard-hook process).
/// </summary>
public sealed partial class PromptWindow : Window
{
    private const double WidthDip = 420;
    private const double PromptEstimatedHeightDip = 209.6;
    private const double ChoiceEstimatedHeightDip = 300;
    private const string IconFileName = "PowerToys.TextExpander.ico";

    private readonly IntPtr _handle;
    private readonly OverlappedPresenter _presenter;
    private IntPtr _currentMonitor;
    private RectInt32 _workArea = new(0, 0, 1024, 768);
    private double _scale = 1.0;

    private WindowMode _mode;
    private PromptRequest _request;
    private Action? _accepted;
    private Action<string?>? _done;
    private bool _finishing = true;
    private bool _allowRealClose;
    private int _showGeneration;
    private int _finalizedGeneration;

    internal PromptWindow()
    {
        InitializeComponent();
        _handle = WinRT.Interop.WindowNative.GetWindowHandle(this);

        Title = PromptText.Title;
        TitleText.Text = PromptText.Title;
        CancelButton.Content = PromptText.CancelText;
        AnswerError.Text = PromptText.RequiredError;

        string icon = Path.Combine(AppContext.BaseDirectory, IconFileName);
        if (File.Exists(icon))
        {
            TitleBarIcon.Source = new BitmapImage(new Uri(icon));
            AppWindow.SetIcon(icon);
        }

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        }

        _presenter = OverlappedPresenter.CreateForDialog();
        AppWindow.SetPresenter(_presenter);
        AppWindow.IsShownInSwitchers = false;

        // Intercept user close (close button / Alt+F4) to hide and reuse rather than destroy.
        AppWindow.Closing += OnAppWindowClosing;
    }

    private string? SelectedOption => (Options.SelectedItem as ClipboardChoiceOption)?.Text;

    /// <summary>Shows the window configured for a <c>{{prompt}}</c> question.</summary>
    internal void ShowPrompt(PromptRequest request, IntPtr target, Action? accepted, Action<string?> done)
    {
        int generation = ++_showGeneration;
        _mode = WindowMode.Prompt;
        _request = request;
        _accepted = accepted;
        _done = done;
        _finishing = false;

        ChoicePanel.Visibility = Visibility.Collapsed;
        Options.ItemsSource = null;
        Options.SelectedIndex = -1;

        PromptPanel.Visibility = Visibility.Visible;
        Answer.Header = PromptText.Label(request.Label);
        Answer.Text = string.Empty;
        Answer.ClearUndoRedoHistory();
        AnswerError.Visibility = Visibility.Collapsed;
        PrimaryButton.Content = PromptText.OkText;
        PrimaryButton.IsEnabled = !request.Required;

        Present(target, WidthDip, PromptEstimatedHeightDip, generation);
    }

    /// <summary>Shows the window configured for picking among clipboard matches or history copies.</summary>
    internal void ShowChoice(ClipboardChoice choice, IntPtr target, Action? accepted, Action<string?> done)
    {
        int generation = ++_showGeneration;
        _mode = WindowMode.Choice;
        _request = default;
        _accepted = accepted;
        _done = done;
        _finishing = false;

        PromptPanel.Visibility = Visibility.Collapsed;
        Answer.Text = string.Empty;
        Answer.ClearUndoRedoHistory();
        AnswerError.Visibility = Visibility.Collapsed;

        ChoicePanel.Visibility = Visibility.Visible;
        Heading.Text = ClipboardChoiceText.Heading(choice);
        AutomationProperties.SetName(Options, Heading.Text);
        Options.ItemsSource = choice.Options.Select((option, index) => new ClipboardChoiceOption(option, index + 1)).ToList();
        Options.SelectedIndex = 0;
        PrimaryButton.Content = ClipboardChoiceText.InsertText;
        PrimaryButton.IsEnabled = true;

        // Wider with larger text, so as much of each match shows at 200% text as at 100%; up to its screen's width.
        Present(target, PromptWindowSize.ForTextScale(WidthDip, SystemTextScale.Current()), ChoiceEstimatedHeightDip, generation);
    }

    /// <summary>Cancels the active interaction and hides the window. Called on the prompt thread.</summary>
    internal void Cancel() => Finish(accepted: false, explicitResult: null);

    /// <summary>Closes the reusable window cleanly during engine shutdown. Called on the prompt thread.</summary>
    internal void DestroyForShutdown()
    {
        _allowRealClose = true;
        Finish(accepted: false, explicitResult: null);
        try
        {
            Close();
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException)
        {
            // Already closed.
        }
    }

    private void Present(IntPtr target, double widthDip, double estimatedHeightDip, int generation)
    {
        Place(target, widthDip, estimatedHeightDip);

        // Briefly cloak while WinUI lays out and commits the fresh frame so the previous hidden frame
        // or an intermediate height never flashes on screen (PowerToys #49489).
        SetCloak(true);
        _presenter.IsAlwaysOnTop = true;
        AppWindow.Show(activateWindow: true);
        Activate();

        if (Root.IsLoaded)
        {
            _ = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => _ = FinalizeShowAsync(generation));
        }
    }

    private void Place(IntPtr target, double widthDip, double heightDip)
    {
        PromptScreen.Choice screen = PromptScreen.Choose(target);
        IntPtr monitor = screen.Basis == PromptScreen.Basis.Window
            ? Native.MonitorFromWindow(target, Native.MONITOR_DEFAULTTONEAREST)
            : Native.MonitorFromPoint(screen.Point, Native.MONITOR_DEFAULTTONEAREST);

        _scale = Native.GetDpiForMonitor(monitor, Native.MDT_EFFECTIVE_DPI, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1.0;
        var info = new Native.MONITORINFO { CbSize = (uint)Marshal.SizeOf<Native.MONITORINFO>() };
        _workArea = Native.GetMonitorInfoW(monitor, ref info)
            ? new RectInt32(
                info.RcWork.Left,
                info.RcWork.Top,
                info.RcWork.Right - info.RcWork.Left,
                info.RcWork.Bottom - info.RcWork.Top)
            : new RectInt32(0, 0, 1024, 768);

        // Move to the destination monitor first when changing screens so Win32 updates the window DPI
        // before measuring its real non-client frame delta.
        if (_currentMonitor != monitor)
        {
            AppWindow.MoveAndResize(new RectInt32(_workArea.X, _workArea.Y, 1, 1));
            _currentMonitor = monitor;
        }

        SizeInt32 window = AppWindow.Size;
        Native.GetClientRect(_handle, out Native.RECT client);
        int width = PromptWindowSize.WindowPixels(window.Width, client.Right - client.Left, widthDip, _scale, _workArea.Width);
        int height = PromptWindowSize.WindowPixels(window.Height, client.Bottom - client.Top, heightDip, _scale, _workArea.Height);
        AppWindow.MoveAndResize(CenteredRect(width, height));
    }

    private void FitHeightToContent(bool center)
    {
        Root.UpdateLayout();

        // Measure against the real client width rather than XamlRoot.Size.Width, which can still reflect
        // the prior mode's width or DPI on reuse.
        double scale = Root.XamlRoot?.RasterizationScale is > 0 ? Root.XamlRoot.RasterizationScale : _scale;
        Native.GetClientRect(_handle, out Native.RECT client);
        double clientWidthDip = Math.Max(1.0, (client.Right - client.Left) / scale);
        Root.Measure(new global::Windows.Foundation.Size(clientWidthDip, double.PositiveInfinity));

        SizeInt32 window = AppWindow.Size;
        int height = PromptWindowSize.WindowPixels(window.Height, client.Bottom - client.Top, Root.DesiredSize.Height, scale, _workArea.Height);
        if (height == window.Height)
        {
            return;
        }

        if (center)
        {
            AppWindow.MoveAndResize(CenteredRect(window.Width, height));
        }
        else
        {
            PointInt32 pos = AppWindow.Position;
            int maxY = _workArea.Y + _workArea.Height - height;
            int y = Math.Clamp(pos.Y, _workArea.Y, Math.Max(_workArea.Y, maxY));
            AppWindow.MoveAndResize(new RectInt32(pos.X, y, window.Width, height));
        }
    }

    private async Task FinalizeShowAsync(int generation)
    {
        if (generation != _showGeneration || _finishing || generation == _finalizedGeneration)
        {
            return;
        }

        _finalizedGeneration = generation;

        try
        {
            FitHeightToContent(center: true);

            if (_mode == WindowMode.Choice)
            {
                Root.UpdateLayout();
                if (Options.SelectedItem is not null)
                {
                    Options.ScrollIntoView(Options.SelectedItem);
                }
            }

            try
            {
                await ElementCompositionPreview.GetElementVisual(Root).Compositor.RequestCommitAsync();
            }
            catch (Exception ex) when (ex is COMException or ObjectDisposedException or InvalidOperationException)
            {
                // Fall through and reveal the window even if the compositor commit notification is unavailable.
            }
        }
        finally
        {
            if (generation == _showGeneration && !_finishing)
            {
                SetCloak(false);
                WindowFocus.Force(_handle);
                FocusActiveControl();
            }
        }
    }

    private void FocusActiveControl()
    {
        if (_mode == WindowMode.Prompt)
        {
            Answer.Focus(FocusState.Programmatic);
        }
        else if (_mode == WindowMode.Choice)
        {
            if (Options.ContainerFromIndex(Math.Max(Options.SelectedIndex, 0)) is ListViewItem first)
            {
                first.Focus(FocusState.Programmatic);
            }
            else
            {
                Options.Focus(FocusState.Programmatic);
            }
        }
    }

    private RectInt32 CenteredRect(int width, int height)
        => new(
            _workArea.X + ((_workArea.Width - width) / 2),
            _workArea.Y + ((_workArea.Height - height) / 3),
            width,
            height);

    private void SetCloak(bool cloaked)
    {
        int value = cloaked ? 1 : 0;
        _ = Native.DwmSetWindowAttribute(_handle, Native.DWMWA_CLOAK, ref value, sizeof(int));
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowRealClose)
        {
            return;
        }

        args.Cancel = true;
        Finish(accepted: false, explicitResult: null);
    }

    private void Root_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_finishing)
        {
            _ = FinalizeShowAsync(_showGeneration);
        }
    }

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            // Primary is the default. A focused button or list row handles Enter itself, so this covers everywhere else.
            case VirtualKey.Enter:
                e.Handled = true;
                TryAccept();
                break;

            case VirtualKey.Escape:
                e.Handled = true;
                Finish(accepted: false, explicitResult: null);
                break;
        }
    }

    private void Primary_Click(object sender, RoutedEventArgs e) => TryAccept();

    private void Cancel_Click(object sender, RoutedEventArgs e) => Finish(accepted: false, explicitResult: null);

    private void Options_ItemClick(object sender, ItemClickEventArgs e)
        => Finish(accepted: true, explicitResult: (e.ClickedItem as ClipboardChoiceOption)?.Text);

    private void Options_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.Item is ClipboardChoiceOption option)
        {
            AutomationProperties.SetName(args.ItemContainer, option.Spoken);
        }
    }

    private void Answer_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_mode != WindowMode.Prompt || _finishing)
        {
            return;
        }

        bool valid = PromptText.HasRequiredAnswer(_request, Answer.Text);
        PrimaryButton.IsEnabled = valid;
        if (valid && AnswerError.Visibility != Visibility.Collapsed)
        {
            AnswerError.Visibility = Visibility.Collapsed;
            FitHeightToContent(center: false);
        }
    }

    private void TryAccept()
    {
        if (_mode == WindowMode.Prompt)
        {
            if (!PromptText.HasRequiredAnswer(_request, Answer.Text))
            {
                bool wasCollapsed = AnswerError.Visibility != Visibility.Visible;
                AnswerError.Visibility = Visibility.Visible;
                if (wasCollapsed)
                {
                    FitHeightToContent(center: false);
                }

                AutomationPeer? peer = FrameworkElementAutomationPeer.FromElement(AnswerError)
                    ?? FrameworkElementAutomationPeer.CreatePeerForElement(AnswerError);
                peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                Answer.Focus(FocusState.Programmatic);
                return;
            }

            Finish(accepted: true, explicitResult: null);
        }
        else if (_mode == WindowMode.Choice)
        {
            Finish(accepted: true, explicitResult: SelectedOption);
        }
    }

    private void Finish(bool accepted, string? explicitResult)
    {
        if (_finishing)
        {
            return;
        }

        _finishing = true;
        WindowMode mode = _mode;
        string? result = null;
        if (accepted)
        {
            result = mode == WindowMode.Prompt
                ? explicitResult ?? Answer.Text ?? string.Empty
                : explicitResult ?? SelectedOption;
            if (mode == WindowMode.Choice && result is null)
            {
                accepted = false;
            }
        }

        Action? onAccepted = _accepted;
        Action<string?>? onDone = _done;
        _accepted = null;
        _done = null;
        _mode = WindowMode.None;
        _showGeneration++;

        if (accepted)
        {
            onAccepted?.Invoke();
        }

        // Hide first (dropping IsAlwaysOnTop so hybrid-GPU laptops can sleep, PowerToys #34849),
        // then scrub sensitive controls after the window is off screen.
        try
        {
            _presenter.IsAlwaysOnTop = false;
            AppWindow.Hide();
            SetCloak(false);
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException)
        {
            // Already gone during shutdown.
        }

        try
        {
            PromptPanel.Visibility = Visibility.Collapsed;
            ChoicePanel.Visibility = Visibility.Collapsed;
            Answer.Text = string.Empty;
            Answer.ClearUndoRedoHistory();
            AnswerError.Visibility = Visibility.Collapsed;
            Options.ItemsSource = null;
            Options.SelectedIndex = -1;
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException)
        {
            // Already gone during shutdown.
        }

        onDone?.Invoke(result);
    }

    private enum WindowMode
    {
        None,
        Prompt,
        Choice,
    }
}
