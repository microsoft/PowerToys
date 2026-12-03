// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.PowerToys.InputEngine;

/// <summary>
/// Shared file I/O helpers that tolerate concurrent writers and editors.
/// </summary>
public static class SharedFileIO
{
    /// <summary>
    /// Reads all bytes from <paramref name="path"/> using permissive sharing
    /// (<see cref="FileShare.ReadWrite"/> | <see cref="FileShare.Delete"/>) so concurrent writers do not block the read.
    /// </summary>
    /// <param name="path">The path of the file to read.</param>
    /// <returns>The bytes read from the file.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null, empty, or whitespace.</exception>
    /// <exception cref="IOException">The file exceeds <see cref="Array.MaxLength"/> or ended before its reported length could be read.</exception>
    public static byte[] ReadAllBytesShared(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > Array.MaxLength)
        {
            throw new IOException($"The file '{path}' is too large to read.");
        }

        // A file still being written can shrink or end before its reported length, throwing EndOfStreamException (an IOException).
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
