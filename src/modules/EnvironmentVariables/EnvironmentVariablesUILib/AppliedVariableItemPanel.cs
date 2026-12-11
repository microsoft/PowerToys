// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace EnvironmentVariablesUILib
{
    /// <summary>
    /// Provides a row-level <see cref="AutomationPeer"/> for items in the virtualized Applied variables
    /// <see cref="ItemsRepeater"/> so UIA preserves each row's Name-before-Value order instead of
    /// sorting individual child <see cref="TextBlock"/> peers with equal item indices.
    /// </summary>
    public sealed partial class AppliedVariableItemPanel : Grid
    {
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new AppliedVariableItemPanelAutomationPeer(this);
        }

        private sealed partial class AppliedVariableItemPanelAutomationPeer : FrameworkElementAutomationPeer
        {
            public AppliedVariableItemPanelAutomationPeer(AppliedVariableItemPanel owner)
                : base(owner)
            {
            }

            protected override AutomationControlType GetAutomationControlTypeCore()
            {
                return AutomationControlType.Group;
            }
        }
    }
}
