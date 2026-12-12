// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Awake.Core;
using Awake.Core.Models;
using Awake.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace Awake
{
    /// <summary>
    /// Lets the user pick a running app to keep the system awake while it runs. Selecting an app
    /// records it as the pending selection and returns to the launch page; it starts when the user
    /// presses Start (or live-rebinds if a session is already running).
    /// </summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicMethods)]
    public sealed partial class AwakeAppPickerPage : Page
    {
        private AwakeFlyoutNavigationContext? _context;
        private List<RunningAppInfo> _windowedApps = new();
        private List<RunningAppInfo> _allProcesses = new();
        private bool _allProcessesLoaded;
        private int _filterVersion;
        private const int MaxResults = 100;

        public AwakeAppPickerPage()
        {
            InitializeComponent();
        }

        public AwakeFlyoutViewModel ViewModel { get; private set; } = default!;

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (e.Parameter is AwakeFlyoutNavigationContext context)
            {
                _context = context;
                ViewModel = context.ViewModel;
            }

            _ = LoadRunningAppsAsync();
        }

        private async Task LoadRunningAppsAsync()
        {
            AppSearchBox.Text = string.Empty;
            AppListView.ItemsSource = null;
            AppEmptyText.Visibility = Visibility.Collapsed;
            AppLoadingRing.IsActive = true;
            AppLoadingRing.Visibility = Visibility.Visible;

            _windowedApps = await RunningAppsProvider.GetRunningAppsAsync();

            AppLoadingRing.IsActive = false;
            AppLoadingRing.Visibility = Visibility.Collapsed;

            // The user may have started typing while the list was loading.
            await ApplyAppFilterAsync(AppSearchBox.Text);

            // Load the full process list in the background so the first search is responsive.
            _ = LoadAllProcessesAsync();
        }

        private async Task LoadAllProcessesAsync()
        {
            if (_allProcessesLoaded)
            {
                return;
            }

            _allProcesses = await RunningAppsProvider.GetAllProcessesAsync();
            _allProcessesLoaded = true;
        }

        private async Task ApplyAppFilterAsync(string query)
        {
            // Typing fires overlapping async filters; only the latest one may update the list.
            int version = ++_filterVersion;

            // Empty query shows the curated windowed-app list; typing searches every process.
            bool searching = !string.IsNullOrWhiteSpace(query);
            List<RunningAppInfo> source = searching && _allProcessesLoaded ? _allProcesses : _windowedApps;

            IEnumerable<RunningAppInfo> filtered = source;
            if (searching)
            {
                filtered = source.Where(a =>
                    a.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || a.WindowTitle.Contains(query, StringComparison.CurrentCultureIgnoreCase));
            }

            List<RunningAppInfo> list = filtered.Take(MaxResults).ToList();

            // Build icons lazily for only the items about to be shown (the full process list can be
            // large, so we avoid materializing hundreds of bitmaps up front).
            foreach (RunningAppInfo app in list)
            {
                if (app.Icon is null && app.IconBytes is not null)
                {
                    app.Icon = await RunningAppsProvider.BuildIconAsync(app.IconBytes);
                    if (version != _filterVersion)
                    {
                        return;
                    }
                }
            }

            if (version != _filterVersion)
            {
                return;
            }

            AppListView.ItemsSource = list;
            AppEmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void OnAppSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                // Invalidate any filter still in flight for the previous text.
                _filterVersion++;

                // If the user starts typing before the full list finished loading, fetch it now.
                if (!string.IsNullOrWhiteSpace(sender.Text) && !_allProcessesLoaded)
                {
                    await LoadAllProcessesAsync();
                }

                await ApplyAppFilterAsync(sender.Text);
            }
        }

        private void OnAppSelected(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is RunningAppInfo app)
            {
                if (!ViewModel.SetPendingApp(app))
                {
                    // The app exited after the list was built; refresh so the user can pick again.
                    _allProcessesLoaded = false;
                    _ = LoadRunningAppsAsync();
                    return;
                }

                GoBack();
            }
        }

        private void OnBackClick(object sender, RoutedEventArgs e) => GoBack();

        private void OnKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Escape)
            {
                GoBack();
                e.Handled = true;
            }
        }

        private void GoBack()
        {
            if (Frame != null && Frame.CanGoBack)
            {
                Frame.GoBack();
            }
        }
    }
}
