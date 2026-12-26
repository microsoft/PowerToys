// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.ViewModels;

namespace Microsoft.PowerToys.Settings.UI.Views
{
    public sealed partial class WslPathPage : NavigablePage, IRefreshablePage
    {
        public WslPathPage()
        {
            ViewModel = new WslPathViewModel(SettingsUtils.Default, SettingsRepository<GeneralSettings>.GetInstance(SettingsUtils.Default), ShellPage.SendDefaultIPCMessage);
            DataContext = ViewModel;
            InitializeComponent();
        }

        private WslPathViewModel ViewModel { get; }

        public void RefreshEnabledState()
        {
            ViewModel.RefreshEnabledState();
        }
    }
}
