// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Reusable window opened when a clipboard variable offers multiple matches or copies to pick from.
/// Hidden between expansions rather than destroyed, preventing WinUI 3 per-window title bar leaks.
/// </summary>
public sealed partial class ClipboardChoiceWindow : Window
{
    private const double WidthDip = 420;

    // A heading and a few rows, title bar included; refit once laid out.
    private const double EstimatedHeightDip = 300;

    private readonly PromptWindowChrome _chrome;
    private readonly Action _onDestroyed;

    private Action? _accepted;
    private Action<string?>? _done;
    private long _sessionGeneration;
    private bool _loaded;
    private bool _active;

    /// <param name="onDestroyed">Invoked if the window is externally destroyed so <see cref="PromptHost"/> clears its cache.</param>
    internal ClipboardChoiceWindow(Action onDestroyed)
    {
        _onDestroyed = onDestroyed;
        InitializeComponent();
        _chrome = new PromptWindowChrome(this, IntPtr.Zero, TitleBar, TitleBarIcon, TitleText);

        InsertButton.Content = ClipboardChoiceText.InsertText;
        CancelButton.Content = PromptText.CancelText;

        // A row going back to be reused shows no match, and may have none.
        Options.ContainerContentChanging += (_, args) =>
        {
            if (!args.InRecycleQueue && args.Item is ClipboardChoiceOption option)
            {
                AutomationProperties.SetName(args.ItemContainer, option.Spoken);
            }
        };

        // The close button and Alt+F4 cancel and hide, as Esc does.
        _chrome.OnClose(closing: () => Finish(null), closed: OnClosed);
    }

    private string? Selected => (Options.SelectedItem as ClipboardChoiceOption)?.Text;

    /// <summary>Configures and shows this reusable choice window for <paramref name="heading"/> and <paramref name="options"/>.</summary>
    /// <returns>A generation-checked cancel delegate that cancels only this session.</returns>
    internal Action ShowFor(string heading, IReadOnlyList<string> options, IntPtr target, Action? accepted, Action<string?> done)
    {
        long generation = ++_sessionGeneration;
        _accepted = accepted;
        _done = done;
        _active = true;

        Root.Visibility = Visibility.Visible;
        Heading.Text = heading;
        AutomationProperties.SetName(Options, heading);
        Options.ItemsSource = options.Select((option, index) => new ClipboardChoiceOption(option, index + 1)).ToList();
        Options.SelectedIndex = options.Count > 0 ? 0 : -1;
        InsertButton.IsEnabled = Selected is not null;

        // Wider with larger text, so as much of each match shows at 200% text as at 100%; up to its screen's width.
        _chrome.SetTarget(target);
        _chrome.Place(PromptWindowSize.ForTextScale(WidthDip, SystemTextScale.Current()), EstimatedHeightDip);
        _chrome.Open();

        if (_loaded)
        {
            Root.UpdateLayout();
            _chrome.FitToContent(Root);
            FocusSelection();
        }

        return () => Cancel(generation);
    }

    /// <summary>Closes the window permanently during host shutdown.</summary>
    internal void CloseForShutdown() => _chrome.CloseForShutdown();

    private void Cancel(long generation)
    {
        if (_active && _sessionGeneration == generation)
        {
            Finish(null);
        }
    }

    private void Root_Loaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        Root.UpdateLayout();
        _chrome.FitToContent(Root);
        FocusSelection();
    }

    private void FocusSelection()
    {
        // On the first match, so the arrow keys move from it and Enter inserts it.
        if (Options.ContainerFromIndex(Math.Max(Options.SelectedIndex, 0)) is ListViewItem first)
        {
            _ = first.Focus(FocusState.Programmatic);
        }
        else
        {
            _ = Options.Focus(FocusState.Programmatic);
        }
    }

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            // Insert is the default. Ignore Enter when nothing is selected instead of cancelling.
            case VirtualKey.Enter:
                e.Handled = true;
                if (Selected is { } chosen)
                {
                    Finish(chosen);
                }

                break;

            case VirtualKey.Escape:
                e.Handled = true;
                Finish(null);
                break;
        }
    }

    private void Options_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => InsertButton.IsEnabled = _active && Selected is not null;

    private void Options_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ClipboardChoiceOption option)
        {
            Finish(option.Text);
        }
    }

    private void Insert_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } chosen)
        {
            Finish(chosen);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Finish(null);

    private void Finish(string? chosen)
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

        if (chosen is not null)
        {
            onAccepted?.Invoke();
        }

        Options.ItemsSource = null;
        InsertButton.IsEnabled = false;
        Root.Visibility = Visibility.Collapsed;

        _chrome.Hide();
        onDone?.Invoke(chosen);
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
            Options.ItemsSource = null;
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException)
        {
        }

        onDone?.Invoke(null);
    }
}
