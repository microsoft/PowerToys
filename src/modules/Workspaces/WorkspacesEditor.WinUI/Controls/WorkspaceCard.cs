// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace WorkspacesEditor.Controls
{
    public sealed partial class WorkspaceCard : SettingsCard
    {
        public event RoutedEventHandler CardInvoked;

        public WorkspaceCard()
        {
            DefaultStyleKey = typeof(SettingsCard);
            Click += OnCardClick;
        }

        internal void InvokeCard()
        {
            if (!IsEnabled || !IsClickEnabled)
            {
                return;
            }

            if (Command is { } command && command.CanExecute(CommandParameter))
            {
                command.Execute(CommandParameter);
            }

            CardInvoked?.Invoke(this, new RoutedEventArgs());
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new WorkspaceCardAutomationPeer(this);

        private void OnCardClick(object sender, RoutedEventArgs e)
        {
            CardInvoked?.Invoke(this, e);
        }

        private sealed partial class WorkspaceCardAutomationPeer : SettingsCardAutomationPeer, IInvokeProvider
        {
            private readonly WorkspaceCard _owner;

            public WorkspaceCardAutomationPeer(WorkspaceCard owner)
                : base(owner)
            {
                _owner = owner;
            }

            public void Invoke()
            {
                if (!IsEnabled() || !_owner.IsClickEnabled)
                {
                    return;
                }

                RaiseAutomationEvent(AutomationEvents.InvokePatternOnInvoked);
                _owner.InvokeCard();
            }

            protected override object GetPatternCore(PatternInterface patternInterface)
            {
                if (patternInterface == PatternInterface.Invoke)
                {
                    return _owner.IsClickEnabled ? this : null;
                }

                return base.GetPatternCore(patternInterface);
            }
        }
    }
}
