// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using Microsoft.CmdPal.UI.ViewModels.Dock;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.ViewModels.UnitTests;

[TestClass]
public sealed class Dock2GoSettingsTests
{
    [TestMethod]
    public void InPlaceEditsKeepABandDraftUntilSave()
    {
        var first = new DockBandSettings { ProviderId = "provider", CommandId = "first" };
        var second = first with { CommandId = "second" };
        var added = first with { CommandId = "added" };
        var settings = new SettingsModel { Dock2GoPins = [first, second] };
        var draft = new Dock2GoEditSession(settings.Dock2GoPins);
        var firstPin = new PinnedCommandSettings(first.ProviderId, first.CommandId);
        var secondPin = new PinnedCommandSettings(second.ProviderId, second.CommandId);
        var addedPin = new PinnedCommandSettings(added.ProviderId, added.CommandId);

        Assert.IsTrue(draft.SetPin(addedPin, pin: true));
        Assert.IsTrue(draft.MoveBand(addedPin, firstPin, after: false));
        Assert.IsTrue(draft.SetLabels(addedPin, showTitles: false, showSubtitles: null));
        Assert.IsTrue(draft.SetPin(secondPin, pin: false));
        Assert.IsFalse(draft.SetPin(secondPin, pin: false));

        CollectionAssert.AreEqual(new[] { first, second }, settings.Dock2GoPins.ToArray());
        Assert.AreSame(settings.Dock2GoPins, draft.Original);

        var saved = settings.WithDock2GoBandEdits(draft.Original, draft.Pins);
        CollectionAssert.AreEqual(new[] { added with { ShowTitles = false }, first }, saved.Dock2GoPins.ToArray());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TrayMenuChangesRefreshDock2GoWithEitherPinSource(bool useTrayPins)
    {
        var settings = new SettingsModel
        {
            EnableDock2Go = true,
            UseTrayPinsForDock2Go = useTrayPins,
            TrayIconClickAction = TrayIconClickAction.OpenQuickActions,
        };
        var pin = new PinnedCommandSettings("provider", "command");
        var pinned = settings with { TrayPalette = settings.TrayPalette.Pin(pin) };
        var hidden = settings with { TrayIconClickAction = TrayIconClickAction.OpenCommandPalette };

        Assert.IsTrue(pinned.HasDock2GoChanges(settings));
        Assert.IsTrue(pinned.WithoutTrayPin(pin).HasDock2GoChanges(pinned));
        Assert.IsTrue(hidden.HasDock2GoChanges(settings));
        Assert.IsFalse(settings.HasDock2GoChanges(settings));
    }

    [TestMethod]
    public void DisabledDock2GoIgnoresTrayMenuChanges()
    {
        var settings = new SettingsModel { EnableDock2Go = false };
        var pinned = settings with { TrayPalette = settings.TrayPalette.Pin(new("provider", "command")) };

        Assert.IsTrue(pinned.HasTrayMenuChanges(settings));
        Assert.IsFalse(pinned.HasDock2GoChanges(settings));
    }

    [TestMethod]
    public void ExistingSettings_StartWithAnEmptyDock2Go()
    {
        var settings = JsonSerializer.Deserialize("{}", JsonSerializationContext.Default.SettingsModel)!;

        Assert.IsFalse(settings.EnableDock2Go);
        Assert.IsFalse(settings.UseTrayPinsForDock2Go);
        Assert.IsEmpty(settings.Dock2GoTrayBandLabels);
        Assert.AreEqual(DockSize.Default, settings.Dock2GoSize);
        Assert.IsFalse(settings.Dock2GoStackFromRight);
        Assert.AreEqual(0, settings.Dock2GoPins.Count);
    }

    [TestMethod]
    public void SharingUsesTrayPinsForDock2Go()
    {
        var first = new PinnedCommandSettings("provider", "first");
        var second = new PinnedCommandSettings("provider", "second");
        var other = new PinnedCommandSettings("provider", "private");
        var settings = new SettingsModel { TrayPalette = new() { Commands = [first, second] } }.WithDock2GoPin(other, pin: true);
        Assert.IsTrue(settings.IsDock2GoPinned(other));

        var shared = settings with
        {
            UseTrayPinsForDock2Go = true,
            TrayPalette = settings.TrayPalette.Reorder([second, first]),
        };
        CollectionAssert.AreEqual(new[] { second.CommandId, first.CommandId }, shared.GetActiveDock2GoPins().Select(pin => pin.CommandId).ToArray());
        Assert.IsFalse(shared.IsDock2GoPinned(other));

        var draft = new Dock2GoEditSession(shared.GetActiveDock2GoPins(), useTrayPins: true);
        Assert.IsTrue(draft.MoveBand(first, second, after: false));
        Assert.IsTrue(draft.SetLabels(second, showTitles: false, showSubtitles: null));
        CollectionAssert.AreEqual(new[] { second, first }, shared.TrayPalette.Commands);
        var separateWhileEditing = shared with { UseTrayPinsForDock2Go = false };
        var saved = separateWhileEditing.WithDock2GoBandEdits(draft.Original, draft.Pins, draft.UseTrayPins);
        CollectionAssert.AreEqual(new[] { first, second }, saved.TrayPalette.Commands);
        Assert.AreEqual(other.CommandId, saved.GetActiveDock2GoPins().Single().CommandId);

        var json = JsonSerializer.Serialize(saved with { UseTrayPinsForDock2Go = true }, JsonSerializationContext.Default.SettingsModel);
        var restored = JsonSerializer.Deserialize(json, JsonSerializationContext.Default.SettingsModel)!;
        Assert.IsTrue(restored.UseTrayPinsForDock2Go);
        Assert.IsFalse(restored.GetActiveDock2GoPins()[1].ResolveShowTitles(defaultValue: true));
        var added = restored.WithDock2GoPin(other, pin: true);
        CollectionAssert.AreEqual(new[] { first, second, other }, added.TrayPalette.Commands);

        var unpinned = added.WithoutTrayPin(second);
        Assert.IsFalse(unpinned.IsDock2GoPinned(second));
        Assert.IsEmpty(unpinned.Dock2GoTrayBandLabels);

        var separate = unpinned with { UseTrayPinsForDock2Go = false };
        Assert.AreEqual(other.CommandId, separate.GetActiveDock2GoPins().Single().CommandId);
        CollectionAssert.AreEqual(new[] { first, other }, separate.TrayPalette.Commands);
    }

    [TestMethod]
    public void SharedBandLabelsAreSavedOutsideTraySettings()
    {
        var pin = new PinnedCommandSettings("provider", "command");
        var settings = new SettingsModel { UseTrayPinsForDock2Go = true, TrayPalette = new() { Commands = [pin] } };
        var original = settings.GetActiveDock2GoPins();

        var saved = settings.WithDock2GoBandEdits(original, [original.Single() with { ShowSubtitles = false }], useTrayPins: true);

        Assert.AreSame(settings.TrayPalette, saved.TrayPalette);
        Assert.IsEmpty(saved.Dock2GoPins);
        var json = JsonSerializer.Serialize(saved, JsonSerializationContext.Default.SettingsModel);
        using var document = JsonDocument.Parse(json);
        var tray = document.RootElement.GetProperty(nameof(SettingsModel.TrayPalette));
        Assert.IsFalse(tray.EnumerateObject().Any(property => property.Name.StartsWith("Dock2Go", System.StringComparison.Ordinal)));
        var restored = JsonSerializer.Deserialize(json, JsonSerializationContext.Default.SettingsModel)!;
        Assert.IsFalse(restored.GetActiveDock2GoPins().Single().ResolveShowSubtitles(defaultValue: true));

        var unpinned = restored.WithDock2GoPin(pin, pin: false);
        Assert.IsEmpty(unpinned.TrayPalette.Commands);
        Assert.IsEmpty(unpinned.Dock2GoTrayBandLabels);
    }

    [TestMethod]
    public void ExistingPins_DefaultToShowingTitlesAndSubtitles()
    {
        const string json = """{"Dock2GoPins":[{"ProviderId":"provider","CommandId":"command"}]}""";
        var settings = JsonSerializer.Deserialize(json, JsonSerializationContext.Default.SettingsModel)!;

        var band = settings.Dock2GoPins.Single();
        Assert.AreEqual("provider", band.ProviderId);
        Assert.AreEqual("command", band.CommandId);
        Assert.IsTrue(band.ResolveShowTitles(defaultValue: true));
        Assert.IsTrue(band.ResolveShowSubtitles(defaultValue: true));
    }

    [TestMethod]
    public void PinsRoundTripIndependentlyOfDesktopDockAndMonitorPins()
    {
        var pin = new PinnedCommandSettings("provider", "command");
        var band = new DockBandSettings { ProviderId = pin.ProviderId, CommandId = pin.CommandId };
        var desktopDock = new DockSettings
        {
            StartBands = [band],
            MonitorConfigs = [new DockMonitorConfig { MonitorDeviceId = "display", IsCustomized = true, StartBands = [band] }],
        };
        var settings = new SettingsModel { EnableDock2Go = true, Dock2GoSize = DockSize.Compact, Dock2GoStackFromRight = true, DockSettings = desktopDock };

        var pinned = settings.WithDock2GoPin(pin, pin: true);
        var json = JsonSerializer.Serialize(pinned, JsonSerializationContext.Default.SettingsModel);
        var restored = JsonSerializer.Deserialize(json, JsonSerializationContext.Default.SettingsModel)!;

        Assert.IsFalse(restored.EnableDock);
        Assert.IsTrue(restored.EnableDock2Go);
        Assert.AreEqual(DockSize.Compact, restored.Dock2GoSize);
        Assert.AreEqual(DockSize.Default, restored.DockSettings.DockSize);
        Assert.IsTrue(restored.Dock2GoStackFromRight);
        Assert.AreEqual(band, restored.Dock2GoPins.Single());
        var unpinned = restored.WithDock2GoPin(pin, pin: false);
        Assert.AreEqual(0, unpinned.Dock2GoPins.Count);
        Assert.AreEqual(desktopDock, unpinned.DockSettings);
    }

    [TestMethod]
    public void PinsKeepTheirOrderAndUseBothProviderAndCommandIds()
    {
        var first = new PinnedCommandSettings("first-provider", "same-command");
        var second = new PinnedCommandSettings("second-provider", "same-command");

        var settings = new SettingsModel().WithDock2GoPin(first, pin: true).WithDock2GoPin(second, pin: true);

        CollectionAssert.AreEqual(new[] { first.ProviderId, second.ProviderId }, settings.Dock2GoPins.Select(band => band.ProviderId).ToArray());
        Assert.AreSame(settings, settings.WithDock2GoPin(first, pin: true));
        Assert.IsTrue(settings.IsDock2GoPinned(first));
        Assert.AreEqual(second.ProviderId, settings.WithDock2GoPin(first, pin: false).Dock2GoPins.Single().ProviderId);
    }

    [TestMethod]
    public void MovingABandKeepsItsLabelsAndTheOrderOfOtherPins()
    {
        var first = new DockBandSettings { ProviderId = "first", CommandId = "shared", ShowTitles = false };
        var second = new DockBandSettings { ProviderId = "second", CommandId = "shared", ShowSubtitles = false };
        var unavailable = new DockBandSettings { ProviderId = "unavailable", CommandId = "command" };
        var dock = new DockSettings { StartBands = [first, second] };
        var settings = new SettingsModel { Dock2GoPins = [first, unavailable, second], DockSettings = dock };
        var source = new PinnedCommandSettings(first.ProviderId, first.CommandId);
        var target = new PinnedCommandSettings(second.ProviderId, second.CommandId);

        var movedAfter = settings.WithDock2GoBandMoved(source, target, after: true);
        var movedBefore = movedAfter.WithDock2GoBandMoved(source, target, after: false);

        CollectionAssert.AreEqual(new[] { unavailable, second, first }, movedAfter.Dock2GoPins.ToArray());
        CollectionAssert.AreEqual(new[] { unavailable, first, second }, movedBefore.Dock2GoPins.ToArray());
        Assert.AreSame(dock, movedAfter.DockSettings);
    }

    [TestMethod]
    public void MovingABandIgnoresMissingPinsAndNoOpDrops()
    {
        var first = new PinnedCommandSettings("first", "shared");
        var second = new PinnedCommandSettings("second", "shared");
        var missing = new PinnedCommandSettings("missing", "shared");
        var settings = new SettingsModel().WithDock2GoPin(first, pin: true).WithDock2GoPin(second, pin: true);

        Assert.AreSame(settings, settings.WithDock2GoBandMoved(missing, second, after: false));
        Assert.AreSame(settings, settings.WithDock2GoBandMoved(first, missing, after: false));
        Assert.AreSame(settings, settings.WithDock2GoBandMoved(first, first, after: true));
        Assert.AreSame(settings, settings.WithDock2GoBandMoved(first, second, after: false));
        Assert.AreSame(settings, settings.WithDock2GoBandMoved(second, first, after: true));
    }

    [TestMethod]
    public void EditsRoundTripOrderAndLabelsIndependentlyOfDesktopDock()
    {
        var first = new DockBandSettings { ProviderId = "provider", CommandId = "first" };
        var second = first with { CommandId = "second" };
        var desktop = new DockSettings
        {
            StartBands = [first, second],
            MonitorConfigs = [new DockMonitorConfig { MonitorDeviceId = "display", IsCustomized = true, StartBands = [second] }],
        };
        var settings = new SettingsModel { Dock2GoPins = [first, second], DockSettings = desktop };
        ImmutableList<DockBandSettings> edited = [second with { ShowSubtitles = false }, first with { ShowTitles = false }];

        var saved = settings.WithDock2GoBandEdits(settings.Dock2GoPins, edited);
        var json = JsonSerializer.Serialize(saved, JsonSerializationContext.Default.SettingsModel);
        var restored = JsonSerializer.Deserialize(json, JsonSerializationContext.Default.SettingsModel)!;

        CollectionAssert.AreEqual(edited.ToArray(), restored.Dock2GoPins.ToArray());
        Assert.AreEqual(desktop, restored.DockSettings);
        Assert.IsTrue(restored.IsDock2GoPinned(new(first.ProviderId, first.CommandId)));
    }

    [TestMethod]
    public void EditsSaveNewBandsInEditedOrderWithTheirLabels()
    {
        var band = new DockBandSettings { ProviderId = "provider", CommandId = "original" };
        var added = band with { CommandId = "new", ShowTitles = false };
        var settings = new SettingsModel { Dock2GoPins = [band] };

        var saved = settings.WithDock2GoBandEdits(settings.Dock2GoPins, [added, band]);

        CollectionAssert.AreEqual(new[] { added, band }, saved.Dock2GoPins.ToArray());
    }

    [TestMethod]
    public void AppendingABandKeepsTheLatestOrderOfOtherPins()
    {
        var first = new DockBandSettings { ProviderId = "provider", CommandId = "first" };
        var second = first with { CommandId = "second" };
        var external = first with { CommandId = "external" };
        var added = first with { CommandId = "new" };
        var settings = new SettingsModel { Dock2GoPins = [second, first, external] };

        var saved = settings.WithDock2GoBandEdits([first, second], [first, second, added]);

        CollectionAssert.AreEqual(new[] { second, first, external, added }, saved.Dock2GoPins.ToArray());
    }

    [TestMethod]
    public void EditsMergeLabelsWhenTheSameNewBandIsPinnedOutsideTheEditor()
    {
        var band = new DockBandSettings { ProviderId = "provider", CommandId = "new" };
        var settings = new SettingsModel { Dock2GoPins = [band with { ShowTitles = false }] };

        var saved = settings.WithDock2GoBandEdits([], [band with { ShowSubtitles = false }]);

        Assert.AreEqual(band with { ShowTitles = false, ShowSubtitles = false }, saved.Dock2GoPins.Single());
    }

    [TestMethod]
    public void EditsMergeWithPinsAndLabelsChangedWhileTheEditorWasOpen()
    {
        var first = new DockBandSettings { ProviderId = "provider", CommandId = "first" };
        var second = first with { CommandId = "second" };
        var third = first with { CommandId = "third" };
        var fourth = first with { CommandId = "fourth" };
        var added = first with { CommandId = "added" };
        ImmutableList<DockBandSettings> original = [first, second, third, fourth];
        ImmutableList<DockBandSettings> edited = [third, second with { ShowTitles = false }, first];
        var settings = new SettingsModel { Dock2GoPins = [second with { ShowSubtitles = false }, third, fourth, added] };

        var saved = settings.WithDock2GoBandEdits(original, edited);

        CollectionAssert.AreEqual(new[] { third, second with { ShowTitles = false, ShowSubtitles = false }, added }, saved.Dock2GoPins.ToArray());
    }

    [TestMethod]
    public void EditingLabelsKeepsTheLatestBandOrder()
    {
        var first = new DockBandSettings { ProviderId = "provider", CommandId = "first" };
        var second = first with { CommandId = "second" };
        var updatedFirst = first with { ShowTitles = false };
        var settings = new SettingsModel { Dock2GoPins = [second, first] };

        var saved = settings.WithDock2GoBandEdits([first, second], [updatedFirst, second]);

        CollectionAssert.AreEqual(new[] { second, updatedFirst }, saved.Dock2GoPins.ToArray());
    }

    [TestMethod]
    public void ReturningToTheDefaultLabelVisibilityKeepsAnExternalLabelChange()
    {
        var band = new DockBandSettings { ProviderId = "provider", CommandId = "command" };
        var settings = new SettingsModel { Dock2GoPins = [band with { ShowTitles = false }] };

        var saved = settings.WithDock2GoBandEdits([band], [band with { ShowTitles = true }]);

        Assert.AreSame(settings, saved);
    }
}
