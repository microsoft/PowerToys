// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.Settings.UI.Views
{
    public sealed partial class MouseButtonLockPage : MouseUtilsPageBase
    {
        public MouseButtonLockPage()
        {
            InitializeComponent();

            this.MouseUtils_MouseButtonLock_Panel.ViewModel = ViewModel;
            HideGroupHeading(this.MouseUtils_MouseButtonLock_Panel);
        }
    }
}
