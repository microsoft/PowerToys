// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using AdaptiveCards.Templating;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SamplePagesExtension;
using Windows.Foundation;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public sealed class SampleSmallContentTests
{
    // Adaptive Card padding is 12 DIPs per side, so a 64-DIP dock card has 40 DIPs of content height.
    private const int CardPadding = 24;
    private const string SvgPrefix = "data:image/svg+xml;base64,";

    private static readonly string[] MediaActions = ["media.previous", "media.playPause", "media.next"];
    private static readonly string[] MediaCommands = ["previous", "playPause", "next"];
    private static readonly string[] MediaAltTexts = ["Previous track", "Play or pause", "Next track"];
    private static readonly string[] ForecastHours = ["Now", "1 PM", "2 PM", "3 PM", "4 PM"];
    private static readonly string[] WorldClockCities = ["New York", "London", "Tokyo"];
    private static readonly int[] Heights = [64, 100];

    private static readonly string[] ContentIds =
    [
        SampleDockSamplesPage.WeatherId,
        SampleDockSamplesPage.AiUsageId,
        SampleDockSamplesPage.ClockId,
        SampleDockSamplesPage.MediaContentId,
    ];

    [TestMethod]
    public void DockSamples_ExposeBandsSeparatelyFromResolvableContentItems()
    {
        var page = new SampleDockSamplesPage();
        var items = page.GetItems().Cast<ListItem>().ToArray();
        var bands = page.GetDockBands();
        Assert.HasCount(6, items);
        Assert.HasCount(2, bands);
        Assert.AreEqual(items.Length, items.Select(item => item.Command?.Id).Distinct().Count());

        foreach (var item in items)
        {
            Assert.IsNotNull(item.Command);
            Assert.AreSame(item, page.GetCommandItem(item.Command.Id));
            if (bands.Contains(item))
            {
                Assert.IsInstanceOfType<IListPage>(item.Command);
                Assert.IsNull(item.SmallContentProvider);
                Assert.IsTrue(((IListPage)item.Command).GetItems().Length > 1);
            }
            else
            {
                Assert.IsFalse(item.Command is IListPage);
                Assert.IsNotNull(item.SmallContentProvider);
                Assert.IsInstanceOfType<IFormContent>(item.SmallContentProvider.GetSmallContent(item, new Size(336, 64)));
            }
        }

        Assert.IsNull(page.GetCommandItem("unknown"));
    }

    [TestMethod]
    [DataRow(SampleDockSamplesPage.WeatherId, "18\u00B0 Seattle", "Partly cloudy - H 21\u00B0 L 12\u00B0")]
    [DataRow(SampleDockSamplesPage.AiUsageId, "42% used", "AI credits - 420 of 1,000")]
    [DataRow(SampleDockSamplesPage.ClockId, "10:42 AM", "Mon, Nov 16 - Standup in 18 min")]
    [DataRow(SampleDockSamplesPage.MediaContentId, "Breaking The Habit", "Linkin Park - Best of 2000s")]
    public void DockSamples_ResolvedItemsCarryStatusAndIconsForButtonFallbacks(string id, string title, string subtitle)
    {
        var page = new SampleDockSamplesPage();
        var item = page.GetCommandItem(id);
        Assert.IsNotNull(item);
        Assert.AreEqual(title, item.Title);
        Assert.AreEqual(subtitle, item.Subtitle);
        Assert.IsNotNull(item.Icon);
        Assert.IsFalse(string.IsNullOrWhiteSpace(item.Icon.Light.Icon));
        Assert.IsNotNull(item.Command);
        Assert.AreEqual(title, item.Command.Name);
        Assert.AreSame(page.GetItems().Single(candidate => candidate.Command?.Id == id), item);
    }

    [TestMethod]
    [DataRow(SampleDockSamplesPage.WeatherId, 64)]
    [DataRow(SampleDockSamplesPage.WeatherId, 100)]
    [DataRow(SampleDockSamplesPage.AiUsageId, 64)]
    [DataRow(SampleDockSamplesPage.AiUsageId, 100)]
    [DataRow(SampleDockSamplesPage.ClockId, 64)]
    [DataRow(SampleDockSamplesPage.ClockId, 100)]
    [DataRow(SampleDockSamplesPage.MediaContentId, 64)]
    [DataRow(SampleDockSamplesPage.MediaContentId, 100)]
    public void DockSamples_ExpandToRenderableCardsThatFitTheAvailableHeight(string id, int height)
    {
        var (json, card) = Expand(id, height);
        using (card)
        {
            var root = card.RootElement;
            Assert.IsFalse(json.Contains("${", StringComparison.Ordinal), "Every template binding should resolve against the sample data.");
            Assert.IsFalse(root.TryGetProperty("actions", out _));
            if (height < SampleDockContentProvider.CompactHeightThreshold)
            {
                Assert.AreEqual(1, root.GetProperty("body").GetArrayLength(), "The Large dock shows a single row.");
                Assert.IsFalse(root.TryGetProperty("minHeight", out _));
                Assert.IsFalse(Descendants(root).Any(element => element.TryGetProperty("size", out var size) && size.GetString() == "extraLarge"));
            }

            var images = Descendants(root).Where(element => element.TryGetProperty("type", out var type) && type.GetString() == "Image").ToArray();
            Assert.IsTrue(images.Length > 0, "Each card should communicate with artwork, not text alone.");
            foreach (var image in images)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(image.GetProperty("altText").GetString()));
                Assert.IsTrue(Pixels(image.GetProperty("height")) <= height - CardPadding, "Images must fit inside the card padding without scrolling.");
                StringAssert.StartsWith(image.GetProperty("url").GetString(), SvgPrefix, StringComparison.Ordinal);
            }

            StringAssert.StartsWith(root.GetProperty("backgroundImage").GetProperty("url").GetString(), SvgPrefix, StringComparison.Ordinal);
            foreach (var svg in Svgs(json))
            {
                var document = XDocument.Parse(svg);
                Assert.IsNotNull(document.Root?.Attribute("viewBox"), "SVGs need a viewBox to scale to their image size.");

                // The WinUI SVG renderer doesn't draw text, so any label must be a TextBlock instead.
                Assert.IsFalse(document.Descendants().Any(element => element.Name.LocalName is "text" or "foreignObject" or "image"));
            }
        }
    }

    [TestMethod]
    public void TrayCards_RepeatDataBoundRowsFromSampleData()
    {
        var (_, weather) = Expand(SampleDockSamplesPage.WeatherId, 100);
        using (weather)
        {
            var body = weather.RootElement.GetProperty("body");
            Assert.AreEqual(2, body.GetArrayLength());
            var hours = body[1].GetProperty("columns").EnumerateArray().ToArray();
            Assert.HasCount(5, hours);
            CollectionAssert.AreEqual(
                ForecastHours,
                hours.Select(hour => Texts(hour).First()).ToArray());
            Assert.IsTrue(hours.All(hour => Texts(hour).Last().EndsWith('\u00B0')));
        }

        var (_, clock) = Expand(SampleDockSamplesPage.ClockId, 100);
        using (clock)
        {
            var zones = Texts(clock.RootElement).ToArray();
            CollectionAssert.IsSubsetOf(WorldClockCities, zones);
        }
    }

    [TestMethod]
    public void DockSamples_SvgCoordinatesIgnoreTheCurrentCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            foreach (var id in ContentIds)
            {
                foreach (var height in Heights)
                {
                    var (json, card) = Expand(id, height);
                    card.Dispose();
                    foreach (var svg in Svgs(json))
                    {
                        Assert.IsFalse(svg.Contains(','), $"{id} at {height} DIPs wrote a culture-specific decimal separator.");
                    }
                }
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [TestMethod]
    public void DockContentProvider_RejectsItemsThatAreNotContentSamples()
    {
        var item = new ListItem(new NoOpCommand { Id = SampleMediaPlayerPage.CommandId });
        Assert.ThrowsExactly<ArgumentException>(() => new SampleDockContentProvider().GetSmallContent(item, new Size(336, 64)));
    }

    [TestMethod]
    [DataRow(64, 1, "32px")]
    [DataRow(100, 2, "40px")]
    public void MediaPlayer_KeepsInlineTransportControlsInEveryLayout(int height, int rowCount, string playHeight)
    {
        var provider = new SampleMediaPlayerSmallContentProvider();
        var item = new ListItem(new SampleMediaPlayerPage());
        var form = (IFormContent)provider.GetSmallContent(item, new Size(336, height));
        using var card = JsonDocument.Parse(form.TemplateJson);
        var body = card.RootElement.GetProperty("body");
        Assert.AreEqual(rowCount, body.GetArrayLength());
        var controls = Descendants(card.RootElement)
            .Where(element => element.TryGetProperty("selectAction", out _))
            .ToArray();
        Assert.HasCount(3, controls);
        CollectionAssert.AreEqual(
            MediaActions,
            controls.Select(control => control.GetProperty("selectAction").GetProperty("verb").GetString()).ToArray());
        CollectionAssert.AreEqual(
            MediaActions,
            controls.Select(control => control.GetProperty("selectAction").GetProperty("id").GetString()).ToArray());
        CollectionAssert.AreEqual(
            MediaCommands,
            controls.Select(control => control.GetProperty("selectAction").GetProperty("data").GetProperty("command").GetString()).ToArray());
        CollectionAssert.AreEqual(
            MediaAltTexts,
            controls.Select(control => control.GetProperty("altText").GetString()).ToArray());
        Assert.AreEqual(playHeight, controls[1].GetProperty("height").GetString());
        Assert.IsTrue(!card.RootElement.TryGetProperty("minHeight", out var minimum) || minimum.GetString() == $"{height}px");
    }

    private static (string Json, JsonDocument Card) Expand(string id, int height)
    {
        var item = new SampleDockSamplesPage().GetCommandItem(id) as ListItem;
        Assert.IsNotNull(item);
        Assert.IsNotNull(item.SmallContentProvider);
        var content = (IFormContent)item.SmallContentProvider.GetSmallContent(item, new Size(336, height));
        var json = new AdaptiveCardTemplate(content.TemplateJson).Expand(string.IsNullOrEmpty(content.DataJson) ? "{}" : content.DataJson);
        return (json, JsonDocument.Parse(json));
    }

    private static IEnumerable<JsonElement> Descendants(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            yield return element;
            foreach (var property in element.EnumerateObject())
            {
                foreach (var child in Descendants(property.Value))
                {
                    yield return child;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                foreach (var child in Descendants(item))
                {
                    yield return child;
                }
            }
        }
    }

    private static IEnumerable<string> Texts(JsonElement element) =>
        Descendants(element)
            .Where(child => child.TryGetProperty("type", out var type) && type.GetString() is "TextBlock" or "TextRun")
            .Select(child => child.GetProperty("text").GetString() ?? string.Empty);

    private static IEnumerable<string> Svgs(string json)
    {
        using var card = JsonDocument.Parse(json);
        return Descendants(card.RootElement)
            .SelectMany(element => element.EnumerateObject())
            .Where(property => property.Value.ValueKind == JsonValueKind.String && property.Value.GetString()!.StartsWith(SvgPrefix, StringComparison.Ordinal))
            .Select(property => Encoding.UTF8.GetString(Convert.FromBase64String(property.Value.GetString()![SvgPrefix.Length..])))
            .ToArray();
    }

    private static int Pixels(JsonElement size) => int.Parse(size.GetString()!.TrimEnd('p', 'x'), CultureInfo.InvariantCulture);
}
