// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.Linq;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace SamplePagesExtension;

internal sealed partial class SampleDockSamplesPage : ListPage
{
    internal const string WeatherId = "com.microsoft.cmdpal.samples.dock.weather";
    internal const string AiUsageId = "com.microsoft.cmdpal.samples.dock.ai-usage";
    internal const string ClockId = "com.microsoft.cmdpal.samples.dock.clock";
    internal const string MediaContentId = "com.microsoft.cmdpal.samples.dock.media-content";

    private readonly ListItem[] _bands =
    [
        new(new SampleMediaPlayerPage())
        {
            Title = "Media controls band",
            Subtitle = "Normal band: previous, play/pause, next, and track buttons, even on a Large dock.",
        },
        new(new QuickActionsPage())
        {
            Title = "Quick actions band",
            Subtitle = "Normal band: three placeholder command buttons.",
            Icon = new IconInfo("\uEECA"),
        },
    ];

    private readonly ListItem[] _contentItems =
    [
        CreateContentItem(WeatherId, "18\u00B0 Seattle", "Partly cloudy - H 21\u00B0 L 12\u00B0", "\uE9BD"),
        CreateContentItem(AiUsageId, "42% used", "AI credits - 420 of 1,000", "\uE945"),
        CreateContentItem(ClockId, "10:42 AM", "Mon, Nov 16 - Standup in 18 min", "\uE917"),
        CreateContentItem(MediaContentId, "Breaking The Habit", "Linkin Park - Best of 2000s", "\uE8D6"),
    ];

    public SampleDockSamplesPage()
    {
        Id = "com.microsoft.cmdpal.samples.dock";
        Name = "Dock samples";
        Title = Name;
        Icon = new IconInfo("\uECA5");
    }

    public override IListItem[] GetItems() => [.. _bands, .. _contentItems];

    internal ICommandItem[] GetDockBands() => _bands;

    internal ICommandItem? GetCommandItem(string id) =>
        _bands.Concat(_contentItems).FirstOrDefault(item => item.Command?.Id == id);

    private static ListItem CreateContentItem(string id, string title, string subtitle, string glyph) =>
        new(new NoOpCommand { Id = id, Name = title, Icon = new IconInfo(glyph) })
        {
            Title = title,
            Subtitle = subtitle,
            Icon = new IconInfo(glyph),
            SmallContentProvider = id == MediaContentId ? new SampleMediaPlayerSmallContentProvider() : new SampleDockContentProvider(),
        };

    private sealed partial class QuickActionsPage : ListPage
    {
        public QuickActionsPage()
        {
            Id = "com.microsoft.cmdpal.samples.dock.quick-actions";
            Name = "Quick actions";
            Title = Name;
            Icon = new IconInfo("\uEECA");
        }

        public override IListItem[] GetItems() =>
        [
            new ListItem(new NoOpCommand()) { Title = "Mail", Icon = new IconInfo("\uE715") },
            new ListItem(new NoOpCommand()) { Title = "Calendar", Icon = new IconInfo("\uE787") },
            new ListItem(new NoOpCommand()) { Title = "Notes", Icon = new IconInfo("\uE70B") },
        ];
    }
}
