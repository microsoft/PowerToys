// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.Common.Text;

public struct FuzzyTargetCache
{
    // Scoring reads this while property-change handlers invalidate it on other threads.
    // Publishing the key and target as one immutable reference keeps each lookup consistent.
    private Entry? _entry;

    public FuzzyTarget GetOrUpdate(IPrecomputedFuzzyMatcher matcher, string? raw)
    {
        raw ??= string.Empty;
        var schemaId = matcher.SchemaId;

        var entry = Volatile.Read(ref _entry);
        if (entry is not null && entry.SchemaId == schemaId && string.Equals(entry.Raw, raw, StringComparison.Ordinal))
        {
            return entry.Target;
        }

        var target = matcher.PrecomputeTarget(raw);
        Volatile.Write(ref _entry, new Entry(raw, schemaId, target));
        return target;
    }

    public void Invalidate() => Volatile.Write(ref _entry, null);

    private sealed record Entry(string Raw, uint SchemaId, FuzzyTarget Target);
}
