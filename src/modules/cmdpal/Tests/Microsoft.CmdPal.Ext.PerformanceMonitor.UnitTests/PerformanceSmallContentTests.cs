// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using CoreWidgetProvider.Widgets.Enums;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Microsoft.CmdPal.Ext.PerformanceMonitor.UnitTests;

[TestClass]
public partial class PerformanceSmallContentTests
{
    [TestMethod]
    [DataRow("Cpu", 1, 1)]
    [DataRow("NetworkSpeed", 1, 2)]
    [DataRow("Disk", 1, 3)]
    [DataRow("", 2, 2)]
    public void SmallContent_BandsAndMetricItemsExposeTheirProviders(string metricName, int contentCount, int itemCount)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"PerformanceSmallContentTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var settings = new SettingsManager(Path.Combine(directory, "settings.json"));
            PerformanceMetricKind? metric = metricName.Length == 0 ? null : Enum.Parse<PerformanceMetricKind>(metricName);
            using var page = new PerformanceWidgetsPage(settings, isBandPage: true, singleMetric: metric);
            var band = new ListItem(page) { SmallContentProvider = page };
            var size = new Size(336, 100);
            var content = band.SmallContentProvider.GetSmallContent(band, size);
            Assert.IsInstanceOfType<ITreeContent>(content);
            var children = ((ITreeContent)content).GetChildren();
            Assert.HasCount(contentCount, children);
            Assert.IsTrue(children.All(child => child is IFormContent));

            var items = page.GetItems();
            Assert.HasCount(itemCount, items);
            foreach (var item in items)
            {
                var properties = ((IExtendedAttributesProvider)item).GetProperties();
                Assert.IsNotNull(properties);
                var provider = properties[WellKnownExtensionAttributes.SmallContentProvider] as ISmallContentProvider;
                Assert.IsNotNull(provider);
                Assert.IsInstanceOfType<IFormContent>(provider.GetSmallContent(item, size));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void PropChanged_ActivatesUntilLastSubscriptionIsRemoved()
    {
        var widget = new TrackingWidget();
        var content = new PerformanceSmallContent(widget, new Size(360, 180));
        var updates = 0;
        TypedEventHandler<object, IPropChangedEventArgs> handler = (_, args) =>
        {
            Assert.AreEqual(nameof(IFormContent.DataJson), args.PropertyName);
            updates++;
        };
        content.PropChanged -= handler;
        Assert.AreEqual(0, widget.Activations);

        content.PropChanged += handler;
        content.PropChanged += handler;
        widget.UpdateWidget();
        content.PropChanged -= handler;
        Assert.AreEqual(1, widget.Activations);
        Assert.AreEqual(0, widget.Deactivations);
        Assert.AreEqual(2, updates);

        content.PropChanged -= handler;
        content.PropChanged -= handler;
        widget.UpdateWidget();
        Assert.AreEqual(1, widget.Deactivations);
        Assert.AreEqual(2, updates);
    }

    [TestMethod]
    public void PropChanged_DockAndTrayShareTheWidgetWithoutPrematurelyStoppingIt()
    {
        var widget = new TrackingWidget();
        var first = new PerformanceSmallContent(widget, new Size(360, 180));
        var second = new PerformanceSmallContent(widget, new Size(360, 180));
        TypedEventHandler<object, IPropChangedEventArgs> handler = (_, _) => { };
        widget.PushActivate();
        first.PropChanged += handler;
        second.PropChanged += handler;
        first.PropChanged -= handler;
        second.PropChanged -= handler;
        Assert.AreEqual(1, widget.Activations);
        Assert.AreEqual(0, widget.Deactivations);

        widget.PopActivate();
        Assert.AreEqual(1, widget.Deactivations);
    }

    [TestMethod]
    [DataRow(49, 1, "24px")]
    [DataRow(64, 1, "24px")]
    [DataRow(79, 1, "24px")]
    [DataRow(80, 2, "46px")]
    [DataRow(100, 2, "46px")]
    public void Template_AdaptsToAdvisoryHeightWithoutChangingTrayLayout(int height, int valueLines, string graphHeight)
    {
        var content = new PerformanceSmallContent(new TrackingWidget(), new Size(336, height));
        using var card = JsonDocument.Parse(content.TemplateJson);
        var columns = card.RootElement.GetProperty("body")[0].GetProperty("columns");
        var text = columns[0].GetProperty("items");
        var value = height < 80 ? text[0] : text[1];
        Assert.AreEqual(valueLines, value.GetProperty("maxLines").GetInt32());
        Assert.AreEqual(graphHeight, columns[1].GetProperty("items")[0].GetProperty("height").GetString());
        Assert.IsTrue(value.GetProperty("text").GetString()!.Contains("${value}", StringComparison.Ordinal));
        Assert.IsTrue(text.EnumerateArray().Any(item => item.GetProperty("text").GetString()!.Contains("${error}", StringComparison.Ordinal)));
        Assert.IsTrue(height >= 80 || !value.TryGetProperty("wrap", out var wrap) || !wrap.GetBoolean());
    }

    [TestMethod]
    [DataRow(40, "60px")]
    [DataRow(200, "92px")]
    [DataRow(336, "160px")]
    [DataRow(1000, "160px")]
    public void Template_UsesAdvisoryWidthWithinCompactBounds(int width, string expectedWidth)
    {
        var content = new PerformanceSmallContent(new TrackingWidget(), new Size(width, 100));
        using var card = JsonDocument.Parse(content.TemplateJson);
        var columns = card.RootElement.GetProperty("body")[0].GetProperty("columns");
        var image = columns[1].GetProperty("items")[0];

        Assert.AreEqual("${hasGraph}", columns[1].GetProperty("$when").GetString());
        Assert.AreEqual("${value}", columns[0].GetProperty("items")[1].GetProperty("text").GetString());
        foreach (var text in columns[0].GetProperty("items").EnumerateArray().Skip(1).Take(2))
        {
            Assert.IsTrue(text.GetProperty("wrap").GetBoolean());
            Assert.AreEqual(2, text.GetProperty("maxLines").GetInt32());
        }

        Assert.AreEqual(expectedWidth, image.GetProperty("width").GetString());
        Assert.AreEqual("46px", image.GetProperty("height").GetString());
        Assert.AreEqual(CommandResultKind.KeepOpen, content.SubmitForm("{}", "{}").Kind);
    }

    private sealed partial class TrackingWidget : WidgetPage
    {
        public int Activations { get; private set; }

        public int Deactivations { get; private set; }

        protected override void LoadContentData()
        {
        }

        protected override string GetTemplatePath(WidgetPageState page) => string.Empty;

        protected override void OnActivated() => Activations++;

        protected override void OnDeactivated() => Deactivations++;
    }
}
