// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using DesktopFlyouts;

namespace Awake
{
    /// <summary>
    /// The Awake tray flyout. Like Quick Access it is a desktop flyout, so it opens next to the tray
    /// icon with the same transitions as the Windows shell flyouts and closes when it loses
    /// activation. Its content is <see cref="AwakeShellPage"/>; <see cref="AwakeFlyoutHost"/> shows
    /// and hides it.
    /// </summary>
    public sealed partial class AwakeFlyout : DesktopFlyout
    {
        public AwakeFlyout()
        {
            InitializeComponent();
        }

        internal AwakeShellPage Shell => ShellHost;
    }
}
