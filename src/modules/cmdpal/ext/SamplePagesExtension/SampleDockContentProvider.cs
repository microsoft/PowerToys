// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Foundation;

namespace SamplePagesExtension;

/// <summary>
/// Supplies the Weather, AI usage, and Clock sample cards. A Large dock leaves about 312 x 40 DIPs inside the
/// card padding, so those cards use one row; the 100-DIP tray adds a second row of detail. The visuals are
/// self-contained SVG images, since the host draws neither SVG text nor remote images. All values are static.
/// </summary>
internal sealed partial class SampleDockContentProvider : ISmallContentProvider
{
    // Large dock cards are 64 DIPs tall and tray cards 100 DIPs. Anything shorter than this uses one row.
    internal const double CompactHeightThreshold = 80;

    private const string Degree = "\u00B0";
    private const string Dot = " \u00B7 ";
    private const int CreditsUsed = 420;
    private const int CreditLimit = 1000;
    private const double DailyCreditBudget = CreditLimit / 30.0;

    private static readonly (string Time, int Temperature, WeatherKind Kind)[] Forecast =
    [
        ("Now", 18, WeatherKind.PartlyCloudy),
        ("1 PM", 20, WeatherKind.Sunny),
        ("2 PM", 21, WeatherKind.Sunny),
        ("3 PM", 19, WeatherKind.Cloudy),
        ("4 PM", 16, WeatherKind.Rain),
    ];

    // Credits used on each of the last 14 days, oldest first.
    private static readonly int[] DailyCredits = [24, 31, 18, 36, 29, 41, 22, 27, 38, 45, 26, 19, 33, 31];

    private static readonly (string City, string Time)[] WorldClocks =
    [
        ("New York", "1:42 PM"),
        ("London", "6:42 PM"),
        ("Tokyo", "3:42 AM"),
    ];

    internal enum WeatherKind
    {
        Sunny,
        PartlyCloudy,
        Cloudy,
        Rain,
    }

    public IContent GetSmallContent(ICommandItem item, Size availableSize)
    {
        var compact = availableSize.Height < CompactHeightThreshold;
        return item.Command.Id switch
        {
            SampleDockSamplesPage.WeatherId => CreateWeatherCard(compact),
            SampleDockSamplesPage.AiUsageId => CreateAiUsageCard(compact),
            SampleDockSamplesPage.ClockId => CreateClockCard(compact),
            _ => throw new ArgumentException("The item is not a dock content sample.", nameof(item)),
        };
    }

    internal static string Svg(string svg) => "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));

    /// <summary>Formats an SVG coordinate. SVG always uses a period, whatever the current culture.</summary>
    internal static string N(double value) => Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Creates a card-sized background: a diagonal gradient plus optional decorations.</summary>
    internal static string Background(bool compact, string from, string to, string decorations)
    {
        var height = compact ? 64 : 100;
        return Svg($"""
            <svg xmlns="http://www.w3.org/2000/svg" width="336" height="{height}" viewBox="0 0 336 {height}">
              <defs><linearGradient id="bg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="{from}"/><stop offset="1" stop-color="{to}"/></linearGradient></defs>
              <rect width="336" height="{height}" fill="url(#bg)"/>
              {decorations}
            </svg>
            """);
    }

    internal static string Card(string background, bool compact, string body) => $$"""
        {
          "$schema": "https://adaptivecards.io/schemas/adaptive-card.json",
          "type": "AdaptiveCard", "version": "1.5",
          "backgroundImage": { "url": "{{background}}", "fillMode": "cover" },
          {{(compact ? string.Empty : "\"minHeight\": \"100px\",")}}
          "verticalContentAlignment": "center",
          "body": {{body}}
        }
        """;

    internal static string WeatherIcon(WeatherKind kind, int size)
    {
        const string cloud = "M14 33h17a7 7 0 0 0 0-14a9 9 0 0 0-17 3a5.5 5.5 0 0 0 0 11z";
        var art = kind switch
        {
            WeatherKind.Sunny => Rays(20, 20, 11, 15, 0, 8) + """<circle cx="20" cy="20" r="7.5" fill="url(#sun)"/>""",
            WeatherKind.PartlyCloudy => Rays(15, 15, 10, 13, 135, 5) + $"""<circle cx="15" cy="15" r="7" fill="url(#sun)"/><path d="{cloud}" fill="url(#cloud)"/>""",
            WeatherKind.Cloudy => $"""<path d="{cloud}" transform="translate(14 -2) scale(.65)" fill="#9DB1C7"/><path d="{cloud}" transform="translate(-3 1)" fill="url(#cloud)"/>""",
            _ => $"""<path d="{cloud}" transform="translate(-1 -8)" fill="url(#cloud)"/><path d="M15 30l-2 5M21 30l-2 5M27 30l-2 5" stroke="#7CC8FF" stroke-width="2.2" stroke-linecap="round"/>""",
        };

        return Svg($"""
            <svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 40 40">
              <defs>
                <radialGradient id="sun"><stop offset="0" stop-color="#FFF1A8"/><stop offset="1" stop-color="#FFB627"/></radialGradient>
                <linearGradient id="cloud" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#FFFFFF"/><stop offset="1" stop-color="#CFDCEA"/></linearGradient>
              </defs>
              {art}
            </svg>
            """);
    }

    private static string Rays(double cx, double cy, double inner, double outer, double startDegrees, int count)
    {
        var rays = new StringBuilder("""<g stroke="#FFD25A" stroke-width="2" stroke-linecap="round">""");
        for (var i = 0; i < count; i++)
        {
            var angle = (startDegrees + (i * 45)) * Math.PI / 180;
            var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
            rays.Append(CultureInfo.InvariantCulture, $"""<line x1="{N(cx + (inner * cos))}" y1="{N(cy + (inner * sin))}" x2="{N(cx + (outer * cos))}" y2="{N(cy + (outer * sin))}"/>""");
        }

        return rays.Append("</g>").ToString();
    }

    private static string TemperatureTrend(int width, int height)
    {
        var minimum = Forecast.Min(hour => hour.Temperature);
        var range = Math.Max(1, Forecast.Max(hour => hour.Temperature) - minimum);
        var points = Forecast
            .Select((hour, i) => (
                X: 4 + (i * (width - 8.0) / (Forecast.Length - 1)),
                Y: height - 5 - ((hour.Temperature - minimum) * (height - 10.0) / range)))
            .ToArray();
        var line = string.Join(" L", points.Select(point => $"{N(point.X)} {N(point.Y)}"));
        return Svg($"""
            <svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" viewBox="0 0 {width} {height}">
              <defs><linearGradient id="fill" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#FFD25A" stop-opacity=".5"/><stop offset="1" stop-color="#FFD25A" stop-opacity="0"/></linearGradient></defs>
              <path d="M{line} L{N(points[^1].X)} {height} L{N(points[0].X)} {height} Z" fill="url(#fill)"/>
              <path d="M{line}" fill="none" stroke="#FFFFFF" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>
              <circle cx="{N(points[0].X)}" cy="{N(points[0].Y)}" r="3" fill="#FFD25A" stroke="#FFFFFF" stroke-width="1.5"/>
            </svg>
            """);
    }

    private static string UsageRing(int size, double fraction)
    {
        var circumference = 2 * Math.PI * 16;
        return Svg($"""
            <svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 40 40">
              <defs><linearGradient id="arc" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#7EE8FF"/><stop offset="1" stop-color="#D3A8FF"/></linearGradient></defs>
              <circle cx="20" cy="20" r="16" fill="#FFFFFF" fill-opacity=".06" stroke="#FFFFFF" stroke-opacity=".2" stroke-width="4"/>
              <circle cx="20" cy="20" r="16" fill="none" stroke="url(#arc)" stroke-width="4" stroke-linecap="round"
                      stroke-dasharray="{N(circumference * fraction)} {N(circumference)}" transform="rotate(-90 20 20)"/>
              <path d="M20 12.5c.6 4 2.1 5.5 6 6.5-3.9 1-5.4 2.5-6 6.5-.6-4-2.1-5.5-6-6.5 3.9-1 5.4-2.5 6-6.5z" fill="#FFFFFF"/>
              <circle cx="26.5" cy="13.5" r="1.3" fill="#FFFFFF" fill-opacity=".8"/>
            </svg>
            """);
    }

    /// <summary>Draws daily usage bars against a dashed daily budget, with days over budget in pink and today in white.</summary>
    private static string UsageBars(int width, int height, int days, double gap)
    {
        var values = DailyCredits[^days..];
        var scale = (height - 2) / (DailyCredits.Max() * 1.1);
        var barWidth = (width - (gap * (days - 1))) / days;
        var bars = new StringBuilder();
        for (var i = 0; i < days; i++)
        {
            var barHeight = values[i] * scale;
            var color = i == days - 1 ? "#FFFFFF" : values[i] > DailyCreditBudget ? "#FF9ED2" : "#B9A4FF";
            bars.Append(CultureInfo.InvariantCulture, $"""<rect x="{N(i * (barWidth + gap))}" y="{N(height - barHeight)}" width="{N(barWidth)}" height="{N(barHeight)}" rx="{N(Math.Min(2, barWidth / 2))}" fill="{color}"/>""");
        }

        var budget = N(height - (DailyCreditBudget * scale));
        return Svg($"""
            <svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" viewBox="0 0 {width} {height}">
              {bars}
              <path d="M0 {budget}H{width}" stroke="#FFFFFF" stroke-opacity=".55" stroke-width="1" stroke-dasharray="3 2"/>
            </svg>
            """);
    }

    private static string ClockFace(int size, int hour, int minute, int second)
    {
        var ticks = new StringBuilder();
        for (var i = 0; i < 12; i++)
        {
            var major = i % 3 == 0;
            ticks.Append(CultureInfo.InvariantCulture, $"""<line x1="32" y1="{(major ? 7 : 8)}" x2="32" y2="{(major ? 13 : 11)}" stroke-width="{(major ? "2.5" : "1.5")}" transform="rotate({i * 30} 32 32)"/>""");
        }

        var hourAngle = N(((hour % 12) + (minute / 60.0)) * 30);
        var minuteAngle = N((minute + (second / 60.0)) * 6);
        var secondAngle = N(second * 6);
        return Svg($"""
            <svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 64 64">
              <defs><radialGradient id="face" cx=".4" cy=".35" r=".75"><stop offset="0" stop-color="#FFFFFF" stop-opacity=".22"/><stop offset="1" stop-color="#FFFFFF" stop-opacity=".05"/></radialGradient></defs>
              <circle cx="32" cy="32" r="30" fill="url(#face)" stroke="#FFFFFF" stroke-opacity=".4" stroke-width="1.5"/>
              <g stroke="#FFFFFF" stroke-opacity=".75" stroke-linecap="round">{ticks}</g>
              <line x1="32" y1="35" x2="32" y2="17" stroke="#FFFFFF" stroke-width="4.5" stroke-linecap="round" transform="rotate({hourAngle} 32 32)"/>
              <line x1="32" y1="36" x2="32" y2="10" stroke="#FFFFFF" stroke-width="3" stroke-linecap="round" transform="rotate({minuteAngle} 32 32)"/>
              <line x1="32" y1="39" x2="32" y2="9" stroke="#FF8A65" stroke-width="1.5" stroke-linecap="round" transform="rotate({secondAngle} 32 32)"/>
              <circle cx="32" cy="32" r="3" fill="#FF8A65" stroke="#FFFFFF" stroke-width="1"/>
            </svg>
            """);
    }

    private static string Describe(WeatherKind kind) => kind switch
    {
        WeatherKind.Sunny => "Sunny",
        WeatherKind.PartlyCloudy => "Partly cloudy",
        WeatherKind.Cloudy => "Cloudy",
        _ => "Rain",
    };

    private static FormContent CreateWeatherCard(bool compact)
    {
        var temperatures = string.Join(", ", Forecast.Select(hour => $"{hour.Time} {hour.Temperature}{Degree}"));
        var data = new JsonObject
        {
            ["temperature"] = $"18{Degree}",
            ["condition"] = "Partly cloudy",
            ["summary"] = $"Seattle{Dot}H 21{Degree} L 12{Degree}",
            ["feelsLike"] = $"Feels like 16{Degree}",
            ["outlook"] = "Rain by 4 PM",
            ["icon"] = WeatherIcon(WeatherKind.PartlyCloudy, compact ? 40 : 36),
            ["trend"] = TemperatureTrend(64, 28),
            ["trendAltText"] = $"Temperature trend: {temperatures}",
            ["hours"] = new JsonArray(Forecast.Select(hour => (JsonNode)new JsonObject
            {
                ["time"] = hour.Time,
                ["temperature"] = $"{hour.Temperature}{Degree}",
                ["icon"] = WeatherIcon(hour.Kind, 16),
                ["altText"] = Describe(hour.Kind),
            }).ToArray()),
        };

        var background = Background(
            compact,
            "#2F72AD",
            "#15365A",
            """<circle cx="30" cy="22" r="80" fill="#FFD25A" fill-opacity=".14"/><circle cx="330" cy="110" r="90" fill="#FFFFFF" fill-opacity=".05"/>""");

        var body = compact
            ? """
                [{ "type": "ColumnSet", "columns": [
                  { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                    { "type": "Image", "url": "${icon}", "altText": "${condition}", "width": "40px", "height": "40px" } ] },
                  { "type": "Column", "width": "auto", "spacing": "small", "verticalContentAlignment": "center", "items": [
                    { "type": "TextBlock", "text": "${temperature}", "color": "light", "size": "large", "weight": "bolder", "maxLines": 1 } ] },
                  { "type": "Column", "width": "stretch", "verticalContentAlignment": "center", "items": [
                    { "type": "TextBlock", "text": "${condition}", "color": "light", "size": "small", "weight": "bolder", "maxLines": 1 },
                    { "type": "TextBlock", "text": "${summary}", "color": "light", "isSubtle": true, "size": "small", "spacing": "none", "maxLines": 1 } ] },
                  { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                    { "type": "Image", "url": "${trend}", "altText": "${trendAltText}", "width": "64px", "height": "28px" } ] }
                ] }]
                """
            : """
                [{ "type": "ColumnSet", "columns": [
                  { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                    { "type": "Image", "url": "${icon}", "altText": "${condition}", "width": "36px", "height": "36px" } ] },
                  { "type": "Column", "width": "auto", "spacing": "small", "verticalContentAlignment": "center", "items": [
                    { "type": "TextBlock", "text": "${temperature}", "color": "light", "size": "extraLarge", "weight": "bolder", "maxLines": 1 } ] },
                  { "type": "Column", "width": "stretch", "verticalContentAlignment": "center", "items": [
                    { "type": "TextBlock", "text": "${condition}", "color": "light", "weight": "bolder", "maxLines": 1 },
                    { "type": "TextBlock", "text": "${summary}", "color": "light", "isSubtle": true, "size": "small", "spacing": "none", "maxLines": 1 } ] },
                  { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                    { "type": "TextBlock", "text": "${outlook}", "color": "light", "size": "small", "weight": "bolder", "horizontalAlignment": "right", "maxLines": 1 },
                    { "type": "TextBlock", "text": "${feelsLike}", "color": "light", "isSubtle": true, "size": "small", "horizontalAlignment": "right", "spacing": "none", "maxLines": 1 } ] }
                ] },
                { "type": "ColumnSet", "spacing": "small", "columns": [
                  { "$data": "${hours}", "type": "Column", "width": "stretch", "items": [
                    { "type": "ColumnSet", "columns": [
                      { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                        { "type": "Image", "url": "${icon}", "altText": "${altText}", "width": "16px", "height": "16px" } ] },
                      { "type": "Column", "width": "stretch", "spacing": "small", "items": [
                        { "type": "TextBlock", "text": "${time}", "color": "light", "isSubtle": true, "size": "small", "maxLines": 1 },
                        { "type": "TextBlock", "text": "${temperature}", "color": "light", "size": "small", "weight": "bolder", "spacing": "none", "maxLines": 1 } ] }
                    ] } ] }
                ] }]
                """;

        return new FormContent { DataJson = data.ToJsonString(), TemplateJson = Card(background, compact, body) };
    }

    private static FormContent CreateAiUsageCard(bool compact)
    {
        var fraction = (double)CreditsUsed / CreditLimit;
        var percent = string.Create(CultureInfo.InvariantCulture, $"{Math.Round(fraction * 100)}%");
        var data = new JsonObject
        {
            ["percent"] = percent,
            ["credits"] = string.Create(CultureInfo.InvariantCulture, $"{CreditsUsed:N0} of {CreditLimit:N0} credits"),
            ["daysLeft"] = "15 days left",
            ["resets"] = "Resets Dec 1",
            ["ring"] = UsageRing(40, fraction),
            ["ringAltText"] = $"{percent} of monthly AI credits used",
            ["bars"] = compact ? UsageBars(64, 28, 7, 3) : UsageBars(304, 24, DailyCredits.Length, 4),
            ["barsAltText"] = $"Daily credits for the last {(compact ? 7 : DailyCredits.Length)} days compared to a budget of {Math.Round(DailyCreditBudget)} per day",
        };

        var background = Background(
            compact,
            "#55309A",
            "#1B1A3F",
            """<circle cx="32" cy="32" r="70" fill="#7EE8FF" fill-opacity=".1"/><circle cx="250" cy="14" r="1.5" fill="#FFFFFF" fill-opacity=".35"/><circle cx="292" cy="40" r="1" fill="#FFFFFF" fill-opacity=".3"/><circle cx="214" cy="52" r="1" fill="#FFFFFF" fill-opacity=".25"/>""");

        var ring = """
            { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
              { "type": "Image", "url": "${ring}", "altText": "${ringAltText}", "width": "40px", "height": "40px" } ] }
            """;
        var body = compact
            ? $$"""
                [{ "type": "ColumnSet", "columns": [
                  {{ring}},
                  { "type": "Column", "width": "stretch", "verticalContentAlignment": "center", "items": [
                    { "type": "RichTextBlock", "inlines": [
                      { "type": "TextRun", "text": "${percent}", "color": "light", "size": "medium", "weight": "bolder" },
                      { "type": "TextRun", "text": " used", "color": "light", "isSubtle": true, "size": "small" } ] },
                    { "type": "TextBlock", "text": "${credits}", "color": "light", "isSubtle": true, "size": "small", "spacing": "none", "maxLines": 1 } ] },
                  { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                    { "type": "Image", "url": "${bars}", "altText": "${barsAltText}", "width": "64px", "height": "28px" } ] }
                ] }]
                """
            : $$"""
                [{ "type": "ColumnSet", "columns": [
                  {{ring}},
                  { "type": "Column", "width": "stretch", "verticalContentAlignment": "center", "items": [
                    { "type": "RichTextBlock", "inlines": [
                      { "type": "TextRun", "text": "${percent}", "color": "light", "size": "large", "weight": "bolder" },
                      { "type": "TextRun", "text": " used", "color": "light", "isSubtle": true } ] },
                    { "type": "TextBlock", "text": "${credits}", "color": "light", "isSubtle": true, "size": "small", "spacing": "none", "maxLines": 1 } ] },
                  { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                    { "type": "TextBlock", "text": "${daysLeft}", "color": "light", "size": "small", "weight": "bolder", "horizontalAlignment": "right", "maxLines": 1 },
                    { "type": "TextBlock", "text": "${resets}", "color": "light", "isSubtle": true, "size": "small", "horizontalAlignment": "right", "spacing": "none", "maxLines": 1 } ] }
                ] },
                { "type": "Image", "url": "${bars}", "altText": "${barsAltText}", "width": "304px", "height": "24px", "horizontalAlignment": "center", "spacing": "small" }]
                """;

        return new FormContent { DataJson = data.ToJsonString(), TemplateJson = Card(background, compact, body) };
    }

    private static FormContent CreateClockCard(bool compact)
    {
        var data = new JsonObject
        {
            ["time"] = "10:42",
            ["period"] = " AM",
            ["date"] = compact ? "Mon, Nov 16" : "Monday, November 16",
            ["next"] = "Standup in 18 min",
            ["face"] = ClockFace(compact ? 40 : 64, 10, 42, 18),
            ["faceAltText"] = "Analog clock showing 10:42 AM",
            ["zones"] = new JsonArray(WorldClocks.Select(zone => (JsonNode)new JsonObject { ["city"] = zone.City, ["time"] = zone.Time }).ToArray()),
        };

        var background = Background(
            compact,
            "#26395A",
            "#0E1525",
            """<g fill="none" stroke="#FFFFFF" stroke-opacity=".05" stroke-width="2"><circle cx="300" cy="32" r="40"/><circle cx="300" cy="32" r="62"/><circle cx="300" cy="32" r="84"/></g>""");

        var body = compact
            ? """
                [{ "type": "ColumnSet", "columns": [
                  { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                    { "type": "Image", "url": "${face}", "altText": "${faceAltText}", "width": "40px", "height": "40px" } ] },
                  { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                    { "type": "RichTextBlock", "inlines": [
                      { "type": "TextRun", "text": "${time}", "color": "light", "size": "large", "weight": "bolder" },
                      { "type": "TextRun", "text": "${period}", "color": "light", "isSubtle": true, "size": "small", "weight": "bolder" } ] } ] },
                  { "type": "Column", "width": "stretch", "verticalContentAlignment": "center", "items": [
                    { "type": "TextBlock", "text": "${date}", "color": "light", "size": "small", "weight": "bolder", "horizontalAlignment": "right", "maxLines": 1 },
                    { "type": "TextBlock", "text": "${next}", "color": "light", "isSubtle": true, "size": "small", "horizontalAlignment": "right", "spacing": "none", "maxLines": 1 } ] }
                ] }]
                """
            : """
                [{ "type": "ColumnSet", "columns": [
                  { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                    { "type": "Image", "url": "${face}", "altText": "${faceAltText}", "width": "64px", "height": "64px" } ] },
                  { "type": "Column", "width": "stretch", "verticalContentAlignment": "center", "items": [
                    { "type": "RichTextBlock", "inlines": [
                      { "type": "TextRun", "text": "${time}", "color": "light", "size": "extraLarge", "weight": "bolder" },
                      { "type": "TextRun", "text": "${period}", "color": "light", "isSubtle": true, "size": "medium", "weight": "bolder" } ] },
                    { "type": "TextBlock", "text": "${date}", "color": "light", "isSubtle": true, "size": "small", "spacing": "none", "maxLines": 1 },
                    { "type": "TextBlock", "text": "${next}", "color": "light", "size": "small", "weight": "bolder", "spacing": "none", "maxLines": 1 } ] },
                  { "type": "Column", "width": "auto", "verticalContentAlignment": "center", "items": [
                    { "$data": "${zones}", "type": "ColumnSet", "spacing": "none", "columns": [
                      { "type": "Column", "width": "56px", "items": [
                        { "type": "TextBlock", "text": "${city}", "color": "light", "isSubtle": true, "size": "small", "maxLines": 1 } ] },
                      { "type": "Column", "width": "auto", "spacing": "small", "items": [
                        { "type": "TextBlock", "text": "${time}", "color": "light", "size": "small", "weight": "bolder", "horizontalAlignment": "right", "maxLines": 1 } ] }
                    ] } ] }
                ] }]
                """;

        return new FormContent { DataJson = data.ToJsonString(), TemplateJson = Card(background, compact, body) };
    }
}
