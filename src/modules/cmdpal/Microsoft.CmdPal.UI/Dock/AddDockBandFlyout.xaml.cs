// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Helpers;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.CmdPal.UI.Dock;

public sealed partial class AddDockBandFlyout : Flyout
{
    public event EventHandler<TopLevelViewModel>? BandSelected;

    public AddDockBandFlyout()
    {
        InitializeComponent();
    }

    internal static AddDockBandFlyout CreateForDock2Go(
        TopLevelCommandManager commands,
        Func<IEnumerable<DockBandSettings>> getPins,
        Action<TopLevelViewModel> addBand)
    {
        var flyout = new AddDockBandFlyout();
        flyout.Opening += (_, _) =>
        {
            var pinned = getPins().Select(pin => (pin.ProviderId, pin.CommandId)).ToHashSet();
            var bands = commands.GetDockBandsSnapshot()
                .Where(band => !string.IsNullOrEmpty(band.Id) && !pinned.Contains((band.CommandProviderId, band.Id)))
                .DistinctBy(band => (band.CommandProviderId, band.Id))
                .OrderBy(band => band.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            flyout.SetAvailableBands(bands, ResourceLoaderInstance.GetString("Dock2Go_PinInstruction"));
        };
        flyout.BandSelected += (_, band) => addBand(band);
        return flyout;
    }

    internal void SetAvailableBands(IReadOnlyList<TopLevelViewModel> bands, string? instructions = null)
    {
        AddBandListView.ItemsSource = bands;
        NoAvailableBandsText.Visibility = bands.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AddBandListView.Visibility = bands.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (instructions is not null)
        {
            Instructions.Text = instructions;
        }
    }

    private void BandList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.Item is TopLevelViewModel band)
        {
            AutomationProperties.SetName(args.ItemContainer, band.Title);
        }
    }

    private void BandList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TopLevelViewModel band)
        {
            BandSelected?.Invoke(this, band);
            Hide();
        }
    }
}
