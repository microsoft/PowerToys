// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading.Tasks;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToysExtension.Helpers;
using PowerToysExtension.Properties;

namespace Microsoft.CmdPal.Ext.PowerToys.UnitTests;

[TestClass]
public class PowerToysFallbackResultSourceTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ProviderRegistersOnePowerToysFallbackSource(bool useExtensionProvider)
    {
        CommandProvider provider = useExtensionProvider
            ? new PowerToysExtension.PowerToysExtensionCommandsProvider()
            : new PowerToysExtension.PowerToysCommandsProvider();
        var fallbacks = provider.FallbackCommands();

        Assert.IsNotNull(fallbacks);
        Assert.HasCount(1, fallbacks);
        var source = fallbacks[0] as FallbackResultsItem;
        Assert.IsNotNull(source);
        Assert.AreEqual("com.microsoft.powertoys.fallback", source.Id);
        Assert.AreEqual(Resources.PowerToys_DisplayName, source.DisplayTitle);
    }

    [TestMethod]
    [DataRow("Color", true)]
    [DataRow("sample", true)]
    [DataRow("cp", true)]
    [DataRow("co lor", false)]
    [DataRow("sam ple", false)]
    [DataRow("zzzzzzzz", false)]
    [DataRow("", false)]
    [DataRow("   ", false)]
    public async Task QueryPreservesFuzzyTitleAndSubtitleMatching(string query, bool expectedMatch)
    {
        var command = new NoOpCommand { Id = "color-picker", Name = "Open" };
        var source = new PowerToysFallbackResultSource(
            [new ListItem(command) { Title = "Color Picker", Subtitle = "Pick a sample from the screen" }]);

        var fallback = (IFallbackCommandItem3)source;
        var result = await fallback.QueryHandler.QueryAsync(new FallbackQueryArgs(query, "query-id", 1));

        Assert.HasCount(expectedMatch ? 1 : 0, result.Items);
        Assert.AreEqual(query, result.Query);
        Assert.AreEqual("query-id", result.QueryId);
        Assert.IsFalse(result.HasMoreItems);
        Assert.AreEqual("Open", command.Name);
        Assert.IsInstanceOfType<FallbackResultsItem>(source);
        Assert.AreSame(source, fallback.QueryHandler);
    }

    [TestMethod]
    public async Task QueryPreservesCommandAndPresentationWithoutMutatingEarlierSnapshots()
    {
        var command = new NoOpCommand { Id = "color-picker", Name = "Open" };
        var context = new CommandContextItem(new NoOpCommand { Id = "settings", Name = "Settings" });
        var icon = new IconInfo("\uE790");
        var source = new PowerToysFallbackResultSource(
            [new ListItem(command) { Title = "Color Picker", Subtitle = "Pick a color", Icon = icon, MoreCommands = [context] }]);

        var handler = ((IFallbackCommandItem3)source).QueryHandler;
        var first = await handler.QueryAsync(new FallbackQueryArgs("Color", "first", 1));
        var empty = await handler.QueryAsync(new FallbackQueryArgs("zzzzzzzz", "empty", 1));
        var second = await handler.QueryAsync(new FallbackQueryArgs("Picker", "second", 1));

        var item = first.Items[0];
        Assert.AreSame(command, item.Command);
        Assert.AreSame(icon, item.Icon);
        Assert.HasCount(1, item.MoreCommands);
        Assert.AreSame(context, item.MoreCommands[0]);
        Assert.AreEqual("Color Picker", item.Title);
        Assert.AreEqual("Pick a color", item.Subtitle);
        Assert.AreEqual("Open", item.Command.Name);
        Assert.IsEmpty(empty.Items);
        Assert.AreNotSame(item, second.Items[0]);
        Assert.AreEqual("first", first.QueryId);
        Assert.AreEqual("second", second.QueryId);
    }

    [TestMethod]
    public async Task ZeroBudgetReturnsNoMatchingCommand()
    {
        var source = new PowerToysFallbackResultSource(
            [new ListItem(new NoOpCommand { Id = "module" }) { Title = "Module" }]);

        var result = await ((IFallbackCommandItem3)source).QueryHandler.QueryAsync(new FallbackQueryArgs("Module", "id", 0));

        Assert.IsEmpty(result.Items);
        Assert.IsFalse(result.HasMoreItems);
    }

    [TestMethod]
    public async Task QueryAggregatesMatchingCommandsAcrossModules()
    {
        var awake = new NoOpCommand { Id = "awake" };
        var colorPicker = new NoOpCommand { Id = "color-picker" };
        var source = new PowerToysFallbackResultSource(
            [
                new ListItem(awake) { Title = "Awake", Subtitle = "Open settings" },
                new ListItem(colorPicker) { Title = "Color Picker", Subtitle = "Open settings" },
                new ListItem(new NoOpCommand { Id = "other" }) { Title = "Other", Subtitle = "Unrelated" },
            ]);

        var result = await ((IFallbackCommandItem3)source).QueryHandler.QueryAsync(new FallbackQueryArgs("settings", "id", uint.MaxValue));

        Assert.HasCount(2, result.Items);
        Assert.AreSame(awake, result.Items[0].Command);
        Assert.AreSame(colorPicker, result.Items[1].Command);
        Assert.IsFalse(result.HasMoreItems);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task QueryRanksByBestTitleOrSubtitleScore(bool swapTitleAndSubtitle)
    {
        var source = new PowerToysFallbackResultSource(
            [
                new ListItem(new NoOpCommand { Id = "weak" }) { Title = "xColor", Subtitle = "xColor" },
                new ListItem(new NoOpCommand { Id = "medium" })
                {
                    Title = swapTitleAndSubtitle ? "xColor" : "A Color",
                    Subtitle = swapTitleAndSubtitle ? "A Color" : "xColor",
                },
                new ListItem(new NoOpCommand { Id = "strong" })
                {
                    Title = swapTitleAndSubtitle ? "Color" : "xColor",
                    Subtitle = swapTitleAndSubtitle ? "xColor" : "Color",
                },
            ]);

        var result = await ((IFallbackCommandItem3)source).QueryHandler.QueryAsync(new FallbackQueryArgs("Color", "id", uint.MaxValue));

        Assert.HasCount(3, result.Items);
        Assert.AreEqual("strong", result.Items[0].Command.Id);
        Assert.AreEqual("medium", result.Items[1].Command.Id);
        Assert.AreEqual("weak", result.Items[2].Command.Id);
    }

    [TestMethod]
    public async Task LoadMorePreservesAllMatchesAndEarlierQuerySnapshots()
    {
        var source = new PowerToysFallbackResultSource(
            [
                new ListItem(new NoOpCommand { Id = "awake-status" }) { Title = "Awake: Current status" },
                new ListItem(new NoOpCommand { Id = "awake-off" }) { Title = "Awake off" },
                new ListItem(new NoOpCommand { Id = "awake-settings" }) { Title = "Awake" },
            ]);
        var handler = ((IFallbackCommandItem3)source).QueryHandler;

        var first = await handler.QueryAsync(new FallbackQueryArgs("Awake", "first", 1));
        var empty = await handler.QueryAsync(new FallbackQueryArgs("zzzzzzzz", "empty", 1));
        var unchanged = await first.LoadMoreItemsAsync(0);
        var second = await unchanged.LoadMoreItemsAsync(1);
        ((IDisposable)first).Dispose();
        var last = await second.LoadMoreItemsAsync(uint.MaxValue);

        Assert.HasCount(1, first.Items);
        Assert.HasCount(1, unchanged.Items);
        Assert.HasCount(2, second.Items);
        Assert.HasCount(3, last.Items);
        Assert.IsTrue(first.HasMoreItems);
        Assert.IsTrue(unchanged.HasMoreItems);
        Assert.IsTrue(second.HasMoreItems);
        Assert.IsFalse(last.HasMoreItems);
        Assert.AreSame(first.Items[0], last.Items[0]);
        Assert.AreEqual("awake-status", last.Items[0].Command.Id);
        Assert.AreEqual("awake-off", last.Items[1].Command.Id);
        Assert.AreEqual("awake-settings", last.Items[2].Command.Id);
        Assert.AreEqual("Awake", last.Query);
        Assert.AreEqual("first", last.QueryId);
        Assert.IsEmpty(empty.Items);
    }
}
