// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Controls;
using Microsoft.CmdPal.UI.Dock;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public class DockPreviewSnapshotTests
{
    [DataTestMethod]
    [DataRow(DockSide.Top, DockSize.Default, 0d, 0d, 1920d, 38d)]
    [DataRow(DockSide.Bottom, DockSize.Compact, 0d, 1056d, 1920d, 24d)]
    [DataRow(DockSide.Left, DockSize.Compact, 0d, 0d, 86d, 1080d)]
    [DataRow(DockSide.Right, DockSize.Compact, 1834d, 0d, 86d, 1080d)]
    public void SnapshotLayoutAnchorsCrossAxisToTheConfiguredEdge(
        DockSide side,
        DockSize configuredSize,
        double expectedLeft,
        double expectedTop,
        double expectedWidth,
        double expectedHeight)
    {
        var effectiveSize = DockGeometry.GetEffectiveSize(configuredSize, side);
        var snapshot = CreateSnapshot(
            side,
            configuredSize,
            effectiveSize,
            DockPreviewFidelity.NoRuntimeWindow,
            0,
            0,
            0,
            0);

        var layout = DockPreviewLayout.FromSnapshot(snapshot);

        Assert.AreEqual(expectedLeft, layout.Left);
        Assert.AreEqual(expectedTop, layout.Top);
        Assert.AreEqual(expectedWidth, layout.Width);
        Assert.AreEqual(expectedHeight, layout.Height);
    }

    [TestMethod]
    public void RuntimeSnapshotPreservesMeasuredWindowAndSeparateGroupModel()
    {
        var start = new[]
        {
            CreateBand("home", 1, Orientation.Horizontal),
            CreateBand("winget", 1, Orientation.Horizontal),
        };
        var center = new[]
        {
            CreateBand("lifecycle", 1, Orientation.Horizontal),
            CreateBand("weather", 1, Orientation.Horizontal),
        };
        var end = new[]
        {
            CreateBand("performance", 1, Orientation.Horizontal),
            CreateBand("network", 1, Orientation.Horizontal),
            CreateBand("time", 1, Orientation.Horizontal),
        };
        var snapshot = new DockPreviewSnapshot(
            "monitor",
            "Display 1",
            1,
            DockPreviewFidelity.Runtime,
            DockSide.Top,
            DockSize.Default,
            DockSize.Default,
            3840,
            2160,
            0,
            0,
            3840,
            38,
            start,
            center,
            end);

        var layout = DockPreviewLayout.FromSnapshot(snapshot);

        Assert.IsTrue(snapshot.IsRuntimeExact);
        Assert.AreEqual(3, snapshot.IslandCount);
        Assert.AreEqual(2, snapshot.StartBandCount);
        Assert.AreEqual(2, snapshot.CenterBandCount);
        Assert.AreEqual(3, snapshot.EndBandCount);
        Assert.AreEqual(7, snapshot.ItemCount);
        Assert.AreEqual(3840, layout.Width);
        Assert.AreEqual(38, layout.Height);
        Assert.AreEqual(0, layout.Left);
        Assert.AreEqual(0, layout.Top);
    }

    [DataTestMethod]
    [DataRow(DockSide.Top, DockSize.Default, 900d, 180d, 0d, 0d, 900d, 38d)]
    [DataRow(DockSide.Bottom, DockSize.Compact, 900d, 180d, 0d, 156d, 900d, 24d)]
    [DataRow(DockSide.Left, DockSize.Default, 900d, 420d, 0d, 0d, 86d, 420d)]
    [DataRow(DockSide.Right, DockSize.Compact, 900d, 420d, 814d, 0d, 86d, 420d)]
    public void EdgeOverviewPreservesCrossAxisAndCompressesOnlyLongAxis(
        DockSide side,
        DockSize configuredSize,
        double availableWidth,
        double availableHeight,
        double expectedLeft,
        double expectedTop,
        double expectedWidth,
        double expectedHeight)
    {
        var effectiveSize = DockGeometry.GetEffectiveSize(configuredSize, side);
        var snapshot = CreateSnapshot(
            side,
            configuredSize,
            effectiveSize,
            DockPreviewFidelity.NoRuntimeWindow,
            0,
            0,
            0,
            0);

        var overview = DockPreviewOverviewLayout.FromSnapshot(
            snapshot,
            availableWidth,
            availableHeight);

        Assert.AreEqual(expectedLeft, overview.Left);
        Assert.AreEqual(expectedTop, overview.Top);
        Assert.AreEqual(expectedWidth, overview.Width);
        Assert.AreEqual(expectedHeight, overview.Height);
        Assert.IsTrue(overview.IsLongAxisCompressed);
    }

    [TestMethod]
    public void EdgeOverviewDoesNotStretchTheRuntimeLongAxis()
    {
        var snapshot = CreateSnapshot(
            DockSide.Top,
            DockSize.Default,
            DockSize.Default,
            DockPreviewFidelity.Runtime,
            0,
            0,
            800,
            38);

        var overview = DockPreviewOverviewLayout.FromSnapshot(snapshot, 1000, 180);

        Assert.AreEqual(800, overview.Width);
        Assert.AreEqual(38, overview.Height);
        Assert.IsFalse(overview.IsLongAxisCompressed);
    }

    [DataTestMethod]
    [DataRow(true, null, null, true, true)]
    [DataRow(false, null, null, false, false)]
    [DataRow(false, true, null, true, false)]
    [DataRow(true, false, true, false, true)]
    public void SettingsPreviewUsesCachedLabelsAndRespectsBandOverrides(
        bool showLabels,
        bool? showTitles,
        bool? showSubtitles,
        bool expectedTitle,
        bool expectedSubtitle)
    {
        var band = new DockBandSettings
        {
            CommandId = "com.example.network",
            ProviderId = "com.example",
            ShowTitles = showTitles,
            ShowSubtitles = showSubtitles,
        };
        var icon = new IconInfoViewModel(null);

        var item = ThemeBuilderDockPreviewItem.FromSettings(
            band, showLabels, "\uE968", "Unavailable", "Network", "Ethernet", icon);

        Assert.AreSame(icon, item.Icon);
        Assert.AreEqual(expectedTitle, item.ShowTitle);
        Assert.AreEqual(expectedSubtitle, item.ShowSubtitle);
        Assert.AreEqual(expectedTitle ? "Network" : string.Empty, item.Title);
        Assert.AreEqual(expectedSubtitle ? "Ethernet" : string.Empty, item.Subtitle);
        Assert.AreEqual("Network\nEthernet", item.Tooltip);
        Assert.AreEqual(item.Tooltip, item.AutomationName);
    }

    [DataTestMethod]
    [DataRow(null, null)]
    [DataRow(" ", "")]
    [DataRow("com.example.network", "com.example")]
    public void SettingsPreviewKeepsUnknownCommandsIconOnlyWithAnAccessibleName(string? title, string? subtitle)
    {
        var band = new DockBandSettings { CommandId = "com.example.network", ProviderId = "com.example" };

        var item = ThemeBuilderDockPreviewItem.FromSettings(
            band, true, "\uE968", "Command unavailable", title, subtitle, null);

        Assert.IsFalse(item.ShowTitle);
        Assert.IsFalse(item.ShowSubtitle);
        Assert.AreEqual(string.Empty, item.Title);
        Assert.AreEqual(string.Empty, item.Subtitle);
        Assert.AreEqual("\uE968", item.Glyph);
        Assert.AreEqual("Command unavailable", item.AutomationName);
        Assert.AreEqual(item.AutomationName, item.Tooltip);
    }

    [TestMethod]
    public void PreviewItemPreservesRuntimeDockVisualMetadata()
    {
        var icon = new IconInfoViewModel(null);
        var labelWidthConstraints = new DockLabelWidthConstraints(
            null,
            null,
            new DockLabelLength(12, true),
            new DockLabelLength(8, true));
        var item = new ThemeBuilderDockPreviewItem(
            "Network",
            "42 MB/s",
            true,
            true,
            "\uE968",
            "network/0",
            icon,
            labelWidthConstraints,
            true,
            true,
            "Network\n42 MB/s");

        Assert.AreSame(icon, item.Icon);
        Assert.AreSame(labelWidthConstraints, item.LabelWidthConstraints);
        Assert.IsTrue(item.UseTabularDigits);
        Assert.IsTrue(item.UseTrailingLabelAlignment);
        Assert.AreEqual("Network\n42 MB/s", item.Tooltip);
        Assert.AreEqual("\uE968", item.Glyph);
    }

    private static DockPreviewSnapshot CreateSnapshot(
        DockSide side,
        DockSize configuredSize,
        DockSize effectiveSize,
        DockPreviewFidelity fidelity,
        double windowLeft,
        double windowTop,
        double windowWidth,
        double windowHeight)
    {
        return new(
            "monitor",
            "Display 1",
            fidelity == DockPreviewFidelity.Runtime ? 1 : 0,
            fidelity,
            side,
            configuredSize,
            effectiveSize,
            1920,
            1080,
            windowLeft,
            windowTop,
            windowWidth,
            windowHeight,
            [],
            [],
            []);
    }

    private static ThemeBuilderDockPreviewBand CreateBand(
        string commandId,
        int itemCount,
        Orientation orientation)
    {
        var items = Enumerable.Range(0, itemCount)
            .Select(index => new ThemeBuilderDockPreviewItem(
                $"{commandId}-{index}",
                commandId,
                true,
                true,
                "\uE721",
                $"{commandId}/{index}"))
            .ToArray();

        return new(commandId, items, orientation, "\uE721");
    }
}
