// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace WorkspacesLauncherUI
{
    public sealed partial class SignatureWarningRootPanel : Grid
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new SignatureWarningRootPanelAutomationPeer(this);

        private sealed partial class SignatureWarningRootPanelAutomationPeer : FrameworkElementAutomationPeer
        {
            public SignatureWarningRootPanelAutomationPeer(SignatureWarningRootPanel owner)
                : base(owner)
            {
            }

            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

            protected override string GetClassNameCore() => nameof(SignatureWarningWindow);

            protected override bool IsControlElementCore() => true;

            protected override bool IsContentElementCore() => true;

            protected override bool IsDialogCore() => true;
        }
    }
}
