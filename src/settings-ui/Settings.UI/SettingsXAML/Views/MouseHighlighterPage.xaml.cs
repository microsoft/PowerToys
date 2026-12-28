// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.Settings.UI.Views
{
    public sealed partial class MouseHighlighterPage : MouseUtilsPageBase
    {
        public MouseHighlighterPage()
        {
            InitializeComponent();

            this.MouseUtils_MouseHighlighter_Panel.ViewModel = ViewModel;
            HideGroupHeading(this.MouseUtils_MouseHighlighter_Panel);
        }
    }
}
