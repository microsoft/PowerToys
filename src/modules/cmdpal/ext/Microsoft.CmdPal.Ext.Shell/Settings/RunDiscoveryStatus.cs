// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text.Json.Nodes;
using Microsoft.CmdPal.Ext.Shell.Properties;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Foundation;

namespace Microsoft.CmdPal.Ext.Shell.Helpers;

internal enum RunDiscoveryState
{
    Idle,
    Searching,
    Partial,
    TimedOut,
    Failed,
    Complete,
}

// This card has no inputs. Updating it cannot replace the user's settings card or submit their edits.
internal sealed partial class RunDiscoveryStatus : IFormContent
{
    private readonly Action _retry;
    private readonly Lock _gate = new();
    private string _template = string.Empty;
    private string? _lastRead;
    private bool _canRetry;

    internal RunDiscoveryStatus(Action retry)
    {
        _retry = retry;
    }

    private event TypedEventHandler<object, IPropChangedEventArgs>? Changed;

    public event TypedEventHandler<object, IPropChangedEventArgs>? PropChanged
    {
        add
        {
            bool refresh;
            lock (_gate)
            {
                Changed += value;

                // The host reads the template before subscribing. Discovery may finish in between.
                refresh = _lastRead is not null && _lastRead != _template;
            }

            if (refresh)
            {
                EventHelpers.Raise(value, this, new PropChangedEventArgs(nameof(TemplateJson)));
            }
        }

        remove => Changed -= value;
    }

    public string DataJson => string.Empty;

    public string StateJson => string.Empty;

    public string TemplateJson
    {
        get
        {
            lock (_gate)
            {
                _lastRead = _template;
                return _template;
            }
        }
    }

    public ICommandResult SubmitForm(string inputs, string data)
    {
        lock (_gate)
        {
            if (!_canRetry)
            {
                return CommandResult.KeepOpen();
            }
        }

        _retry();
        return CommandResult.KeepOpen();
    }

    internal void Update(RunDiscoveryState state, bool saved = false)
    {
        var message = state switch
        {
            RunDiscoveryState.Partial => Resources.discovery_partial,
            RunDiscoveryState.TimedOut => Resources.discovery_timeout,
            RunDiscoveryState.Failed => Resources.discovery_failed,
            RunDiscoveryState.Complete => saved ? Resources.discovery_current : Resources.discovery_ready,
            _ => Resources.discovery_searching,
        };

        var canRetry = state is RunDiscoveryState.Partial or RunDiscoveryState.TimedOut or RunDiscoveryState.Failed;
        var card = new JsonObject
        {
            ["type"] = "AdaptiveCard",
            ["version"] = "1.5",
            ["body"] = new JsonArray(new JsonObject { ["type"] = "TextBlock", ["text"] = message, ["wrap"] = true }),
        };
        if (canRetry)
        {
            card["actions"] = new JsonArray(new JsonObject { ["type"] = "Action.Submit", ["title"] = Resources.discovery_retry });
        }

        lock (_gate)
        {
            _canRetry = canRetry;
            _template = card.ToJsonString();
        }

        EventHelpers.Raise(Changed, this, new PropChangedEventArgs(nameof(TemplateJson)), handler => Changed -= handler);
    }
}
