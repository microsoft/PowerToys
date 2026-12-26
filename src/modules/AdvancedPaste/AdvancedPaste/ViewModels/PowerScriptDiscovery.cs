// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PowerScripts.Client;

namespace AdvancedPaste.ViewModels;

// Owned by the UI thread. Keep at most one discovery in flight and one requested refresh.
internal sealed class PowerScriptDiscovery(
    Func<Task<IReadOnlyList<PowerScriptInfo>>> discover,
    Action<IReadOnlyList<PowerScriptInfo>> publish,
    Action<Exception> reportError)
{
    private Task _refresh = Task.CompletedTask;
    private long _generation;
    private bool _pending;

    public long Invalidate()
    {
        _pending = false;
        return ++_generation;
    }

    public Task RefreshAsync(long generation)
    {
        if (generation != _generation)
        {
            return Task.CompletedTask;
        }

        _pending = true;
        if (_refresh.IsCompleted)
        {
            _refresh = DrainAsync();
        }

        return _refresh;
    }

    private async Task DrainAsync()
    {
        while (_pending)
        {
            _pending = false;
            var generation = _generation;
            IReadOnlyList<PowerScriptInfo> scripts;
            try
            {
                scripts = await discover();
            }
            catch (Exception ex)
            {
                if (generation == _generation)
                {
                    reportError(ex);
                }

                continue;
            }

            if (generation == _generation)
            {
                publish(scripts);
            }
        }
    }
}
