// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Foundation;

namespace SamplePagesExtension;

internal sealed partial class SampleMediaPlayerPage : ListPage
{
    internal const string CommandId = "com.microsoft.cmdpal.samples.media";

    public SampleMediaPlayerPage()
    {
        Id = CommandId;
        Name = "Media player";
        Title = "Sample media player";
        Icon = new IconInfo("\uE8D6");
    }

    public override IListItem[] GetItems() =>
    [
        new ListItem(new NoOpCommand()) { Title = "Previous track", Icon = new IconInfo("\uE892") },
        new ListItem(new NoOpCommand()) { Title = "Play or pause", Icon = new IconInfo("\uE768") },
        new ListItem(new NoOpCommand()) { Title = "Next track", Icon = new IconInfo("\uE893") },
        new ListItem(new NoOpCommand()) { Title = "Breaking The Habit", Subtitle = "Linkin Park - Best of 2000s" },
    ];

    /// <summary>
    /// Creates the now-playing card: album art, track details, and inline transport controls. A Large dock
    /// gets a single row with the playback position drawn as a hairline in the card's bottom padding; the
    /// tray adds a timeline row.
    /// </summary>
    internal static FormContent CreateSmallContent(Size availableSize)
    {
        const double elapsedSeconds = 72;
        const double durationSeconds = 196;
        var compact = availableSize.Height < SampleDockContentProvider.CompactHeightThreshold;
        var progress = elapsedSeconds / durationSeconds;
        var timeline = compact
            ? $"""<rect x="12" y="57" width="312" height="2" rx="1" fill="#FFFFFF" fill-opacity=".2"/><rect x="12" y="57" width="{SampleDockContentProvider.N(312 * progress)}" height="2" rx="1" fill="#FFFFFF" fill-opacity=".85"/>"""
            : string.Empty;
        var background = SampleDockContentProvider.Background(
            compact,
            "#4A1A3F",
            "#141826",
            $"""<circle cx="30" cy="40" r="90" fill="#FF6B4A" fill-opacity=".2"/>{timeline}""");
        var artSize = compact ? 40 : 48;
        var buttonSize = compact ? 20 : 24;
        var playSize = compact ? 32 : 40;
        var art = SampleDockContentProvider.Svg($"""
            <svg xmlns="http://www.w3.org/2000/svg" width="{artSize}" height="{artSize}" viewBox="0 0 48 48">
              <defs><linearGradient id="art" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#FF7A4D"/><stop offset="1" stop-color="#6A1B9A"/></linearGradient></defs>
              <rect width="48" height="48" rx="8" fill="url(#art)"/>
              <circle cx="34" cy="34" r="20" fill="#000000" fill-opacity=".22"/>
              <circle cx="34" cy="34" r="13" fill="none" stroke="#FFFFFF" stroke-opacity=".3" stroke-width="1.5"/>
              <circle cx="34" cy="34" r="4" fill="#FFFFFF" fill-opacity=".9"/>
              <path d="M8 13h17M8 19h10" stroke="#FFFFFF" stroke-width="2.5" stroke-linecap="round" stroke-opacity=".9"/>
            </svg>
            """);
        var previous = SampleDockContentProvider.Svg($"""<svg xmlns="http://www.w3.org/2000/svg" width="{buttonSize}" height="{buttonSize}" viewBox="0 0 30 30"><path fill="#FFFFFF" d="M5 7h3v16H5zm19 0v16L9 15z"/></svg>""");
        var playPause = SampleDockContentProvider.Svg($"""<svg xmlns="http://www.w3.org/2000/svg" width="{playSize}" height="{playSize}" viewBox="0 0 54 54"><circle cx="27" cy="27" r="25" fill="#FFFFFF"/><path fill="#4A1A3F" d="M20 17h5v20h-5zm9 0h5v20h-5z"/></svg>""");
        var next = SampleDockContentProvider.Svg($"""<svg xmlns="http://www.w3.org/2000/svg" width="{buttonSize}" height="{buttonSize}" viewBox="0 0 30 30"><path fill="#FFFFFF" d="M22 7h3v16h-3zM6 7l15 8-15 8z"/></svg>""");
        var bar = SampleDockContentProvider.Svg($"""
            <svg xmlns="http://www.w3.org/2000/svg" width="224" height="8" viewBox="0 0 224 8">
              <rect x="0" y="3" width="224" height="2" rx="1" fill="#FFFFFF" fill-opacity=".25"/>
              <rect x="0" y="3" width="{SampleDockContentProvider.N(224 * progress)}" height="2" rx="1" fill="#FFFFFF"/>
              <circle cx="{SampleDockContentProvider.N(Math.Clamp(224 * progress, 4, 220))}" cy="4" r="4" fill="#FFFFFF"/>
            </svg>
            """);
        var artist = compact ? "Linkin Park" : "Linkin Park \u00B7 Best of 2000s";
        var timelineRow = compact ? string.Empty : $$"""
            ,
            { "type": "ColumnSet", "spacing": "small", "columns": [
              { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                { "type": "TextBlock", "text": "1:12", "color": "light", "isSubtle": true, "size": "small" } ] },
              { "type": "Column", "width": "stretch", "verticalContentAlignment": "center", "items": [
                { "type": "Image", "url": "{{bar}}", "altText": "Playback position 1:12 of 3:16", "width": "224px", "height": "8px", "horizontalAlignment": "center" } ] },
              { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                { "type": "TextBlock", "text": "3:16", "color": "light", "isSubtle": true, "size": "small" } ] }
            ] }
            """;

        var body = $$"""
            [{ "type": "ColumnSet", "columns": [
              { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                { "type": "Image", "url": "{{art}}", "altText": "Album art", "width": "{{artSize}}px", "height": "{{artSize}}px" } ] },
              { "type": "Column", "width": "stretch", "verticalContentAlignment": "center", "items": [
                { "type": "TextBlock", "text": "Breaking The Habit", "color": "light", "weight": "bolder", "maxLines": 1 },
                { "type": "TextBlock", "text": "{{artist}}", "color": "light", "isSubtle": true, "size": "small", "spacing": "none", "maxLines": 1 } ] },
              { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                { "type": "Image", "url": "{{previous}}", "altText": "Previous track", "width": "{{buttonSize}}px", "height": "{{buttonSize}}px",
                  "selectAction": { "type": "Action.Execute", "id": "media.previous", "verb": "media.previous", "data": { "command": "previous" } } } ] },
              { "type": "Column", "width": "auto", "spacing": "small", "verticalContentAlignment": "center", "items": [
                { "type": "Image", "url": "{{playPause}}", "altText": "Play or pause", "width": "{{playSize}}px", "height": "{{playSize}}px",
                  "selectAction": { "type": "Action.Execute", "id": "media.playPause", "verb": "media.playPause", "data": { "command": "playPause" } } } ] },
              { "type": "Column", "width": "auto", "spacing": "small", "verticalContentAlignment": "center", "items": [
                { "type": "Image", "url": "{{next}}", "altText": "Next track", "width": "{{buttonSize}}px", "height": "{{buttonSize}}px",
                  "selectAction": { "type": "Action.Execute", "id": "media.next", "verb": "media.next", "data": { "command": "next" } } } ] }
            ] }{{timelineRow}}]
            """;

        return new FormContent { TemplateJson = SampleDockContentProvider.Card(background, compact, body) };
    }
}
