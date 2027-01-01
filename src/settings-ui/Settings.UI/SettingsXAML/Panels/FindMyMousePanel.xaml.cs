// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.PowerToys.Settings.UI.Panels
{
    public sealed partial class FindMyMousePanel : UserControl
    {
        internal MouseUtilsViewModel ViewModel { get; set; }

        public FindMyMousePanel()
        {
            InitializeComponent();
        }

        private void OpenAnimationsSettings_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            try
            {
                StartProcessHelper.Start(StartProcessHelper.AnimationsSettings);
            }
            catch (Exception ex)
            {
                Logger.LogError("Error while trying to open the animations settings", ex);
            }
        }
    }
}
