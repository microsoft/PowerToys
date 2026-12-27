// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.Common.Text;

public struct FuzzyTargetCache
{
    // Keep snapshots consistent with concurrent invalidation without allocating cache entries.
    private SpinLock _entryLock;
    private Entry? _entry;

    public FuzzyTarget GetOrUpdate(IPrecomputedFuzzyMatcher matcher, string? raw)
    {
        raw ??= string.Empty;
        var schemaId = matcher.SchemaId;

        var entry = ReadEntry();
        if (entry is { } cached && cached.SchemaId == schemaId && string.Equals(cached.Raw, raw, StringComparison.Ordinal))
        {
            return cached.Target;
        }

        var target = matcher.PrecomputeTarget(raw);
        WriteEntry(new Entry(raw, schemaId, target));
        return target;
    }

    public void Invalidate() => WriteEntry(null);

    private Entry? ReadEntry()
    {
        var lockTaken = false;
        try
        {
            _entryLock.Enter(ref lockTaken);
            return _entry;
        }
        finally
        {
            if (lockTaken)
            {
                _entryLock.Exit();
            }
        }
    }

    private void WriteEntry(Entry? entry)
    {
        var lockTaken = false;
        try
        {
            _entryLock.Enter(ref lockTaken);
            _entry = entry;
        }
        finally
        {
            if (lockTaken)
            {
                _entryLock.Exit();
            }
        }
    }

    private readonly record struct Entry(string Raw, uint SchemaId, FuzzyTarget Target);
}
