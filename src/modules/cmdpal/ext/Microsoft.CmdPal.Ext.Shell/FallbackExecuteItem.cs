// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Run;
using Microsoft.CmdPal.Ext.Shell.Helpers;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.Ext.Shell;

internal sealed partial class FallbackExecuteItem : FallbackCommandItem, IDisposable
{
    private const string _id = "com.microsoft.cmdpal.builtin.shell.fallback";

    private readonly IRunHistoryService _historyService;
    private readonly ITelemetryService _telemetryService;
    private readonly Action<string> _addToHistory;
    private readonly Lock _updateLock = new();
    private CancellationTokenSource? _cancellationTokenSource;
    private bool _disposed;
    private RunCommandLineItem? _currentExeItem;
    private RunSettings _settings;

    public FallbackExecuteItem(IRunHistoryService historyService, ITelemetryService telemetryService, Action<string> addToHistory)
        : base(
            new NoOpCommand() { Id = _id },
            ResourceLoaderInstance.GetString("shell_command_display_title"),
            _id)
    {
        Title = string.Empty;
        Subtitle = ResourceLoaderInstance.GetString("generic_run_command");
        Icon = Icons.RunV2Icon;
        _historyService = historyService;
        _telemetryService = telemetryService;
        _addToHistory = addToHistory;
    }

    public override IContextItem[] MoreCommands => _currentExeItem?.MoreCommands ?? [];

    internal void UpdateSettings(RunSettings settings)
    {
        lock (_updateLock)
        {
            _settings = settings;
            if (_currentExeItem is not null)
            {
                _currentExeItem.UpdateSettings(settings);
                Command = _currentExeItem.Command;
                OnPropertyChanged(nameof(MoreCommands));
            }
        }
    }

    public override void UpdateQuery(string query)
    {
        using var cancellation = new CancellationTokenSource();
        lock (_updateLock)
        {
            if (_disposed)
            {
                return;
            }

            _cancellationTokenSource?.Cancel();
            _cancellationTokenSource = cancellation;
        }

        try
        {
            var searchText = RunHistory.ExpandCommandLine(query);
            var empty = string.IsNullOrWhiteSpace(searchText);
            var resolved = empty
                ? default
                : RunDialogHelpers.ResolveCommandLineAsync(searchText, _historyService, cancellationToken: cancellation.Token).GetAwaiter().GetResult();

            // Queries can overlap. Only the current query may replace the item and its actions.
            lock (_updateLock)
            {
                if (cancellation.IsCancellationRequested)
                {
                    return;
                }

                if (empty)
                {
                    SetCurrentItem(null);
                    return;
                }

                SetCurrentItem(new RunCommandLineItem(
                    query.Trim(),
                    resolved.Parsed,
                    _settings,
                    _historyService,
                    _telemetryService,
                    RunCommandSource.Fallback,
                    resolved.IsDirectory,
                    _addToHistory));
            }
        }
        finally
        {
            lock (_updateLock)
            {
                if (_cancellationTokenSource == cancellation)
                {
                    _cancellationTokenSource = null;
                }
            }
        }
    }

    private void SetCurrentItem(RunCommandLineItem? item)
    {
        if (_currentExeItem is not null)
        {
            _currentExeItem.PropChanged -= OnExeItemPropChanged;
        }

        _currentExeItem = item;
        if (item is not null)
        {
            item.PropChanged += OnExeItemPropChanged;
        }

        Title = item?.Title ?? string.Empty;
        Subtitle = item?.TextToSuggest ?? string.Empty;
        Command = item?.Command;
        Icon = item?.Icon ?? Icons.RunV2Icon;
        OnPropertyChanged(nameof(MoreCommands));
    }

    private void OnExeItemPropChanged(object sender, IPropChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Icon))
        {
            lock (_updateLock)
            {
                if (_currentExeItem is not null && ReferenceEquals(sender, _currentExeItem))
                {
                    Icon = _currentExeItem.Icon ?? Icons.RunV2Icon;
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_updateLock)
        {
            _disposed = true;
            _cancellationTokenSource?.Cancel();
            if (_currentExeItem is not null)
            {
                _currentExeItem.PropChanged -= OnExeItemPropChanged;
            }
        }
    }

    internal static bool SuppressFileFallbackIf(string query)
    {
        var searchText = RunHistory.ExpandCommandLine(query);

        if (string.IsNullOrEmpty(searchText) || string.IsNullOrWhiteSpace(searchText))
        {
            return false;
        }

        ShellHelpers.ParseExecutableAndArgs(searchText, out var exe, out var args);
        var exeExists = ShellListPageHelpers.FileExistInPath(exe, out var fullExePath);
        var pathIsDir = Directory.Exists(exe);

        return exeExists || pathIsDir;
    }
}
