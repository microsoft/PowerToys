// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace PowerScripts.UI.ViewModels;

internal sealed class PowerScriptModuleState(bool enabled)
{
    private bool? _pendingValue;
    private bool _confirmedValue = enabled;

    public bool IsEnabled => _pendingValue ?? _confirmedValue;

    public void Request(bool value) => _pendingValue = value;

    public bool CancelPendingRequest()
    {
        var wasPending = _pendingValue.HasValue;
        _pendingValue = null;
        return wasPending;
    }

    public bool ApplySnapshot(bool value, bool policyControlled)
    {
        _confirmedValue = value;
        if (!policyControlled && _pendingValue is { } pending && pending != value)
        {
            return false;
        }

        _pendingValue = null;
        return true;
    }
}
