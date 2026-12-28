// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.Settings.UI.Views
{
    public sealed partial class MouseUtilsPage : MouseUtilsPageBase
    {
        public MouseUtilsPage()
        {
            InitializeComponent();

            this.MouseUtils_AutoHideCursor_Panel.ViewModel = ViewModel;
            this.MouseUtils_CursorWrap_Panel.ViewModel = ViewModel;
            this.MouseUtils_FindMyMouse_Panel.ViewModel = ViewModel;
            this.MouseUtils_MouseButtonLock_Panel.ViewModel = ViewModel;
            this.MouseUtils_MouseHighlighter_Panel.ViewModel = ViewModel;
            this.MouseUtils_MouseJump_Panel.ViewModel = ViewModel;
            this.MouseUtils_MousePointerCrosshairs_Panel.ViewModel = ViewModel;
        }
    }
}
