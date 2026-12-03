// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Reusable window opened for {{prompt:Label}} snippets: the question over a box, then OK and Cancel.
/// Hidden between expansions rather than destroyed, preventing WinUI 3 per-window title bar leaks.
/// </summary>
public sealed partial class PromptWindow : Window
{
    private const double WidthDip = 420;

    // What a one-line question lays out at, title bar included, so the window opens at its size.
    // Refit once laid out, for a question that wraps, validation errors, or larger text.
    private const double EstimatedHeightDip = 209.6;

    private readonly PromptWindowChrome _chrome;
    private readonly Action _onDestroyed;

    private PromptRequest _request = new(string.Empty, Required: false);
    private Action? _accepted;
    private Action<string?>? _done;
    private long _sessionGeneration;
    private bool _loaded;
    private bool _active;

    /// <param name="onDestroyed">Invoked if the window is externally destroyed so <see cref="PromptHost"/> clears its cache.</param>
    internal PromptWindow(Action onDestroyed)
    {
        _onDestroyed = onDestroyed;
        InitializeComponent();
        _chrome = new PromptWindowChrome(this, IntPtr.Zero, TitleBar, TitleBarIcon, TitleText);

        AnswerError.Text = PromptText.RequiredError;
        OkButton.Content = PromptText.OkText;
        CancelButton.Content = PromptText.CancelText;

        // The close button and Alt+F4 cancel and hide, as Esc does.
        _chrome.OnClose(closing: () => Finish(accepted: false), closed: OnClosed);
    }

    /// <summary>Configures and shows this reusable prompt window for <paramref name="request"/>.</summary>
    /// <returns>A generation-checked cancel delegate that cancels only this session.</returns>
    internal Action ShowFor(PromptRequest request, IntPtr target, Action? accepted, Action<string?> done)
    {
        long generation = ++_sessionGeneration;
        _request = request;
        _accepted = accepted;
        _done = done;
        _active = true;

        Root.Visibility = Visibility.Visible;
        Answer.IsEnabled = true;
        Answer.Text = string.Empty;
        Answer.Header = PromptText.Label(request.Label);
        AnswerError.Visibility = Visibility.Collapsed;
        OkButton.IsEnabled = !request.Required;

        _chrome.SetTarget(target);
        _chrome.Place(WidthDip, EstimatedHeightDip);
        _chrome.Open();

        if (_loaded)
        {
            Root.UpdateLayout();
            _chrome.FitToContent(Root);
            _ = Answer.Focus(FocusState.Programmatic);
        }

        return () => Cancel(generation);
    }

    /// <summary>Closes the window permanently during host shutdown.</summary>
    internal void CloseForShutdown() => _chrome.CloseForShutdown();

    private void Cancel(long generation)
    {
        if (_active && _sessionGeneration == generation)
        {
            Finish(accepted: false);
        }
    }

    private void Root_Loaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        Root.UpdateLayout();
        _chrome.FitToContent(Root);
        _ = Answer.Focus(FocusState.Programmatic);
    }

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            // OK is the default. A focused button handles Enter itself, so this is everywhere else.
            case VirtualKey.Enter:
                e.Handled = true;
                TryFinish();
                break;

            case VirtualKey.Escape:
                e.Handled = true;
                Finish(accepted: false);
                break;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => TryFinish();

    private void Cancel_Click(object sender, RoutedEventArgs e) => Finish(accepted: false);

    private void Answer_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_active)
        {
            return;
        }

        bool valid = PromptText.HasRequiredAnswer(_request, Answer.Text);
        OkButton.IsEnabled = valid;
        if (valid && AnswerError.Visibility != Visibility.Collapsed)
        {
            AnswerError.Visibility = Visibility.Collapsed;
            Root.UpdateLayout();
            _chrome.FitToContent(Root);
        }
    }

    private void TryFinish()
    {
        if (!_active)
        {
            return;
        }

        if (!PromptText.HasRequiredAnswer(_request, Answer.Text))
        {
            if (AnswerError.Visibility != Visibility.Visible)
            {
                AnswerError.Visibility = Visibility.Visible;
                Root.UpdateLayout();
                _chrome.FitToContent(Root);
            }

            _ = Answer.Focus(FocusState.Programmatic);
            return;
        }

        Finish(accepted: true);
    }

    private void Finish(bool accepted)
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        Action? onAccepted = _accepted;
        Action<string?>? onDone = _done;
        _accepted = null;
        _done = null;

        if (accepted)
        {
            onAccepted?.Invoke();
        }

        string typed = PromptText.Take(() => Answer.Text, () => Answer.Text = string.Empty);
        string? result = PromptText.Result(accepted, typed);

        // Collapse error, disable TextBox (so its hidden caret never wakes the compositor), and collapse Root before hiding.
        AnswerError.Visibility = Visibility.Collapsed;
        Answer.IsEnabled = false;
        Root.Visibility = Visibility.Collapsed;

        _chrome.Hide();
        onDone?.Invoke(result);
    }

    private void OnClosed()
    {
        _onDestroyed();
        if (!_active)
        {
            return;
        }

        _active = false;
        _accepted = null;
        Action<string?>? onDone = _done;
        _done = null;
        try
        {
            Answer.Text = string.Empty;
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException)
        {
        }

        onDone?.Invoke(null);
    }
}
