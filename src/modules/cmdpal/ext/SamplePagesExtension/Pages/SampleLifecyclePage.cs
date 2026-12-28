// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Threading;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

#nullable enable

namespace SamplePagesExtension.Pages;

internal sealed partial class SampleLifecyclePage : ListPage, IPresentationLifecycle
{
    private readonly ConcurrentDictionary<Guid, byte> _activePresentations = new();
    private int _visits;

    public SampleLifecyclePage()
    {
        Name = "Presentation lifecycle";
    }

    public override IListItem[] GetItems()
    {
        var visits = Volatile.Read(ref _visits);
        return [
            new ListItem(new NoOpCommand())
            {
                Title = visits == 0 ? "Waiting for a presentation notification" : $"Visits: {visits}",
                Subtitle = "Older hosts can display this page without sending notifications.",
            },
        ];
    }

    public void OnPresentationStarted(Guid presentationId, IPresentationContext? context)
    {
        // A retry carries the same ID as the original visit.
        if (_activePresentations.TryAdd(presentationId, 0))
        {
            Interlocked.Increment(ref _visits);
            RaiseItemsChanged();
        }
    }

    public void OnPresentationEnded(Guid presentationId)
    {
        _activePresentations.TryRemove(presentationId, out _);
    }
}
