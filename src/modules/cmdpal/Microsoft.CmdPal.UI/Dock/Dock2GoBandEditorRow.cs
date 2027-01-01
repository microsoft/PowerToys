// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Dock;

public sealed partial class Dock2GoBandEditorRow : ObservableObject
{
    private bool _canMoveUp;
    private bool _canMoveDown;

    public DockBandSettings Band { get; private set; }

    public bool CanShowSubtitles { get; init; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTitlesName), nameof(ShowSubtitlesName), nameof(MoveUpName), nameof(MoveDownName), nameof(UnpinName))]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IconInfoViewModel? Icon { get; private set; }

    [ObservableProperty]
    public partial bool IsUnavailable { get; private set; }

    public bool? ShowTitles
    {
        get => Band.ResolveShowTitles(defaultValue: true);
        set => Band = Band with { ShowTitles = value };
    }

    public bool? ShowSubtitles
    {
        get => Band.ResolveShowSubtitles(defaultValue: true);
        set => Band = Band with { ShowSubtitles = value };
    }

    public bool CanMoveUp
    {
        get => _canMoveUp;
        internal set => SetProperty(ref _canMoveUp, value);
    }

    public bool CanMoveDown
    {
        get => _canMoveDown;
        internal set => SetProperty(ref _canMoveDown, value);
    }

    public string ShowTitlesName => FormatActionName("Dock2Go_Edit_ShowTitlesFor");

    public string ShowSubtitlesName => FormatActionName("Dock2Go_Edit_ShowSubtitlesFor");

    public string MoveUpName => FormatActionName("Dock2Go_Edit_MoveUp");

    public string MoveDownName => FormatActionName("Dock2Go_Edit_MoveDown");

    public string UnpinName => FormatActionName("Dock2Go_Edit_Unpin");

    internal Dock2GoBandEditorRow(DockBandSettings band, TopLevelViewModel? source, bool isLoading = false)
    {
        Band = band;
        SetSource(source, isLoading);
    }

    internal void SetSource(TopLevelViewModel? source, bool isLoading = false)
    {
        var fallback = RS_.GetString(isLoading ? "Dock2Go_Edit_LoadingBand" : "Dock2Go_Edit_UnavailableBand");
        Title = Dock2GoBandDisplayName.Resolve(source?.Title, Band.CommandId, fallback);
        Icon = source?.IconViewModel;
        IsUnavailable = source is null && !isLoading;
    }

    public override string ToString()
    {
        return Title;
    }

    private string FormatActionName(string resource)
    {
        return string.Format(CultureInfo.CurrentCulture, RS_.GetString(resource), Title);
    }
}
