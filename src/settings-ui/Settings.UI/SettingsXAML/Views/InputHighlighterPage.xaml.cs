// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.ViewModels;

namespace Microsoft.PowerToys.Settings.UI.Views
{
    /// <summary>
    /// Settings page for Input Highlighter. It uses the Mouse Highlighter module and settings,
    /// which <see cref="MouseUtilsViewModel"/> already handles.
    /// </summary>
    public sealed partial class InputHighlighterPage : NavigablePage, IRefreshablePage
    {
        private MouseUtilsViewModel ViewModel { get; set; }

        public InputHighlighterPage()
        {
            var settingsUtils = SettingsUtils.Default;
            ViewModel = new MouseUtilsViewModel(
                settingsUtils,
                SettingsRepository<GeneralSettings>.GetInstance(settingsUtils),
                SettingsRepository<AutoHideCursorSettings>.GetInstance(settingsUtils),
                SettingsRepository<FindMyMouseSettings>.GetInstance(settingsUtils),
                SettingsRepository<MouseHighlighterSettings>.GetInstance(settingsUtils),
                SettingsRepository<MouseJumpSettings>.GetInstance(settingsUtils),
                SettingsRepository<MousePointerCrosshairsSettings>.GetInstance(settingsUtils),
                SettingsRepository<CursorWrapSettings>.GetInstance(settingsUtils),
                SettingsRepository<MouseButtonLockSettings>.GetInstance(settingsUtils),
                ShellPage.SendDefaultIPCMessage);

            DataContext = ViewModel;
            InitializeComponent();

            Loaded += (s, e) => ViewModel.OnPageLoaded();
        }

        public void RefreshEnabledState()
        {
            ViewModel.RefreshEnabledState();
        }
    }
}
