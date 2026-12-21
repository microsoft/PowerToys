// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using PowerScripts.Core.Storage;

namespace PowerScripts.Core.Tests;

internal sealed class MemoryStore(Action? beforeUpdate = null) : ISettingsStore
{
    private readonly Dictionary<string, string> _blobs = new(StringComparer.Ordinal);

    public int Count => _blobs.Count;

    public string? ReadBlob(string key)
    {
        lock (_blobs)
        {
            return _blobs.GetValueOrDefault(key);
        }
    }

    public string? ReadBlobSnapshot(string key) => ReadBlob(key);

    public void WriteBlob(string key, string contents) => UpdateBlob(key, _ => contents);

    public bool UpdateBlob(string key, Func<string?, string?> update)
    {
        lock (_blobs)
        {
            beforeUpdate?.Invoke();
            if (update(_blobs.GetValueOrDefault(key)) is not { } contents)
            {
                return false;
            }

            _blobs[key] = contents;
            return true;
        }
    }
}
