// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using ManagedCommon;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Dock;

public sealed partial class EditDock2GoDialogContent : UserControl
{
    private readonly ObservableCollection<Dock2GoBandEditorRow> _rows = [];
    private readonly HashSet<Dock2GoBandEditorRow> _unresolved = [];
    private readonly Dictionary<Dock2GoBandEditorRow, bool> _retryAfterLookup = [];

    private bool CanShowSubtitles { get; init; } = true;

    public EditDock2GoDialogContent()
    {
        InitializeComponent();
        var addBand = RS_.GetString("Settings_GeneralPage_Dock2GoChooseBands/Content");
        AutomationProperties.SetName(AddBandButton, addBand);
        ToolTipService.SetToolTip(AddBandButton, addBand);
        AutomationProperties.SetName(BandList, RS_.GetString("Dock_Bands_Header/Text"));
        BandList.ItemsSource = _rows;
    }

    internal static async Task ShowAsync(
        XamlRoot? xamlRoot,
        ISettingsService settingsService,
        TopLevelCommandManager commands)
    {
        if (xamlRoot is null)
        {
            return;
        }

        var settings = settingsService.Settings;
        var original = settings.GetActiveDock2GoPins();
        var content = new EditDock2GoDialogContent
        {
            Width = Math.Clamp(xamlRoot.Size.Width - 56, 280, 500),
            CanShowSubtitles = settings.Dock2GoSize != DockSize.Compact,
        };
        content.Populate(original, commands);
        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = RS_.GetString("Settings_GeneralPage_Dock2GoEditBands/Content"),
            Content = content,
            PrimaryButtonText = RS_.GetString("Dock_EditMode_Save/Content"),
            CloseButtonText = RS_.GetString("Dock_EditMode_Discard/Content"),
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.Resources["ContentDialogPadding"] = new Thickness(20, 16, 20, 16);

        using var dialogClosed = new CancellationTokenSource();
        var token = dialogClosed.Token;
        var resolutions = new List<CommandResolution>();
        var dispatcher = content.DispatcherQueue;

        void ProviderCommandsLoaded(object? sender, CommandProviderWrapper provider)
        {
            if (!original.Exists(pin => pin.ProviderId == provider.ProviderId))
            {
                return;
            }

            dispatcher.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                foreach (var row in content._unresolved.ToArray())
                {
                    if (row.Band.ProviderId == provider.ProviderId && content._rows.Contains(row))
                    {
                        _ = content.ResolveRowAsync(row, commands, resolutions, token);
                    }
                }
            });
        }

        commands.ProviderCommandsLoaded += ProviderCommandsLoaded;
        try
        {
            foreach (var row in content._unresolved.ToArray())
            {
                _ = content.ResolveRowAsync(row, commands, resolutions, token);
            }

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                ImmutableList<DockBandSettings> edited = [.. content._rows.Select(row => row.Band)];
                settingsService.UpdateSettings(current => current.WithDock2GoBandEdits(original, edited, settings.UseTrayPinsForDock2Go));
            }
        }
        finally
        {
            commands.ProviderCommandsLoaded -= ProviderCommandsLoaded;
            dialogClosed.Cancel();
            foreach (var resolution in resolutions)
            {
                resolution.Dispose();
            }
        }
    }

    private void Populate(
        ImmutableList<DockBandSettings> pins,
        TopLevelCommandManager commands)
    {
        foreach (var pin in pins.DistinctBy(pin => (pin.ProviderId, pin.CommandId)))
        {
            var canResolve = commands.IsProviderEnabled(pin.ProviderId);
            var band = canResolve
                ? commands.LookupDockBand(pin.ProviderId, pin.CommandId) ?? commands.LookupCommand(pin.ProviderId, pin.CommandId)
                : null;
            var isLoading = canResolve && band is null;
            var row = new Dock2GoBandEditorRow(pin, band, isLoading) { CanShowSubtitles = CanShowSubtitles };
            _rows.Add(row);
            if (isLoading)
            {
                _unresolved.Add(row);
            }
        }

        UpdateRowActions();
        _rows.CollectionChanged += (_, _) => UpdateRowActions();
        AddBandButton.Flyout = AddDockBandFlyout.CreateForDock2Go(commands, () => _rows.Select(row => row.Band), AddBand);
        BandList.SelectedIndex = _rows.Count > 0 ? 0 : -1;
        BandList.Loaded += (_, _) =>
        {
            if (BandList.SelectedItem is { } item)
            {
                BandList.ScrollIntoView(item);
            }
        };
    }

    private async Task ResolveRowAsync(
        Dock2GoBandEditorRow row,
        TopLevelCommandManager commands,
        List<CommandResolution> resolutions,
        CancellationToken dialogClosed)
    {
        if (!_retryAfterLookup.TryAdd(row, false))
        {
            // Coalesce provider notifications while this row is already resolving.
            _retryAfterLookup[row] = true;
            return;
        }

        try
        {
            do
            {
                _retryAfterLookup[row] = false;
                await TryResolveRowAsync(row, commands, resolutions, dialogClosed);
            }
            while (_retryAfterLookup[row] && !dialogClosed.IsCancellationRequested && _unresolved.Contains(row) && _rows.Contains(row));
        }
        finally
        {
            _retryAfterLookup.Remove(row);
        }
    }

    private async Task TryResolveRowAsync(
        Dock2GoBandEditorRow row,
        TopLevelCommandManager commands,
        List<CommandResolution> resolutions,
        CancellationToken dialogClosed)
    {
        var pin = row.Band;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(dialogClosed);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        CommandResolution? resolution = null;
        TopLevelViewModel? source = null;
        try
        {
            if (commands.LookupProvider(pin.ProviderId) is not { IsActive: true } && commands.IsLoading)
            {
                await commands.WaitForCurrentLoadAsync(timeout.Token);
                if (dialogClosed.IsCancellationRequested || !_rows.Contains(row) || !_unresolved.Contains(row))
                {
                    return;
                }
            }

            if (commands.IsProviderEnabled(pin.ProviderId))
            {
                source = commands.LookupDockBand(pin.ProviderId, pin.CommandId);
                if (source is null)
                {
                    resolution = await commands.ResolveCommandAsync(pin.ProviderId, pin.CommandId, timeout.Token);
                    source = resolution?.Command;
                }
            }
        }
        catch (OperationCanceledException) when (dialogClosed.IsCancellationRequested)
        {
            return;
        }
        catch (OperationCanceledException)
        {
            Logger.LogWarning($"Timed out loading Dock 2 Go editor row '{pin.ProviderId}/{pin.CommandId}'.");
        }
        catch (Exception ex)
        {
            Logger.LogError($"Failed to load Dock 2 Go editor row '{pin.ProviderId}/{pin.CommandId}'.", ex);
        }

        if (dialogClosed.IsCancellationRequested || !_rows.Contains(row) || !_unresolved.Contains(row))
        {
            resolution?.Dispose();
            return;
        }

        if (resolution is not null)
        {
            resolutions.Add(resolution);
        }

        if (source is not null)
        {
            _unresolved.Remove(row);
        }

        row.SetSource(source);
    }

    private void AddBand(TopLevelViewModel band)
    {
        var pin = new DockBandSettings { ProviderId = band.CommandProviderId, CommandId = band.Id };
        var row = new Dock2GoBandEditorRow(pin, band) { CanShowSubtitles = CanShowSubtitles };
        _rows.Add(row);
        SelectBand(row);
    }

    private void SelectBand(Dock2GoBandEditorRow row)
    {
        BandList.SelectedItem = row;
        BandList.ScrollIntoView(row);
    }

    private void UpdateRowActions()
    {
        for (var index = 0; index < _rows.Count; index++)
        {
            _rows[index].CanMoveUp = index > 0;
            _rows[index].CanMoveDown = index < _rows.Count - 1;
        }

        ReorderHint.Visibility = _rows.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        BandHeader.Visibility = BandList.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyMessage.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateMoveActions();
    }

    private void BandList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateMoveActions();
    }

    private void UpdateMoveActions()
    {
        MoveActions.Content = BandList.SelectedItem;
        MoveActions.Visibility = _rows.Count > 1 && MoveActions.Content is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BandList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (args.Items.Count > 0 && args.Items[0] is Dock2GoBandEditorRow row && _rows.Contains(row))
        {
            SelectBand(row);
        }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        MoveBand(sender, -1);
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        MoveBand(sender, 1);
    }

    private void MoveBand(object sender, int offset)
    {
        if (sender is Button { Tag: Dock2GoBandEditorRow row })
        {
            var index = _rows.IndexOf(row);
            var target = index + offset;
            if (index >= 0 && target >= 0 && target < _rows.Count)
            {
                _rows.Move(index, target);
                SelectBand(row);
            }
        }
    }

    private void Unpin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Dock2GoBandEditorRow row })
        {
            var index = _rows.IndexOf(row);
            if (index >= 0)
            {
                _rows.RemoveAt(index);
                BandList.SelectedIndex = Math.Min(index, _rows.Count - 1);
                if (BandList.SelectedItem is Dock2GoBandEditorRow next)
                {
                    BandList.ScrollIntoView(next);
                    BandList.Focus(FocusState.Programmatic);
                }
                else
                {
                    AddBandButton.Focus(FocusState.Programmatic);
                }
            }
        }
    }
}
