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
    public sealed partial class MouseButtonLockPanel : UserControl
    {
        internal MouseUtilsViewModel ViewModel { get; set; }

        public MouseButtonLockPanel()
        {
            InitializeComponent();
        }

        private void OpenMouseSettings_Click(Microsoft.UI.Xaml.Documents.Hyperlink sender, Microsoft.UI.Xaml.Documents.HyperlinkClickEventArgs args)
        {
            try
            {
                StartProcessHelper.Start(StartProcessHelper.MouseSettings);
            }
            catch (Exception ex)
            {
                Logger.LogError("Error while trying to open the mouse settings", ex);
            }
        }
    }
}
