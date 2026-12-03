// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using PowerToysExtension.Properties;

namespace PowerToysExtension.Helpers;

/// <summary>
/// Returns matching module commands under one PowerToys fallback section.
/// </summary>
internal sealed partial class PowerToysFallbackResultSource : FallbackResultsItem
{
    private readonly IListItem[] _items;

    public PowerToysFallbackResultSource(IListItem[] items)
        : base(Resources.PowerToys_DisplayName, "com.microsoft.powertoys.fallback")
    {
        _items = items;
        Title = Resources.PowerToys_DisplayName;
        Subtitle = Resources.PowerToys_Subtitle;
        Icon = PowerToysResourcesHelper.ProviderIcon();
    }

    protected override Task<IFallbackCommandResult> QueryAsync(
        FallbackQueryArgs args,
        CancellationToken cancellationToken,
        IProgress<IFallbackCommandResult> progress)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (args.RequestedItemCount == 0 || string.IsNullOrWhiteSpace(args.Query))
        {
            return Task.FromResult<IFallbackCommandResult>(new FallbackQueryResult(args.Query, args.QueryId, []));
        }

        var matches = new List<(IListItem Item, int Score)>();
        foreach (var item in _items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item?.Command is not ICommand command)
            {
                continue;
            }

            var titleMatch = Common.Search.FuzzSearch.StringMatcher.FuzzyMatch(args.Query, item.Title);
            var subtitleMatch = Common.Search.FuzzSearch.StringMatcher.FuzzyMatch(args.Query, item.Subtitle);
            var score = Math.Max(titleMatch.Success ? titleMatch.Score : 0, subtitleMatch.Success ? subtitleMatch.Score : 0);
            if (score > 0)
            {
                matches.Add((new ListItem(command)
                {
                    Title = item.Title,
                    Subtitle = item.Subtitle,
                    Icon = item.Icon,
                    MoreCommands = item.MoreCommands ?? Array.Empty<IContextItem>(),
                }, score));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var items = matches.OrderByDescending(match => match.Score).Select(match => match.Item).ToArray();
        var count = (int)Math.Min(args.RequestedItemCount, (uint)items.Length);
        return Task.FromResult<IFallbackCommandResult>(CreateResult(args.Query, args.QueryId, items, count));
    }

    private static FallbackQueryResult CreateResult(string query, string queryId, IListItem[] items, int count)
    {
        return new FallbackQueryResult(
            query,
            queryId,
            items.Take(count).ToArray(),
            count < items.Length,
            (requestedItemCount, cancellationToken, progress) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var additionalCount = (int)Math.Min(requestedItemCount, (uint)(items.Length - count));
                return Task.FromResult<IFallbackCommandResult>(CreateResult(query, queryId, items, count + additionalCount));
            });
    }
}
