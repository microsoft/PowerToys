// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.Settings.UI.Views
{
    public sealed partial class MousePointerCrosshairsPage : MouseUtilsPageBase
    {
        public MousePointerCrosshairsPage()
        {
            InitializeComponent();

            this.MouseUtils_MousePointerCrosshairs_Panel.ViewModel = ViewModel;
            HideGroupHeading(this.MouseUtils_MousePointerCrosshairs_Panel);
        }
    }
}
