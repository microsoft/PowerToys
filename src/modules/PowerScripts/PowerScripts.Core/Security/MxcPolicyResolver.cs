// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace PowerScripts.Core.Security;

public static class MxcPolicyResolver
{
    public static MxcEffectivePolicy Resolve(MxcSettings? settings)
    {
        settings ??= new MxcSettings();
        var disabled = MxcPolicies.Normalize(settings.DisabledPolicies);
        var access = settings.Access?.Clone() ?? new();
        var platformDefaultOff = settings.UsesPlatformDefault && !settings.Enabled && disabled.Count == 0 && !access.HasGrants;
        if ((!settings.Enabled || disabled.Count > 0 || access.HasGrants) && !platformDefaultOff && !settings.RiskAccepted)
        {
            return new MxcEffectivePolicy { Access = access.WithoutGrants() };
        }

        return new MxcEffectivePolicy
        {
            Enabled = settings.Enabled,
            EnabledPolicies = MxcPolicies.All.Where(policy => !disabled.Contains(policy, StringComparer.Ordinal)).ToList(),
            DisabledPolicies = disabled,
            Access = access,
        };
    }
}
