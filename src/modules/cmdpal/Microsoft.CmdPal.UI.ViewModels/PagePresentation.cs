// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using Microsoft.CmdPal.Common;
using Microsoft.CommandPalette.Extensions;

namespace Microsoft.CmdPal.UI.ViewModels;

/// <summary>Serializes callbacks for one view without waiting for the extension on the UI thread.</summary>
internal sealed class PagePresentation
{
    private const int RpcRetry = unchecked((int)0x80010109);
    private const int RpcServerCallRetryLater = unchecked((int)0x8001010A);
    private const int RpcServerTooBusy = unchecked((int)0x800706BB);

    private static readonly int[] RetryDelaysMs = [50, 100];

    private readonly Lock _gate = new();
    private readonly Action<Guid> _start;
    private readonly Action<Guid> _end;
    private readonly ListViewModel? _dynamicView;

    // Each presentation has a unique ID. Guid.Empty means the view is hidden.
    private Guid _requested;
    private Guid _current;
    private Task? _worker;

    public PagePresentation(Action<Guid> start, Action<Guid> end, ListViewModel? dynamicView)
    {
        _start = start;
        _end = end;
        _dynamicView = dynamicView;
    }

    internal static PagePresentation? TryCreate(IPage? page, ListViewModel? view = null)
    {
        try
        {
            if (page is IPresentationLifecycle observer)
            {
                return new(id => observer.OnPresentationStarted(id, null), observer.OnPresentationEnded, page is IDynamicListPage ? view : null);
            }
        }
        catch (Exception ex)
        {
            CoreLogger.LogError("Failed to query optional presentation lifecycle support", ex);
        }

        if (page is IBuiltInPresentationLifecycle lifecycle)
        {
            return new(lifecycle.OnPresentationStarted, lifecycle.OnPresentationEnded, page is IDynamicListPage ? view : null);
        }

        return null;
    }

    internal Task SetPresented(bool presented)
    {
        lock (_gate)
        {
            if (presented == (_requested != Guid.Empty))
            {
                return _worker ?? Task.CompletedTask;
            }

            // Preserve a quick hide/show even if the previous callback is still running.
            _requested = presented ? Guid.NewGuid() : Guid.Empty;
            return _worker ??= Task.Run(NotifyAsync);
        }
    }

    private async Task NotifyAsync()
    {
        while (true)
        {
            Guid next;
            lock (_gate)
            {
                if (_current == _requested)
                {
                    _worker = null;
                    return;
                }

                next = _current == Guid.Empty ? _requested : Guid.Empty;
            }

            if (next != Guid.Empty && _dynamicView is not null)
            {
                try
                {
                    await _dynamicView.RestoreQueryAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    CoreLogger.LogError("Failed to restore the page query", ex);
                }

                lock (_gate)
                {
                    if (next != _requested)
                    {
                        continue;
                    }
                }
            }

            await SendNotificationAsync(next).ConfigureAwait(false);

            // A failed Start may have reached the extension, so still send its matching End.
            _current = next;
        }
    }

    private async Task SendNotificationAsync(Guid next)
    {
        for (var retry = 0; ; retry++)
        {
            try
            {
                if (next != Guid.Empty)
                {
                    _start(next);
                }
                else
                {
                    _end(_current);
                }

                return;
            }
            catch (COMException ex) when (retry < RetryDelaysMs.Length && ex.HResult is RpcRetry or RpcServerCallRetryLater or RpcServerTooBusy)
            {
                await Task.Delay(RetryDelaysMs[retry]).ConfigureAwait(false);

                // Skip superseded starts, but finish ending the old presentation before starting another.
                lock (_gate)
                {
                    if (next != Guid.Empty && next != _requested)
                    {
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                CoreLogger.LogError(next == Guid.Empty ? "Failed to end the page presentation" : "Failed to start the page presentation", ex);
                return;
            }
        }
    }
}
