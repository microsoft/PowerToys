// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Ext.Shell.Properties;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Foundation;

namespace Microsoft.CmdPal.Ext.Shell.Helpers;

internal sealed partial class RunSettingsPage : Page, IContentPage, ICommandSettings
{
    private readonly Settings _settings;
    private readonly Lock _gate = new();
    private bool _ready;
    private bool _readWhileLoading;

    private event TypedEventHandler<object, IItemsChangedEventArgs>? Changed;

    public event TypedEventHandler<object, IItemsChangedEventArgs>? ItemsChanged
    {
        add
        {
            bool refresh;
            lock (_gate)
            {
                Changed += value;

                // CmdPal fetches the content before subscribing. Discovery can finish in between.
                refresh = _readWhileLoading && _ready;
                _readWhileLoading = false;
            }

            if (refresh)
            {
                NotifyChanged(value);
            }
        }

        remove => Changed -= value;
    }

    public IContentPage SettingsPage => this;

    public IContextItem[] Commands => [];

    public IDetails? Details => null;

    internal RunSettingsPage(Settings settings)
    {
        Name = Resources.settings_page_name;
        Icon = new IconInfo("\uE713");
        IsLoading = true;
        _settings = settings;
        settings.SettingsChanged += (sender, args) => NotifyChanged(Changed);
    }

    public IContent[] GetContent()
    {
        lock (_gate)
        {
            if (!_ready)
            {
                _readWhileLoading = true;
                return [new MarkdownContent(Resources.finding_terminal_hosts)];
            }
        }

        return _settings.ToContent();
    }

    internal void CompleteDiscovery()
    {
        TypedEventHandler<object, IItemsChangedEventArgs>? handlers;
        lock (_gate)
        {
            _ready = true;
            handlers = Changed;
        }

        IsLoading = false;
        NotifyChanged(handlers);
    }

    private void NotifyChanged(TypedEventHandler<object, IItemsChangedEventArgs>? handlers)
    {
        EventHelpers.Raise(handlers, this, new ItemsChangedEventArgs(), handler => Changed -= handler);
    }
}
