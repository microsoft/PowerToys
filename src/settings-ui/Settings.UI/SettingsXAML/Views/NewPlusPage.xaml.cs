// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading.Tasks;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.PowerToys.Settings.UI.Views
{
    public sealed partial class NewPlusPage : NavigablePage, IRefreshablePage
    {
        private NewPlusViewModel ViewModel { get; set; }

        public NewPlusPage()
        {
            InitializeComponent();
            var settings_utils = SettingsUtils.Default;
            ViewModel = new NewPlusViewModel(
                settings_utils,
                SettingsRepository<GeneralSettings>.GetInstance(settings_utils),
                ShellPage.SendDefaultIPCMessage,
                ShowBuiltInNewRegistryUpdateErrorAsync);
            DataContext = ViewModel;
        }

        public void RefreshEnabledState()
        {
            ViewModel.RefreshEnabledState();
        }

        private async Task ShowBuiltInNewRegistryUpdateErrorAsync()
        {
            if (XamlRoot is null)
            {
                return;
            }

            var resourceLoader = ResourceLoaderInstance.ResourceLoader;
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = resourceLoader.GetString("NewPlus/ModuleTitle"),
                Content = new TextBlock
                {
                    Text = resourceLoader.GetString("NewPlus_BuiltInNewRegistryUpdateError"),
                    TextWrapping = TextWrapping.Wrap,
                },
                CloseButtonText = resourceLoader.GetString("ColorPicker_Close/Content"),
                DefaultButton = ContentDialogButton.Close,
            };

            await dialog.ShowAsync();
        }
    }
}
