// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using Microsoft.CmdPal.UI.ViewModels.Settings;

namespace Microsoft.CmdPal.UI.ViewModels.Dock;

internal sealed class Dock2GoEditSession(ImmutableList<DockBandSettings> original, bool useTrayPins = false)
{
    internal ImmutableList<DockBandSettings> Original { get; } = original;

    internal ImmutableList<DockBandSettings> Pins { get; private set; } = original;

    internal bool UseTrayPins { get; } = useTrayPins;

    internal bool SetPin(PinnedCommandSettings band, bool pin)
    {
        return UpdatePins(SettingsModel.UpdateDock2GoPin(Pins, band, pin));
    }

    internal bool MoveBand(PinnedCommandSettings source, PinnedCommandSettings target, bool after)
    {
        return UpdatePins(SettingsModel.MoveDock2GoBand(Pins, source, target, after));
    }

    internal bool SetLabels(PinnedCommandSettings band, bool? showTitles, bool? showSubtitles)
    {
        var index = Pins.FindIndex(pin => SettingsModel.GetBandKey(pin) == (band.ProviderId, band.CommandId));
        if (index < 0)
        {
            return false;
        }

        var current = Pins[index];
        var updated = current with
        {
            ShowTitles = showTitles ?? current.ShowTitles,
            ShowSubtitles = showSubtitles ?? current.ShowSubtitles,
        };
        return updated != current && UpdatePins(Pins.SetItem(index, updated));
    }

    private bool UpdatePins(ImmutableList<DockBandSettings> pins)
    {
        if (ReferenceEquals(Pins, pins))
        {
            return false;
        }

        Pins = pins;
        return true;
    }
}
