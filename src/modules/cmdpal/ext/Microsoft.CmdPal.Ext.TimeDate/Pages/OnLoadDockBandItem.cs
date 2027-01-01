// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.Ext.TimeDate.Pages;

#pragma warning disable SA1402 // The page is an implementation detail of the band item.

/// <summary>Runs clock updates while at least one dock displays the band.</summary>
internal sealed partial class OnLoadDockBandItem : CommandItem
{
    private readonly string _bandTitle;
    private readonly OnLoadDockBandPage _page;

    public override string Title => _bandTitle;

    public override ICommand? Command => _page;

    internal OnLoadDockBandItem(IListItem[] items, string id, string bandTitle, Action onLoaded, Action onUnloaded)
    {
        _bandTitle = bandTitle;
        _page = new OnLoadDockBandPage(items, id, bandTitle, onLoaded, onUnloaded);
    }
}

internal sealed partial class OnLoadDockBandPage : ListPage, IPresentationLifecycle
{
    private readonly IListItem[] _items;
    private readonly PresentationTracker _presentations;

    internal OnLoadDockBandPage(IListItem[] items, string id, string name, Action onLoaded, Action onUnloaded)
    {
        _items = items;
        _presentations = new(onLoaded, onUnloaded);
        Id = id;
        Name = name;
    }

    public override IListItem[] GetItems() => _items;

    public void OnPresentationStarted(Guid presentationId, IPresentationContext? context)
    {
        _presentations.Start(presentationId);
    }

    public void OnPresentationEnded(Guid presentationId)
    {
        _presentations.End(presentationId);
    }
}

#pragma warning restore SA1402 // File may only contain a single type
