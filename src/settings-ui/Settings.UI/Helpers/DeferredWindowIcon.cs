// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.UI.Xaml;

namespace Microsoft.PowerToys.Settings.UI.Helpers
{
    internal sealed class DeferredWindowIcon
    {
        private readonly Action _applyIcon;
        private readonly Action _unsubscribe;
        private bool _isCompleted;

        public DeferredWindowIcon(Action applyIcon, Action unsubscribe)
        {
            _applyIcon = applyIcon ?? throw new ArgumentNullException(nameof(applyIcon));
            _unsubscribe = unsubscribe ?? throw new ArgumentNullException(nameof(unsubscribe));
        }

        public bool OnWindowActivated(WindowActivationState activationState)
        {
            if (_isCompleted || activationState == WindowActivationState.Deactivated)
            {
                return false;
            }

            _isCompleted = true;
            _unsubscribe();
            _applyIcon();
            return true;
        }

        public void OnWindowClosing()
        {
            if (_isCompleted)
            {
                return;
            }

            _isCompleted = true;
            _unsubscribe();
        }
    }
}
