// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Globalization;
using System.Text;
using Microsoft.CmdPal.UI.Messages;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Settings;

public sealed partial class AppearancePage
{
    private const int SearchThreshold = 9;
    private static readonly CompositeFormat _sourcesFormat = CompositeFormat.Parse(Label("Sources"));
    private static readonly CompositeFormat _resultsFormat = CompositeFormat.Parse(Label("Results"));
    private static readonly CompositeFormat _countFormat = CompositeFormat.Parse(Label("Count"));
    private static readonly CompositeFormat _assignmentsFormat = CompositeFormat.Parse(RS_.GetString("Settings_ThemeBuilder_ModeAssignments"));
    private readonly ThemeDefinition _builtIn = new() { Name = Label("BuiltIn") };
    private (ThemeCatalog Catalog, bool Dark, ThemeTarget Target, string Query)? _gallery;
    private (ThemeCatalog Catalog, string? ThemeId, bool Dark)? _monitor;
    private (ThemeSelection Selection, bool Dark, ThemeCatalog Catalog)? _summary;
    private bool _refreshingGallery;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is SettingsPageTags.Dock)
        {
            SavedThemes.Target = ThemeTarget.Dock;
        }
    }

    private void SavedThemes_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (IsLoaded && args.PropertyName == nameof(SavedThemePickerViewModel.Selection))
        {
            RefreshGallery();
        }
    }

    private void RefreshGallery()
    {
        _refreshingGallery = true;
        try
        {
            var catalog = SavedThemes.Catalog;
            var selection = SavedThemes.Selection;
            var dark = SavedThemes.PreviewDark;
            var target = SavedThemes.Target;
            ThemeScope.SelectedIndex = (int)target;
            if (SavedThemes.UseSeparateThemes)
            {
                var lightSelection = SavedThemes.GetSelection(false);
                var darkSelection = SavedThemes.GetSelection(true);
                LightAssignmentName.Text = AssignmentName(lightSelection);
                DarkAssignmentName.Text = AssignmentName(darkSelection);
                AutomationProperties.SetName(LightAssignment, $"{LightAssignmentLabel.Text}, {LightAssignmentName.Text}");
                AutomationProperties.SetName(DarkAssignment, $"{DarkAssignmentLabel.Text}, {DarkAssignmentName.Text}");
                LightAssignment.IsChecked = !dark;
                DarkAssignment.IsChecked = dark;
                CurrentThemeTitle.Text = string.Format(CultureInfo.CurrentCulture, _assignmentsFormat, SummaryName(lightSelection), SummaryName(darkSelection));
            }
            else
            {
                CurrentThemeTitle.Text = SummaryName(selection);
            }

            // The monitor shows the running palette even when editing the dock or an inactive assignment.
            var paletteDark = ViewModel.Appearance.EffectiveTheme == ElementTheme.Dark;
            var paletteId = SavedThemes.ActiveThemeId;
            var monitor = (catalog, paletteId, paletteDark);
            if (_monitor != monitor)
            {
                _monitor = monitor;
                var palette = paletteId is null ? null : Find(paletteId);
                PaletteArtwork.Source = ThemeThumbnail.RenderPalette(palette, paletteDark, liveBackground: paletteId is null);
                BuiltInPreview.Visibility = paletteId is null || PaletteArtwork.Source is null ? Visibility.Visible : Visibility.Collapsed;
            }

            var summary = (selection, dark, catalog);
            if (_summary != summary)
            {
                _summary = summary;
                ThemeSummary.Visibility = selection.IsMixed ? Visibility.Visible : Visibility.Collapsed;
                if (selection.IsMixed)
                {
                    CurrentArtwork.Source = ThemeThumbnail.Render(ThemeComposition.Resolve(selection, Find), dark, ThemeTarget.All);
                    CurrentThemeSources.Text = string.Format(CultureInfo.CurrentCulture, _sourcesFormat, Name(selection.Palette), Name(selection.Dock), Name(selection.Flyout));
                }
            }

            // With an empty library, Settings search should take the user straight to the builder.
            var showGallery = SavedThemes.CanSelect;
            ThemeGallery.Visibility = showGallery ? Visibility.Visible : Visibility.Collapsed;
            SettingsPageTarget.SetId(OpenThemeBuilder, showGallery ? string.Empty : SettingsPageTarget.GetId(ThemeGallery));
            if (!showGallery)
            {
                _gallery = null;
                ThemeTiles.ItemsSource = null;
                return;
            }

            var searchable = catalog.Themes.Count >= SearchThreshold;
            GallerySearch.Visibility = searchable ? Visibility.Visible : Visibility.Collapsed;
            var query = searchable ? GallerySearch.Text.Trim() : string.Empty;
            var key = (catalog, dark, target, query);

            // Hold the order steady on apply. Reopen or clear search to see the current sources first.
            if (_gallery != key)
            {
                if (_gallery?.Target != target)
                {
                    // Replacing ItemsSource can invalidate the panel until the next layout pass.
                    UpdateTileSize();
                }

                _gallery = key;
                ThemeDefinition[] ordered = [_builtIn, .. SavedThemes.GetGalleryThemes()];
                var themes = ThemeSearch.Filter(ordered, query);
                ThemeTiles.ItemsSource = themes.Select(theme => new ThemeGalleryItem(theme, dark, target)).ToArray();
                ThemeTiles.Visibility = themes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                NoMatchingThemes.Visibility = themes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                GalleryResults.Visibility = GallerySearch.Visibility;
                GalleryResults.Text = query.Length == 0
                    ? string.Format(CultureInfo.CurrentCulture, _countFormat, ordered.Length)
                    : string.Format(CultureInfo.CurrentCulture, _resultsFormat, themes.Count, ordered.Length);
            }

            ThemeTiles.SelectedItem = ThemeTiles.Items.OfType<ThemeGalleryItem>().FirstOrDefault(tile => SavedThemes.IsSelected(tile.Id));
            EditTheme.Visibility = ThemeTiles.SelectedItem is ThemeGalleryItem { Id: not null } ? Visibility.Visible : Visibility.Collapsed;

            ThemeDefinition? Find(string id) => catalog.Themes.Find(theme => string.Equals(theme.Id, id, StringComparison.OrdinalIgnoreCase));

            string SummaryName(ThemeSelection sources) => sources.IsMixed ? Label("Mixed") : Name(sources.Palette);

            string AssignmentName(ThemeSelection sources) => target == ThemeTarget.All ? SummaryName(sources) : Name(sources.Get(target));

            string Name(string? id) => id is null ? Label("BuiltIn") : Find(id)?.Name ?? Label("BuiltIn");
        }
        finally
        {
            _refreshingGallery = false;
        }
    }

    private void GallerySearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded && !_refreshingGallery)
        {
            RefreshGallery();
        }
    }

    private void ThemeTiles_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.Item is ThemeGalleryItem tile)
        {
            AutomationProperties.SetName(args.ItemContainer, tile.Title);
            AutomationProperties.SetAutomationId(args.ItemContainer, "CmdPal_ThemeGallery_" + (tile.Id ?? "BuiltIn"));
            ToolTipService.SetToolTip(args.ItemContainer, tile.Title);
        }
    }

    private void ThemeTiles_Loaded(object sender, RoutedEventArgs e) => UpdateTileSize();

    private void ThemeTiles_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateTileSize();

    private void UpdateTileSize()
    {
        if (ThemeTiles.ItemsPanelRoot is not ItemsWrapGrid panel || ThemeTiles.ActualWidth <= 36)
        {
            return;
        }

        // Reserve room for the scrollbar and for each tile's margin, padding and stroke.
        const int frame = 20;
        var width = ThemeTiles.ActualWidth - 16;
        var columns = Math.Max(1, (int)(width / 144));
        var cell = Math.Min(176, Math.Floor(width / columns));
        panel.ItemWidth = cell;
        panel.ItemHeight = Math.Ceiling(ThemeThumbnail.GetPreviewHeight(cell - frame, SavedThemes.Target)) + frame;
        ThemeTiles.MaxHeight = panel.ItemHeight * 4;
    }

    private void PreviewRow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var row = (StackPanel)sender;
        var compact = e.NewSize.Width < 470;
        row.Orientation = compact ? Orientation.Vertical : Orientation.Horizontal;
        PreviewActions.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
    }

    private void Gallery_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 480;
        CurrentThumbnail.Visibility = e.NewSize.Width < 580 ? Visibility.Collapsed : Visibility.Visible;
        ApplyToLabel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(SaveMix, compact ? 1 : 0);
        Grid.SetColumn(SaveMix, compact ? 1 : 2);
        var wrap = e.NewSize.Width < 720;
        Grid.SetRow(GallerySearch, wrap ? 1 : 0);
        Grid.SetColumn(GallerySearch, wrap ? 0 : 2);
        Grid.SetColumnSpan(GallerySearch, wrap ? 3 : 1);
        GallerySearch.Margin = wrap ? new Thickness(0, 10, 0, 0) : default;
        GallerySearch.Width = wrap ? double.NaN : 224;
    }

    private void ThemeScope_Loaded(object sender, RoutedEventArgs e)
    {
        // Segmented initializes its selection as it loads. Apply the navigation
        // target after the items are ready, before a tile can be invoked.
        RefreshGallery();
    }

    private void ThemeAssignment_Checked(object sender, RoutedEventArgs e)
    {
        if (!_refreshingGallery && IsLoaded)
        {
            SavedThemes.PreviewDark = ReferenceEquals(sender, DarkAssignment);
        }
    }

    private void ThemeScope_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshingGallery && ThemeScope.IsLoaded && ThemeScope.SelectedIndex >= 0)
        {
            SavedThemes.Target = (ThemeTarget)ThemeScope.SelectedIndex;
        }
    }

    private void ThemeTiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshingGallery && ThemeTiles.SelectedItem is ThemeGalleryItem item)
        {
            SavedThemes.Apply(item.Id);
        }
    }

    private void UndoTheme_Click(object sender, RoutedEventArgs e) => SavedThemes.Undo();

    private async void SaveMix_Click(object sender, RoutedEventArgs e)
    {
        var name = new TextBox
        {
            Header = RS_.GetString("Settings_ThemeBuilder_Name/Header"),
            MaxLength = ThemeDefinitionValidator.MaximumNameLength,
        };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Label("SaveTitle"),
            Content = new StackPanel
            {
                Spacing = 12,
                Children = { new TextBlock { Text = Label("SaveHint"), TextWrapping = TextWrapping.Wrap }, name, error },
            },
            PrimaryButtonText = RS_.GetString("Settings_ThemeBuilder_Save/Content"),
            CloseButtonText = RS_.GetString("ConfirmationDialog_CancelButtonText"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        name.TextChanged += (_, _) =>
        {
            error.Visibility = Visibility.Collapsed;
            dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var duplicate = SavedThemes.Catalog.Themes.Exists(theme => string.Equals(theme.Name, name.Text.Trim(), StringComparison.OrdinalIgnoreCase));
            string? message = null;
            if (duplicate || !SavedThemes.TrySaveMix(name.Text, out message))
            {
                args.Cancel = true;
                error.Text = duplicate ? Label("DuplicateName") : message ?? Label("SaveError");
                error.Visibility = Visibility.Visible;
                name.Focus(FocusState.Programmatic);
            }
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            var saved = SavedThemes.Catalog.Themes.Last();
            GallerySearch.Text = string.Empty;
            var tile = ThemeTiles.Items.OfType<ThemeGalleryItem>().FirstOrDefault(item => item.Id == saved.Id);
            if (tile is not null)
            {
                ThemeTiles.ScrollIntoView(tile);
                ThemeTiles.UpdateLayout();
                (ThemeTiles.ContainerFromItem(tile) as GridViewItem)?.Focus(FocusState.Programmatic);
            }
        }
    }

    private static string Label(string key) => RS_.GetString("Settings_ThemeGallery_" + key);
}
