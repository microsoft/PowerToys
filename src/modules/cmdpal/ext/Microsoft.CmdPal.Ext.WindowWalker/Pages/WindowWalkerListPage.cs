// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.CmdPal.Common;
using Microsoft.CmdPal.Ext.WindowWalker.Components;
using Microsoft.CmdPal.Ext.WindowWalker.Helpers;
using Microsoft.CmdPal.Ext.WindowWalker.Messages;
using Microsoft.CmdPal.Ext.WindowWalker.Properties;
using Microsoft.CommandPalette.Extensions;

namespace Microsoft.CmdPal.Ext.WindowWalker.Pages;

internal sealed partial class WindowWalkerListPage : DynamicListPage, IPresentationLifecycle, IDisposable, IRecipient<RefreshWindowsMessage>
{
    private static readonly TimeSpan IconLoadDelay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan WarmRefreshDelay = TimeSpan.FromMilliseconds(250);

    private readonly ISettingsInterface _settings;
    private readonly Func<CancellationToken, WindowEntry[]> _enumerate;
    private readonly HashSet<Guid> _presentations = [];
    private readonly Lock _iconLoadLock = new();
    private readonly Lock _refreshLock = new();
    private readonly WindowWalkerListItem _explorerInfoItem = ResultHelper.GetExplorerInfoResult();
    private Dictionary<WindowKey, WindowWalkerListItem> _itemCache = [];
    private WindowEntry[]? _windowEntries;
    private CancellationTokenSource? _iconLoadCancellationTokenSource;
    private CancellationTokenSource? _refreshCancellationTokenSource;
    private bool _refreshPending;
    private volatile bool _disposed;

    public WindowWalkerListPage()
        : this(SettingsManager.Instance)
    {
    }

    internal WindowWalkerListPage(ISettingsInterface settings, Func<CancellationToken, WindowEntry[]>? enumerate = null)
    {
        _settings = settings;
        _enumerate = enumerate ?? EnumerateWindows;
        Icon = Icons.WindowWalkerIcon;
        Name = Resources.windowwalker_name;
        Id = BuiltInCommandIds.WindowWalker;
        PlaceholderText = Resources.windowwalker_PlaceholderText;

        EmptyContent = new CommandItem(new NoOpCommand())
        {
            Icon = Icon,
            Title = Resources.window_walker_top_level_command_title,
            Subtitle = Resources.windowwalker_NoResultsMessage,
        };

        WeakReferenceMessenger.Default.Register<RefreshWindowsMessage>(this);
    }

    public override void UpdateSearchText(string oldSearch, string newSearch)
    {
        RaiseItemsChanged(0);
    }

    public override IListItem[] GetItems()
    {
        var results = Filter(Volatile.Read(ref _windowEntries) ?? [], SearchText);
        lock (_refreshLock)
        {
            if (_presentations.Count > 0)
            {
                QueueIconLoads(results);
            }
        }

        return results;
    }

    public void OnPresentationStarted(Guid presentationId, IPresentationContext? context)
    {
        lock (_refreshLock)
        {
            if (!_disposed && _presentations.Add(presentationId))
            {
                RequestRefresh();
            }
        }
    }

    public void OnPresentationEnded(Guid presentationId)
    {
        lock (_refreshLock)
        {
            if (_presentations.Remove(presentationId) && _presentations.Count == 0)
            {
                _refreshPending = false;
                _refreshCancellationTokenSource?.Cancel();
                lock (_iconLoadLock)
                {
                    _iconLoadCancellationTokenSource?.Cancel();
                }
            }
        }
    }

    public void Receive(RefreshWindowsMessage message)
    {
        if (_disposed)
        {
            return;
        }

        if (!message.Delay)
        {
            RequestRefresh(immediate: true);
        }
        else
        {
            _ = Task.Run(
                async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                    if (!_disposed)
                    {
                        RequestRefresh(immediate: true);
                    }
                },
                CancellationToken.None);
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    private WindowWalkerListItem[] Filter(WindowEntry[] entries, string query)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query))
        {
            if (!_settings.InMruOrder)
            {
                entries = (WindowEntry[])entries.Clone();
                Array.Sort(
                    entries,
                    static (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Item.Title, right.Item.Title));
            }

            return AddExplorerInfoIfNeeded(entries);
        }

        var scored = ListHelpers.FilterListWithScores(entries, query, ScoreFunction);
        var filteredEntries = new List<WindowEntry>(entries.Length);
        foreach (var result in scored)
        {
            filteredEntries.Add(result.Item);
        }

        return AddExplorerInfoIfNeeded(filteredEntries);
    }

    private void RequestRefresh(bool immediate = false)
    {
        lock (_refreshLock)
        {
            if (_disposed || _presentations.Count == 0)
            {
                return;
            }

            // A new visit can arrive after enumeration captured the previous set of windows.
            if (_refreshCancellationTokenSource is not null)
            {
                _refreshPending = true;
                return;
            }

            var source = new CancellationTokenSource();
            _refreshCancellationTokenSource = source;
            _ = Task.Run(() => RefreshAsync(source, immediate), CancellationToken.None);
        }
    }

    private async Task RefreshAsync(CancellationTokenSource source, bool immediate)
    {
        using (source)
        {
            var token = source.Token;
            try
            {
                var firstScan = Volatile.Read(ref _windowEntries) is null;
                if (!immediate && !firstScan)
                {
                    await Task.Delay(WarmRefreshDelay, token).ConfigureAwait(false);
                }

                WindowEntry[] entries;
                for (var attempt = 0; ; attempt++)
                {
                    lock (_refreshLock)
                    {
                        token.ThrowIfCancellationRequested();

                        // Requests during the delay are covered by this scan.
                        _refreshPending = false;
                        if (_presentations.Count == 0 || _disposed)
                        {
                            return;
                        }
                    }

                    IsLoading = firstScan;
                    try
                    {
                        entries = _enumerate(token);
                        break;
                    }
                    catch (Exception ex) when (firstScan && attempt == 0 && ex is not OperationCanceledException)
                    {
                        // A process can exit during enumeration. Typing won't trigger another scan.
                        await Task.Delay(WarmRefreshDelay, token).ConfigureAwait(false);
                    }
                }

                token.ThrowIfCancellationRequested();
                lock (_refreshLock)
                {
                    if (token.IsCancellationRequested || _refreshPending || _disposed || _presentations.Count == 0)
                    {
                        return;
                    }

                    Volatile.Write(ref _windowEntries, entries);
                }

                IsLoading = false;
                RaiseItemsChanged(entries.Length);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                ExtensionHost.LogMessage(new LogMessage { Message = $"Failed to refresh the Window Walker list: {ex.Message}" });
            }
            finally
            {
                IsLoading = false;
                lock (_refreshLock)
                {
                    _refreshCancellationTokenSource = null;
                    if (_refreshPending)
                    {
                        RequestRefresh(immediate: true);
                    }
                }
            }
        }
    }

    private WindowEntry[] EnumerateWindows(CancellationToken cancellationToken)
    {
        var windows = OpenWindows.Instance.GetWindows(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        var nextCache = new Dictionary<WindowKey, WindowWalkerListItem>(windows.Count);
        var entries = new WindowEntry[windows.Count];
        for (var i = 0; i < windows.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var window = windows[i];
            var key = new WindowKey(window.Hwnd, WindowProcess.GetProcessIDFromWindowHandle(window.Hwnd));
            if (!_itemCache.TryGetValue(key, out var item))
            {
                item = ResultHelper.CreateResult(window);
            }
            else
            {
                ResultHelper.UpdateResult(item, window, cancellationToken);
            }

            nextCache.Add(key, item);
            entries[i] = new WindowEntry(
                item,
                string.Equals(window.Process.Name, "explorer.exe", StringComparison.OrdinalIgnoreCase) && window.Process.IsShellProcess);
        }

        cancellationToken.ThrowIfCancellationRequested();
        _itemCache = nextCache;

        return entries;
    }

    private void QueueIconLoads(IReadOnlyList<WindowWalkerListItem> items)
    {
        var needsIconLoad = false;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].NeedsIconLoad)
            {
                needsIconLoad = true;
                break;
            }
        }

        CancellationTokenSource? cancellationTokenSource = null;
        lock (_iconLoadLock)
        {
            if (_disposed)
            {
                return;
            }

            _iconLoadCancellationTokenSource?.Cancel();
            if (needsIconLoad)
            {
                cancellationTokenSource = new CancellationTokenSource();
            }

            _iconLoadCancellationTokenSource = cancellationTokenSource;
        }

        if (cancellationTokenSource is null)
        {
            return;
        }

        _ = Task.Run(
            async () =>
            {
                var cancellationToken = cancellationTokenSource.Token;
                try
                {
                    // Avoid starting icon extraction for an intermediate query while the user is still typing.
                    await Task.Delay(IconLoadDelay, cancellationToken).ConfigureAwait(false);

                    // Keep this sequential. Each window message can block until its timeout, and issuing many
                    // requests concurrently makes the page compete with the applications it is enumerating.
                    for (var i = 0; i < items.Count; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var item = items[i];
                        if (item.NeedsIconLoad)
                        {
                            item.LoadIcon();
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    lock (_iconLoadLock)
                    {
                        if (ReferenceEquals(_iconLoadCancellationTokenSource, cancellationTokenSource))
                        {
                            _iconLoadCancellationTokenSource = null;
                        }
                    }

                    cancellationTokenSource.Dispose();
                }
            },
            CancellationToken.None);
    }

    private WindowWalkerListItem[] AddExplorerInfoIfNeeded(IReadOnlyList<WindowEntry> entries)
    {
        var addExplorerInfo = false;
        if (!_settings.HideExplorerSettingInfo)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i].IsShellExplorer)
                {
                    addExplorerInfo = true;
                    break;
                }
            }
        }

        var results = new WindowWalkerListItem[entries.Count + (addExplorerInfo ? 1 : 0)];
        var offset = 0;

        if (addExplorerInfo)
        {
            results[0] = _explorerInfoItem;
            offset = 1;
        }

        for (var i = 0; i < entries.Count; i++)
        {
            results[i + offset] = entries[i].Item;
        }

        return results;
    }

    private static int ScoreFunction(string query, WindowEntry entry)
    {
        return WindowSearchScorer.Score(query, entry.Item.Title, entry.Item.Window?.Process.Name);
    }

    private void Dispose(bool disposing)
    {
        if (!disposing)
        {
            return;
        }

        lock (_refreshLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _presentations.Clear();
            _refreshCancellationTokenSource?.Cancel();
        }

        WeakReferenceMessenger.Default.UnregisterAll(this);
        lock (_iconLoadLock)
        {
            _iconLoadCancellationTokenSource?.Cancel();
        }
    }

    private readonly record struct WindowKey(IntPtr Hwnd, uint ProcessId);

    internal sealed record WindowEntry(WindowWalkerListItem Item, bool IsShellExplorer);
}
