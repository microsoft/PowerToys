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
using ManagedCommon;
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
        private Task? _allProcessesTask;
        private int _processLoadVersion;
        private int _filterVersion;
        private const int MaxResults = 100;

        public AwakeAppPickerPage()
        {
            InitializeComponent();

            // Keyboard users land in the search box rather than on the flyout's previous focus.
            Loaded += (_, _) => AppSearchBox.Focus(FocusState.Programmatic);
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
            // A reload (e.g. after the picked app exited) re-enumerates every process on next search.
            _allProcessesLoaded = false;
            _allProcessesTask = null;
            _processLoadVersion++;
            _filterVersion++;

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

        // Shared by the background preload and the first search, so the process list is enumerated
        // once even when the user starts typing before the preload finished.
        private Task LoadAllProcessesAsync() => _allProcessesTask ??= LoadAllProcessesCoreAsync(_processLoadVersion);

        private async Task LoadAllProcessesCoreAsync(int loadVersion)
        {
            List<RunningAppInfo> processes = await RunningAppsProvider.GetAllProcessesAsync();

            // A reload started while this one ran; its own load publishes the fresh list.
            if (loadVersion != _processLoadVersion)
            {
                return;
            }

            _allProcesses = processes;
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
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            {
                return;
            }

            try
            {
                // Invalidate any filter still in flight for the previous text.
                int version = ++_filterVersion;

                // If the user starts typing before the full list finished loading, wait for it.
                if (!string.IsNullOrWhiteSpace(sender.Text) && !_allProcessesLoaded)
                {
                    await LoadAllProcessesAsync();

                    // Newer text or a reload took over while waiting.
                    if (version != _filterVersion)
                    {
                        return;
                    }
                }

                await ApplyAppFilterAsync(sender.Text);
            }
            catch (Exception ex)
            {
                // An unhandled exception in an async void handler would take down the tray process.
                Logger.LogError($"Filtering running apps failed: {ex.Message}");
            }
        }

        private void OnAppSelected(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is RunningAppInfo app)
            {
                if (!ViewModel.SetPendingApp(app))
                {
                    // The app exited after the list was built; refresh so the user can pick again.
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
