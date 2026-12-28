// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;

using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.PowerToys.Settings.UI.Views
{
    /// <summary>
    /// Shared behavior for the combined Mouse Utilities page and the pages for each individual utility.
    /// They all host the same panels, bound to the same type of view model.
    /// </summary>
    public abstract partial class MouseUtilsPageBase : NavigablePage, IRefreshablePage
    {
        protected MouseUtilsViewModel ViewModel { get; }

        protected MouseUtilsPageBase()
        {
            DeleteLegacyFindMyMouseSettings();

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

            Loaded += (s, e) => ViewModel.OnPageLoaded();
            Unloaded += (s, e) => ViewModel.Dispose();
        }

        public void RefreshEnabledState()
        {
            ViewModel.RefreshEnabledState();
        }

        /// <summary>
        /// Hides the heading at the top of a panel, for pages where the page title already shows the same text.
        /// </summary>
        protected static void HideGroupHeading(UserControl panel)
        {
            if (panel?.Content is Controls.SettingsGroup group)
            {
                group.IsHeadingVisible = false;
            }
        }

        private static void DeleteLegacyFindMyMouseSettings()
        {
            try
            {
                // By mistake, the first release of Find My Mouse was saving settings in two places at the same time.
                // Delete the wrong path for Find My Mouse settings.
                var settingsUtils = SettingsUtils.Default;
                if (settingsUtils.SettingsExists("Find My Mouse"))
                {
                    var settingsFilePath = settingsUtils.GetSettingsFilePath("Find My Mouse");
                    File.Delete(settingsFilePath);
                    settingsUtils.DeleteSettings("Find My Mouse");
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
